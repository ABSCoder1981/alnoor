using ALNoor.Api.Features.Sessions;
using ALNoor.Api.Shared.Data;
using ALNoor.Api.Shared.Security;
using ALNoor.Api.Shared.Web;
using Microsoft.EntityFrameworkCore;

namespace ALNoor.Api.Features.Attendance;

/// <param name="IsConnected">True while the student is in the room of a live session.</param>
public sealed record AttendanceRecordDto(
    Guid StudentId,
    string FullName,
    AttendanceStatus Status,
    DateTimeOffset? FirstJoinedAt,
    DateTimeOffset? LastLeftAt,
    int DurationSeconds,
    int ConnectionCount,
    bool IsConnected);

public sealed record SessionAttendanceDto(SessionDto Session, IReadOnlyList<AttendanceRecordDto> Records);

public sealed record ClassAttendanceItem(
    Guid SessionId,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt,
    SessionStatus Status,
    SessionEndReason? EndReason,
    int PresentCount,
    int AbsentCount);

public sealed record StudentAttendanceItem(
    Guid SessionId,
    Guid ClassId,
    string ClassTitle,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt,
    AttendanceStatus Status,
    int DurationSeconds);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

/// <summary>PRD 16.6 / FR-ATT-04, FR-ATT-05.</summary>
internal static class AttendanceEndpoints
{
    public const int MaxPageSize = 100;

