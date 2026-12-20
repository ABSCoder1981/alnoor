using ALNoor.Api.Features.LiveKit;
using ALNoor.Api.Features.Push;
using ALNoor.Api.Shared.Audit;
using ALNoor.Api.Shared.Data;
using ALNoor.Api.Shared.Security;
using ALNoor.Api.Shared.Web;
using Microsoft.EntityFrameworkCore;

namespace ALNoor.Api.Features.Sessions;

public enum ReminderState
{
    Ready,

    /// <summary>Rung a moment ago, or the class just started; see <see cref="ReminderStudentDto.WaitSeconds"/>.</summary>
    Wait,
    LimitReached,

    /// <summary>No phone is signed in that can ring.</summary>
    NoPhone,
}

/// <summary>Seconds instead of a time of day: a phone's clock may be wrong.</summary>
public sealed record ReminderStudentDto(Guid Id, string Name, ReminderState State, int TimesRung, int WaitSeconds);

public sealed record ReminderEventDto(string StudentName, string RungBy, DateTimeOffset RungAt);

/// <summary><paramref name="History"/> is for the teacher only.</summary>
public sealed record RemindersDto(IReadOnlyList<ReminderStudentDto> Missing, IReadOnlyList<ReminderEventDto>? History);

/// <summary>One student, or everyone who may be rung now when <paramref name="StudentId"/> is empty.</summary>
public sealed record RingRequest(Guid? StudentId = null);

public sealed record RingResponse(int Rung, RemindersDto Reminders);

/// <summary>
/// Reminder calls (PRD FR-NTF-03): in a live class the teacher, or the one student the teacher chose as class helper,
/// rings enrolled students who are not in the class. It only rings: the phone offers Join and Cancel, nobody can talk
/// or write through it, and the helper gets first names only.
/// </summary>
internal static class ReminderEndpoints
{
    public const string RateLimitPolicy = "session-reminder";
    public const int MaxRingsPerStudent = 3;
    public static readonly TimeSpan Gap = TimeSpan.FromMinutes(3);

    public static IEndpointRouteBuilder MapReminderEndpoints(this IEndpointRouteBuilder app)
    {
        var reminders = app.MapGroup("/api/sessions/{id:guid}/reminders").WithTags("Sessions");
        reminders.MapGet("/", ListAsync).RequireAppUser(UserRole.Teacher, UserRole.Student).RequireRateLimiting(RateLimitPolicy);
        reminders.MapPost("/", RingAsync).RequireAppUser(UserRole.Teacher, UserRole.Student).RequireRateLimiting(RateLimitPolicy);
        return app;
    }

    private static async Task<IResult> ListAsync(
        Guid id, AlNoorDbContext db, CurrentUser current, ILiveKitRoomService rooms, IPushSender push, TimeProvider time, CancellationToken ct)
    {
        var (problem, access) = await AccessAsync(db, current.User, id, ct);
        if (problem is not null)
        {
            return problem;
        }

        try
        {
            var inRoom = await InRoomAsync(rooms, access!.RoomName, ct);
            return TypedResults.Ok(await LoadAsync(db, access, inRoom, push.IsEnabled, time.GetUtcNow(), ct));
        }
        catch (LiveKitUnavailableException)
        {
            return RtcUnavailable();
        }
    }

    private static async Task<IResult> RingAsync(
        Guid id, RingRequest request, AlNoorDbContext db, CurrentUser current, ILiveKitRoomService rooms, IPushSender push,
        ClassCallService calls, AuditLogger audit, TimeProvider time, CancellationToken ct)
    {
        var (problem, access) = await AccessAsync(db, current.User, id, ct);
        if (problem is not null)
        {
            return problem;
        }

        HashSet<Guid> inRoom;
        try
        {
            inRoom = await InRoomAsync(rooms, access!.RoomName, ct);
        }
        catch (LiveKitUnavailableException)
        {
            return RtcUnavailable();
        }

        // Lock the session row, so the teacher and the helper tapping at the same moment cannot both pass the limits.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM \"ClassSessions\" WHERE \"Id\" = {id} FOR UPDATE").ToListAsync(ct);

        var now = time.GetUtcNow();
        var missing = (await LoadAsync(db, access, inRoom, push.IsEnabled, now, ct)).Missing;
        if (request.StudentId is { } one && Refusal(one, inRoom, missing) is { } refusal)
        {
            return refusal;
        }

        var ring = missing.Where(s => s.State == ReminderState.Ready && (request.StudentId is null || s.Id == request.StudentId)).Select(s => s.Id).ToList();
        if (ring.Count > 0)
        {
            db.SessionReminders.AddRange(ring.Select(s => new SessionReminder { SessionId = id, StudentId = s, RungByUserId = current.Id, CreatedAt = now }));
            audit.Add(AuditActions.ReminderRung, current.Id, nameof(ClassSession), id, new { studentIds = ring });
            await db.SaveChangesAsync(ct);
        }

        await transaction.CommitAsync(ct);
        if (ring.Count > 0)
        {
            calls.EnqueueReminder(id, access.TenantId, ring, access.IsTeacher ? CallReason.Teacher : CallReason.Helper);
        }

        return TypedResults.Ok(new RingResponse(ring.Count, await LoadAsync(db, access, inRoom, push.IsEnabled, now, ct)));
    }

