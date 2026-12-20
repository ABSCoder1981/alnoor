using ALNoor.Api.Features.Push;
using ALNoor.Api.Features.Sessions;
using ALNoor.Api.Shared.Audit;
using ALNoor.Api.Shared.Data;
using ALNoor.Api.Shared.Security;
using ALNoor.Api.Shared.Web;
using Microsoft.EntityFrameworkCore;

namespace ALNoor.Api.Features.Classes;

public enum TeacherCallState
{
    Ready,

    /// <summary>Not around a weekly class time.</summary>
    NotNow,

    /// <summary>The teacher already held and ended the class of this time.</summary>
    ClassHeld,

    /// <summary>The teacher has no signed-in phone that can ring.</summary>
    NoPhone,
    LimitReached,

    /// <summary>Rung a moment ago; see <see cref="TeacherCallDto.WaitSeconds"/>.</summary>
    Wait,

    /// <summary>The teacher is teaching another class.</summary>
    TeacherBusy,
}

/// <summary>For the student who may ring the teacher. Seconds instead of a time of day: a phone's clock may be wrong.</summary>
public sealed record TeacherCallDto(TeacherCallState State, int TimesRung, int WaitSeconds);

/// <summary>
/// "Please start the class" (PRD FR-NTF-04): the one student the teacher allowed rings the teacher's phone around the
/// class time while the class is not live. It only rings: the phone offers Start class and Cancel, nobody can talk.
/// </summary>
internal static class TeacherCalls
{
    public const int MaxRingsPerClassTime = 3;
    public static readonly TimeSpan Gap = TimeSpan.FromMinutes(3);
    public static readonly TimeSpan Before = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan After = TimeSpan.FromMinutes(5);

    public static IEndpointRouteBuilder MapTeacherCallEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/classes/{id:guid}/call-teacher", RingAsync).RequireAppUser(UserRole.Student)
            .RequireRateLimiting(ReminderEndpoints.RateLimitPolicy).WithTags("Classes");
        return app;
    }

    /// <summary>Null unless <paramref name="userId"/> is the student who may ring and the class is not live. Needs the class with its schedule.</summary>
    public static async Task<TeacherCallDto?> StatusAsync(
        AlNoorDbContext db, Class cls, IReadOnlyList<ClassSchedule> schedule, bool isLive, Guid userId, bool callsEnabled, DateTimeOffset now, CancellationToken ct)
    {
        if (isLive || cls.CallerStudentId != userId)
        {
            return null;
        }

        var slots = schedule.Select(s => new ScheduleSlot(s.DayOfWeek, s.StartTimeLocal, s.DurationMinutes)).ToList();
        if (ScheduleCalculator.FindIanaZone(cls.TimeZoneId) is not { } zone || ScheduleCalculator.CurrentStart(slots, zone, now, Before, After) is not { } start)
        {
            return new TeacherCallDto(TeacherCallState.NotNow, 0, 0);
        }

        var since = start - Before;
        var reachable = ClassCallService.ReachablePhones(db, now);
        var facts = await db.Classes.Where(c => c.Id == cls.Id).Select(c => new
        {
            Held = db.ClassSessions.Any(s => s.ClassId == c.Id && s.EndReason == SessionEndReason.Teacher && s.EndedAt >= start),
            Busy = db.ClassSessions.Any(s => s.Class!.TeacherId == c.TeacherId && s.Status == SessionStatus.Live),
            HasPhone = reachable.Any(d => d.UserId == c.TeacherId),
            Rung = db.TeacherCalls.Count(t => t.ClassId == c.Id && t.CreatedAt >= since),
            Last = db.TeacherCalls.Where(t => t.ClassId == c.Id && t.CreatedAt >= since).Max(t => (DateTimeOffset?)t.CreatedAt),
        }).SingleAsync(ct);

        var wait = facts.Last is { } last ? last + Gap - now : TimeSpan.Zero;
        var state = facts.Held ? TeacherCallState.ClassHeld
            : !callsEnabled || !facts.HasPhone ? TeacherCallState.NoPhone
            : facts.Rung >= MaxRingsPerClassTime ? TeacherCallState.LimitReached
            : wait > TimeSpan.Zero ? TeacherCallState.Wait
            : facts.Busy ? TeacherCallState.TeacherBusy
            : TeacherCallState.Ready;
        return new TeacherCallDto(state, facts.Rung, state == TeacherCallState.Wait ? (int)Math.Ceiling(wait.TotalSeconds) : 0);
    }

    private static async Task<IResult> RingAsync(
        Guid id, AlNoorDbContext db, CurrentUser current, IPushSender push, ClassCallService calls, AuditLogger audit, TimeProvider time, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Lock the class row, so two taps at the same moment cannot both pass the limits.
        await db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM \"Classes\" WHERE \"Id\" = {id} AND \"CallerStudentId\" = {current.Id} FOR UPDATE").ToListAsync(ct);
        var cls = await ClassEndpoints.Visible(db, current.User).Include(c => c.Schedule).AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct);
        if (cls is null)
        {
            return Problems.NotFound();
        }

        if (cls.CallerStudentId != current.Id)
        {
            return Problems.Forbidden("NOT_ALLOWED_TO_CALL", "Your teacher has not allowed you to call.");
        }

        var now = time.GetUtcNow();
        var isLive = await db.ClassSessions.AnyAsync(s => s.ClassId == id && s.Status == SessionStatus.Live, ct);
        var status = await StatusAsync(db, cls, cls.Schedule, isLive, current.Id, push.IsEnabled, now, ct);
        if (Refusal(status) is { } refusal)
        {
            return refusal;
        }

        db.TeacherCalls.Add(new TeacherCall { ClassId = id, StudentId = current.Id, CreatedAt = now });
        audit.Add(AuditActions.TeacherRung, current.Id, nameof(Class), id);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        calls.EnqueueStartClass(id, cls.TenantId);

        return TypedResults.Ok(await StatusAsync(db, cls, cls.Schedule, isLive, current.Id, push.IsEnabled, now, ct));
    }

    private static Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult? Refusal(TeacherCallDto? status) => status?.State switch
    {
        null => Problems.Conflict("SESSION_LIVE", "The class has already started. You can join now."),
        TeacherCallState.NotNow => Problems.Conflict("NOT_CLASS_TIME", "You can call the teacher from 10 minutes before the class until 5 minutes after it."),
        TeacherCallState.ClassHeld => Problems.Conflict("CLASS_ALREADY_HELD", "The teacher has already ended this class."),
        TeacherCallState.NoPhone => Problems.Conflict("PHONE_NOT_REACHABLE", "The teacher's phone cannot be rung right now."),
        TeacherCallState.LimitReached => Problems.Conflict("REMINDER_LIMIT", $"You already called the teacher {MaxRingsPerClassTime} times for this class."),
        TeacherCallState.Wait => Problems.Conflict("REMINDER_TOO_SOON", "The teacher's phone rang a moment ago. Wait a little before calling again."),
        TeacherCallState.TeacherBusy => Problems.Conflict("TEACHER_BUSY", "The teacher is teaching another class right now."),
        _ => null,
    };
}