    public static IEndpointRouteBuilder MapAttendanceEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/sessions/{id:guid}/attendance", SessionAsync).RequireAppUser(UserRole.Teacher).WithTags("Attendance");
        app.MapGet("/api/classes/{id:guid}/attendance", ClassAsync).RequireAppUser(UserRole.Teacher).WithTags("Attendance");
        app.MapGet("/api/students/{id:guid}/attendance", StudentAsync).RequireAppUser(UserRole.Teacher, UserRole.Student).WithTags("Attendance");
        return app;
    }

    private static async Task<IResult> SessionAsync(Guid id, AlNoorDbContext db, CurrentUser current, TimeProvider time, CancellationToken ct)
    {
        var row = await db.ClassSessions
            .Where(s => s.Id == id && s.Class!.TeacherId == current.Id)
            .Select(s => new { Session = s, s.Class!.Title })
            .AsNoTracking()
            .SingleOrDefaultAsync(ct);
        if (row is null)
        {
            return Problems.NotFound();
        }

        var records = await RecordsAsync(db, row.Session, time.GetUtcNow(), ct);
        var s = row.Session;
        return TypedResults.Ok(new SessionAttendanceDto(new SessionDto(s.Id, s.ClassId, row.Title, s.Status, s.StartedAt, s.EndedAt, s.EndReason), records));
    }

    private static async Task<IResult> ClassAsync(
        Guid id, DateTimeOffset? from, DateTimeOffset? to, int? page, int? pageSize, AlNoorDbContext db, CurrentUser current, TimeProvider time,
        CancellationToken ct)
    {
        if (!await db.Classes.AnyAsync(c => c.Id == id && c.TeacherId == current.Id, ct))
        {
            return Problems.NotFound();
        }

        if (Paging(page, pageSize) is not { } paging)
        {
            return Problems.Validation("pageSize", $"page must be at least 1 and pageSize between 1 and {MaxPageSize}.");
        }

        var query = db.ClassSessions.Where(s => s.ClassId == id);
        if (from is not null)
        {
            query = query.Where(s => s.StartedAt >= from);
        }

        if (to is not null)
        {
            query = query.Where(s => s.StartedAt < to);
        }

        var total = await query.CountAsync(ct);
        var sessions = await query.OrderByDescending(s => s.StartedAt)
            .Skip((paging.Page - 1) * paging.Size).Take(paging.Size)
            .AsNoTracking()
            .ToListAsync(ct);

        var ids = sessions.Select(s => s.Id).ToList();
        var stored = await db.AttendanceRecords
            .Where(a => ids.Contains(a.SessionId))
            .GroupBy(a => new { a.SessionId, a.Status })
            .Select(g => new { g.Key.SessionId, g.Key.Status, Count = g.Count() })
            .ToListAsync(ct);

        var now = time.GetUtcNow();
        var items = new List<ClassAttendanceItem>();
        foreach (var s in sessions)
        {
            int present, absent;
            if (s.Status == SessionStatus.Live)
            {
                var live = await RecordsAsync(db, s, now, ct); // Counts so far, including students not joined yet.
                present = live.Count(r => r.Status == AttendanceStatus.Present);
                absent = live.Count - present;
            }
            else
            {
                present = stored.Where(x => x.SessionId == s.Id && x.Status == AttendanceStatus.Present).Sum(x => x.Count);
                absent = stored.Where(x => x.SessionId == s.Id && x.Status == AttendanceStatus.Absent).Sum(x => x.Count);
            }

            items.Add(new ClassAttendanceItem(s.Id, s.StartedAt, s.EndedAt, s.Status, s.EndReason, present, absent));
        }

        return TypedResults.Ok(new PagedResult<ClassAttendanceItem>(items, paging.Page, paging.Size, total));
    }

    private static async Task<IResult> StudentAsync(Guid id, int? page, int? pageSize, AlNoorDbContext db, CurrentUser current, CancellationToken ct)
    {
        // The student themself, or a teacher of a class the student is (or was) in; anyone else gets 404.
        var query = db.AttendanceRecords.Where(a => a.StudentId == id && a.Session!.Status == SessionStatus.Ended);
        if (current.User.Role == UserRole.Student)
        {
            if (id != current.Id)
            {
                return Problems.NotFound();
            }
        }
        else
        {
            if (!await db.ClassStudents.AnyAsync(e => e.StudentId == id && e.Class!.TeacherId == current.Id, ct))
            {
                return Problems.NotFound();
            }

            query = query.Where(a => a.Session!.Class!.TeacherId == current.Id); // Only this teacher's classes.
        }

        if (Paging(page, pageSize) is not { } paging)
        {
            return Problems.Validation("pageSize", $"page must be at least 1 and pageSize between 1 and {MaxPageSize}.");
        }

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(a => a.Session!.StartedAt)
            .Skip((paging.Page - 1) * paging.Size).Take(paging.Size)
            .Select(a => new StudentAttendanceItem(
                a.SessionId, a.Session!.ClassId, a.Session.Class!.Title, a.Session.StartedAt, a.Session.EndedAt, a.Status, a.DurationSeconds))
            .ToListAsync(ct);
        return TypedResults.Ok(new PagedResult<StudentAttendanceItem>(items, paging.Page, paging.Size, total));
    }

    /// <summary>
    /// One row per student who joined, plus enrolled students who did not (Absent). Live sessions are calculated up
    /// to now; ended sessions already have their absentees stored.
    /// </summary>
    internal static async Task<List<AttendanceRecordDto>> RecordsAsync(AlNoorDbContext db, ClassSession session, DateTimeOffset now, CancellationToken ct)
    {
        var records = await db.AttendanceRecords
            .Where(a => a.SessionId == session.Id)
            .Include(a => a.Segments)
            .Include(a => a.Student)
            .AsNoTracking()
            .ToListAsync(ct);

        var result = records.Select(r =>
        {
            var t = AttendanceRecorder.Totals(r, session, now);
            return new AttendanceRecordDto(r.StudentId, r.Student!.FullName, t.Status, t.FirstJoinedAt, t.LastLeftAt, t.DurationSeconds, t.ConnectionCount,
                session.Status == SessionStatus.Live && t.IsConnected);
        }).ToList();

        if (session.Status == SessionStatus.Live)
        {
            var seen = records.Select(r => r.StudentId).ToList();
            var notJoined = await db.ClassStudents
                .Where(e => e.ClassId == session.ClassId && e.EnrollmentStatus == EnrollmentStatus.Active && !seen.Contains(e.StudentId))
                .Select(e => new { e.StudentId, e.Student!.FullName })
                .ToListAsync(ct);
            result.AddRange(notJoined.Select(n => new AttendanceRecordDto(n.StudentId, n.FullName, AttendanceStatus.Absent, null, null, 0, 0, false)));
        }

        return [.. result.OrderBy(r => r.FullName, StringComparer.CurrentCultureIgnoreCase)];
    }

    private static (int Page, int Size)? Paging(int? page, int? pageSize)
    {
        var p = page ?? 1;
        var s = pageSize ?? 20;
        return p >= 1 && s is >= 1 and <= MaxPageSize ? (p, s) : null;
    }
}
