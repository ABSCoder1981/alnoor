using System.Threading.Channels;
using ALNoor.Api.Shared.Data;
using ALNoor.Api.Shared.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace ALNoor.Api.Features.Push;

/// <summary>
/// Rings the students of a class that just started (PRD FR-NTF-02), reminder calls (FR-NTF-03), and the teacher when a
/// student asks to start (FR-NTF-04). Runs in the background: the teacher's Start never waits for, or fails because of, Firebase. Calls still waiting when the server stops are dropped (a late call is useless).
/// </summary>
public sealed partial class ClassCallService(
    IServiceScopeFactory scopes, IPushSender push, TimeProvider time, ILogger<ClassCallService> log) : BackgroundService
{
    /// <param name="Id">The live session, or with <paramref name="StartClass"/> the class whose teacher is rung.</param>
    /// <param name="OnlyStudents">Null: every enrolled student.</param>
    private sealed record Job(Guid Id, Guid TenantId, IReadOnlyList<Guid>? OnlyStudents = null, CallReason Reason = CallReason.ClassStarted, bool StartClass = false);

    private readonly Channel<Job> _queue = Channel.CreateUnbounded<Job>(new() { SingleReader = true });

    public void Enqueue(Guid sessionId, Guid tenantId) => Enqueue(new Job(sessionId, tenantId));

    public void EnqueueReminder(Guid sessionId, Guid tenantId, IReadOnlyList<Guid> students) =>
        Enqueue(new Job(sessionId, tenantId, students, CallReason.Teacher));

    public void EnqueueStartClass(Guid classId, Guid tenantId) => Enqueue(new Job(classId, tenantId, StartClass: true));

    private void Enqueue(Job job)
    {
        if (push.IsEnabled)
        {
            _queue.Writer.TryWrite(job);
        }
    }

    /// <summary>
    /// Only phones that are still signed in: signing out, a password reset, deactivation or signing in on another
    /// phone all revoke the sign-in the phone registered with, so it stops ringing without any further step.
    /// </summary>
    internal static IQueryable<PushDevice> ReachablePhones(AlNoorDbContext db, DateTimeOffset now) =>
        db.PushDevices.Where(d => db.RefreshTokens.Any(t => t.FamilyId == d.SessionFamilyId && t.UserId == d.UserId && t.RevokedAt == null && t.ExpiresAt > now));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var job in _queue.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await CallAsync(job, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                CallFailed(log, ex, job.Id); // Keep running for the next class.
            }
        }
    }

    private async Task CallAsync(Job job, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(job.TenantId);
        var db = scope.ServiceProvider.GetRequiredService<AlNoorDbContext>();
        var (title, phones) = job.StartClass ? await TeacherPhoneAsync(db, job.Id, ct) : await StudentPhonesAsync(db, job, ct);
        if (title is null)
        {
            return; // The class ended, or started, in the meantime.
        }

        var devices = await phones.Select(d => new { d.Id, d.Token }).ToListAsync(ct);
        var results = await Task.WhenAll(devices.Select(async d => (d.Id, d.Token, Result: job.StartClass
            ? await push.SendStartClassCallAsync(d.Token, new StartClassCall(job.Id, title), ct)
            : await push.SendClassCallAsync(d.Token, new ClassCall(job.Id, title, job.Reason), ct))));

        foreach (var gone in results.Where(r => r.Result == PushResult.TokenGone))
        {
            // Only if it is still the same token: the phone may have registered a new one meanwhile.
            await db.PushDevices.Where(d => d.Id == gone.Id && d.Token == gone.Token).ExecuteDeleteAsync(ct);
        }

        var sent = results.Count(r => r.Result == PushResult.Sent);
        Called(log, job.Id, sent, results.Length);
    }

    private async Task<(string? Title, IQueryable<PushDevice> Phones)> StudentPhonesAsync(AlNoorDbContext db, Job job, CancellationToken ct)
    {
        var session = await db.ClassSessions
            .Where(s => s.Id == job.Id && s.Status == SessionStatus.Live)
            .Select(s => new { s.ClassId, s.Class!.Title })
            .SingleOrDefaultAsync(ct);
        var phones = ReachablePhones(db, time.GetUtcNow());
        if (job.OnlyStudents is { } only)
        {
            phones = phones.Where(d => only.Contains(d.UserId));
        }

        var classId = session?.ClassId;
        return (session?.Title, phones.Where(d => db.ClassStudents.Any(e => e.ClassId == classId && e.StudentId == d.UserId
            && e.EnrollmentStatus == EnrollmentStatus.Active && e.Student!.IsActive)));
    }

    private async Task<(string? Title, IQueryable<PushDevice> Phones)> TeacherPhoneAsync(AlNoorDbContext db, Guid classId, CancellationToken ct)
    {
        var cls = await db.Classes
            .Where(c => c.Id == classId && c.IsActive && !db.ClassSessions.Any(s => s.ClassId == classId && s.Status == SessionStatus.Live))
            .Select(c => new { c.Title, c.TeacherId })
            .SingleOrDefaultAsync(ct);
        var teacherId = cls?.TeacherId;
        return (cls?.Title, ReachablePhones(db, time.GetUtcNow()).Where(d => d.UserId == teacherId));
    }

    [LoggerMessage(EventId = 7003, Level = LogLevel.Information, Message = "Call for session or class {Id}: sent to {Sent} of {Devices} phones")]
    private static partial void Called(ILogger logger, Guid id, int sent, int devices);

    [LoggerMessage(EventId = 7004, Level = LogLevel.Error, Message = "Call for session or class {Id} failed")]
    private static partial void CallFailed(ILogger logger, Exception exception, Guid id);
}
