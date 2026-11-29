using ALNoor.Api.Features.LiveKit;
using ALNoor.Api.Shared.Data;
using Microsoft.EntityFrameworkCore;

namespace ALNoor.Api.Features.Attendance;

/// <summary>
/// Turns LiveKit join/leave events into attendance (PRD 19). Every method must run inside a database transaction
/// opened by the caller: the student's record row is locked so parallel webhooks cannot lose updates.
/// Only students of the class are tracked; the teacher is not (PRD M14).
/// </summary>
public sealed class AttendanceRecorder(AlNoorDbContext db)
{
    public const string ReasonLeft = "Left";
    public const string ReasonAborted = "Aborted";
    public const string ReasonSessionEnded = "SessionEnded";

    public async Task RecordJoinAsync(ClassSession session, Guid teacherId, string identity, string participantSid, DateTimeOffset at, CancellationToken ct)
    {
        var studentId = await TrackedStudentAsync(session, teacherId, identity, ct);
        if (studentId is null || string.IsNullOrEmpty(participantSid))
        {
            return;
        }

        var record = await LockRecordAsync(session.Id, studentId.Value, ct);
        var segment = record.Segments.FirstOrDefault(s => s.ParticipantSid == participantSid);
        if (segment is null)
        {
            AddSegment(record, new AttendanceSegment { ParticipantSid = participantSid, JoinedAt = at });
        }
        else if (segment.JoinedAt is null || at < segment.JoinedAt)
        {
            segment.JoinedAt = at; // Duplicate or late-arriving join (PRD 19.2): keep the earliest time.
        }

        Recalculate(record, session);
        await db.SaveChangesAsync(ct);
    }