    private static Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult? Refusal(Guid student, HashSet<Guid> inRoom, IReadOnlyList<ReminderStudentDto> missing) =>
        missing.SingleOrDefault(s => s.Id == student) switch
        {
            null when inRoom.Contains(student) => Problems.Conflict("ALREADY_IN_CLASS", "This student is already in the class."),
            null => Problems.NotFound(),
            { State: ReminderState.NoPhone } => Problems.Conflict("PHONE_NOT_REACHABLE", "This student's phone cannot be rung. They need to open the app and sign in."),
            { State: ReminderState.LimitReached } => Problems.Conflict("REMINDER_LIMIT", $"This student was already reminded {MaxRingsPerStudent} times in this class."),
            { State: ReminderState.Wait } => Problems.Conflict("REMINDER_TOO_SOON", "This student's phone rang a moment ago. Wait a little before ringing again."),
            _ => null,
        };

    private sealed record Access(Guid SessionId, Guid ClassId, Guid TenantId, string RoomName, DateTimeOffset StartedAt, Guid UserId, bool IsTeacher);

    /// <summary>The class's teacher, or its helper while enrolled and not removed from this class. Only while live.</summary>
    private static async Task<(IResult? Problem, Access? Access)> AccessAsync(AlNoorDbContext db, User user, Guid id, CancellationToken ct)
    {
        var row = await db.ClassSessions.Where(s => s.Id == id)
            .Select(s => new { s.ClassId, s.Class!.TenantId, s.Class.TeacherId, s.Class.HelperStudentId, s.RoomName, s.Status, s.StartedAt })
            .SingleOrDefaultAsync(ct);
        if (row is null)
        {
            return (Problems.NotFound(), null);
        }

        var isTeacher = row.TeacherId == user.Id;
        if (!isTeacher)
        {
            var enrolled = user.Role == UserRole.Student && await db.ClassStudents.AnyAsync(
                e => e.ClassId == row.ClassId && e.StudentId == user.Id && e.EnrollmentStatus == EnrollmentStatus.Active, ct);
            if (!enrolled)
            {
                return (Problems.NotFound(), null);
            }

            if (row.HelperStudentId != user.Id)
            {
                return (Problems.Forbidden("NOT_CLASS_HELPER", "Only the teacher or the class helper can ring students."), null);
            }

            if (await db.SessionParticipantBlocks.AnyAsync(b => b.SessionId == id && b.UserId == user.Id, ct))
            {
                return (Problems.Forbidden("REMOVED_FROM_SESSION", "The teacher removed you from this class. You can join the next one."), null);
            }
        }

        return row.Status == SessionStatus.Live
            ? (null, new Access(id, row.ClassId, row.TenantId, row.RoomName, row.StartedAt, user.Id, isTeacher))
            : (Problems.Conflict("SESSION_NOT_LIVE", "This class is not live right now."), null);
    }

    private static async Task<HashSet<Guid>> InRoomAsync(ILiveKitRoomService rooms, string room, CancellationToken ct) =>
        [.. (await rooms.ListParticipantsAsync(room, ct)).Select(p => Guid.TryParse(p.Identity, out var g) ? g : Guid.Empty)];

    private static async Task<RemindersDto> LoadAsync(
        AlNoorDbContext db, Access access, HashSet<Guid> inRoom, bool callsEnabled, DateTimeOffset now, CancellationToken ct)
    {
        var reachable = ClassCallService.ReachablePhones(db, now);
        var students = await db.ClassStudents
            .Where(e => e.ClassId == access.ClassId && e.EnrollmentStatus == EnrollmentStatus.Active && e.Student!.IsActive && e.StudentId != access.UserId
                && !db.SessionParticipantBlocks.Any(b => b.SessionId == access.SessionId && b.UserId == e.StudentId))
            .OrderBy(e => e.Student!.FullName)
            .Select(e => new { e.StudentId, e.Student!.FullName, HasPhone = reachable.Any(d => d.UserId == e.StudentId) })
            .ToListAsync(ct);
        var rings = await db.SessionReminders.Where(r => r.SessionId == access.SessionId)
            .OrderByDescending(r => r.CreatedAt)
            .Select(r => new { r.StudentId, r.CreatedAt, Student = r.Student!.FullName, RungBy = r.RungBy!.FullName })
            .ToListAsync(ct);

        var missing = students.Where(s => !inRoom.Contains(s.StudentId)).Select(s =>
        {
            var mine = rings.Where(r => r.StudentId == s.StudentId).ToList();
            // The start of the class rang every phone already, so it counts for the pause but not for the limit.
            var wait = (mine.Count > 0 ? mine[0].CreatedAt : access.StartedAt) + Gap - now;
            var state = !callsEnabled || !s.HasPhone ? ReminderState.NoPhone
                : mine.Count >= MaxRingsPerStudent ? ReminderState.LimitReached
                : wait > TimeSpan.Zero ? ReminderState.Wait
                : ReminderState.Ready;
            return new ReminderStudentDto(
                s.StudentId, access.IsTeacher ? s.FullName : SessionEndpoints.FirstName(s.FullName), state, mine.Count,
                state == ReminderState.Wait ? (int)Math.Ceiling(wait.TotalSeconds) : 0);
        }).ToList();

        return new RemindersDto(missing, access.IsTeacher ? rings.Select(r => new ReminderEventDto(r.Student, r.RungBy, r.CreatedAt)).ToList() : null);
    }

    private static Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult RtcUnavailable() =>
        Problems.Create(StatusCodes.Status502BadGateway, "RTC_UNAVAILABLE", "The live classroom service is not available. Try again in a moment.");
}