    public async Task RecordLeaveAsync(
        ClassSession session, Guid teacherId, string identity, string participantSid, DateTimeOffset at, string reason, CancellationToken ct)
    {
        var studentId = await TrackedStudentAsync(session, teacherId, identity, ct);
        if (studentId is null || string.IsNullOrEmpty(participantSid))
        {
            return;
        }

        var record = await LockRecordAsync(session.Id, studentId.Value, ct);
        var segment = record.Segments.FirstOrDefault(s => s.ParticipantSid == participantSid);
        if (segment is null)
        {
            // Leave arrived before its join: keep it so the join, when it comes, completes the segment.
            AddSegment(record, new AttendanceSegment { ParticipantSid = participantSid, LeftAt = at, CloseReason = reason });
        }
        else if (segment.LeftAt is null || at < segment.LeftAt)
        {
            segment.LeftAt = at; // Earliest wins, e.g. a real leave arriving after the session-end close.
            segment.CloseReason = reason;
        }

        Recalculate(record, session);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Called when the session has just ended (EndedAt set): adds connections that webhooks missed, closes open
    /// segments at the end time and creates Absent records for enrolled students who never joined (PRD 19.1/19.2).
    /// </summary>
    /// <param name="inRoom">Participants listed just before the room was deleted, or null if LiveKit was unreachable.</param>
    public async Task FinalizeAsync(ClassSession session, Guid teacherId, IReadOnlyList<LiveKitParticipant>? inRoom, CancellationToken ct)
    {
        var endedAt = session.EndedAt ?? throw new InvalidOperationException("Session has not ended.");

        foreach (var p in inRoom ?? [])
        {
            var studentId = await TrackedStudentAsync(session, teacherId, p.Identity, ct);
            if (studentId is null || string.IsNullOrEmpty(p.Sid))
            {
                continue;
            }

            var record = await LockRecordAsync(session.Id, studentId.Value, ct);
            if (record.Segments.All(s => s.ParticipantSid != p.Sid))
            {
                AddSegment(record, new AttendanceSegment { ParticipantSid = p.Sid, JoinedAt = p.JoinedAt ?? session.StartedAt });
            }
        }

        // Absentees: active enrolled students without a record.
        var absent = await db.ClassStudents.IgnoreQueryFilters()
            .Where(e => e.ClassId == session.ClassId && e.EnrollmentStatus == EnrollmentStatus.Active
                && !db.AttendanceRecords.IgnoreQueryFilters().Any(a => a.SessionId == session.Id && a.StudentId == e.StudentId))
            .Select(e => e.StudentId)
            .ToListAsync(ct);
        foreach (var studentId in absent)
        {
            await InsertRecordIfMissingAsync(session.Id, studentId, ct);
        }

        await db.SaveChangesAsync(ct);

        // Lock every record of the session, then close what is still open and recalculate.
        await db.Database
            .SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM \"Attendance\" WHERE \"SessionId\" = {session.Id} FOR UPDATE")
            .ToListAsync(ct);
        var records = await db.AttendanceRecords.IgnoreQueryFilters()
            .Include(a => a.Segments)
            .Where(a => a.SessionId == session.Id)
            .ToListAsync(ct);
        foreach (var record in records)
        {
            foreach (var open in record.Segments.Where(s => s.JoinedAt is not null && s.LeftAt is null))
            {
                open.LeftAt = endedAt;
                open.CloseReason = ReasonSessionEnded;
            }

            Recalculate(record, session);
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>Totals for a record: stored values once the session ended, live values (until now) while it runs.</summary>
    public static AttendanceTotals Totals(AttendanceRecord record, ClassSession session, DateTimeOffset now) =>
        AttendanceCalculator.Compute(
            record.Segments.Select(s => new SegmentTimes(s.JoinedAt, s.LeftAt)),
            session.StartedAt,
            session.EndedAt ?? now);

    private void AddSegment(AttendanceRecord record, AttendanceSegment segment)
    {
        segment.AttendanceId = record.Id;
        record.Segments.Add(segment);
        db.AttendanceSegments.Add(segment); // Client-generated key: add explicitly so EF inserts it.
    }

    private static void Recalculate(AttendanceRecord record, ClassSession session)
    {
        // While live, stored totals use the latest known time; reads recalculate up to "now".
        var until = session.EndedAt ?? record.Segments.SelectMany(s => new[] { s.JoinedAt, s.LeftAt }).Max() ?? session.StartedAt;
        var totals = AttendanceCalculator.Compute(record.Segments.Select(s => new SegmentTimes(s.JoinedAt, s.LeftAt)), session.StartedAt, until);
        record.DurationSeconds = totals.DurationSeconds;
        record.FirstJoinedAt = totals.FirstJoinedAt;
        record.LastLeftAt = totals.LastLeftAt;
        record.ConnectionCount = totals.ConnectionCount;
        record.Status = totals.Status;
    }

    private async Task<Guid?> TrackedStudentAsync(ClassSession session, Guid teacherId, string identity, CancellationToken ct)
    {
        if (!Guid.TryParse(identity, out var userId) || userId == teacherId)
        {
            return null;
        }

        // Any enrollment (even one removed during the class) counts: the student really was there.
        var enrolled = await db.ClassStudents.IgnoreQueryFilters().AnyAsync(e => e.ClassId == session.ClassId && e.StudentId == userId, ct);
        return enrolled ? userId : null;
    }

    private Task<int> InsertRecordIfMissingAsync(Guid sessionId, Guid studentId, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync(
            $"INSERT INTO \"Attendance\" (\"Id\", \"SessionId\", \"StudentId\", \"DurationSeconds\", \"ConnectionCount\", \"Status\") VALUES ({Guid.CreateVersion7()}, {sessionId}, {studentId}, 0, 0, 'Absent') ON CONFLICT (\"SessionId\", \"StudentId\") DO NOTHING",
            ct);

    private async Task<AttendanceRecord> LockRecordAsync(Guid sessionId, Guid studentId, CancellationToken ct)
    {
        await InsertRecordIfMissingAsync(sessionId, studentId, ct);
        await db.Database
            .SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM \"Attendance\" WHERE \"SessionId\" = {sessionId} AND \"StudentId\" = {studentId} FOR UPDATE")
            .ToListAsync(ct);

        var tracked = db.ChangeTracker.Entries<AttendanceRecord>().Select(e => e.Entity)
            .FirstOrDefault(a => a.SessionId == sessionId && a.StudentId == studentId);
        if (tracked is not null)
        {
            return tracked;
        }

        return await db.AttendanceRecords.IgnoreQueryFilters()
            .Include(a => a.Segments)
            .SingleAsync(a => a.SessionId == sessionId && a.StudentId == studentId, ct);
    }
}
