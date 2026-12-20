using System.Threading.Channels;
using ALNoor.Api.Shared.Data;
using ALNoor.Api.Shared.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace ALNoor.Api.Features.Push;

/// <summary>
/// Rings the students of a class that just started (PRD FR-NTF-02), and reminder calls (FR-NTF-03). Runs in the background: the teacher's Start never
/// waits for, or fails because of, Firebase. Calls still waiting when the server stops are dropped (a late call is useless).
/// </summary>
public sealed partial class ClassCallService(
    IServiceScopeFactory scopes, IPushSender push, TimeProvider time, ILogger<ClassCallService> log) : BackgroundService
{
    /// <param name="OnlyStudents">Null: every enrolled student.</param>
    private sealed record Job(Guid SessionId, Guid TenantId, IReadOnlyList<Guid>? OnlyStudents, CallReason Reason);

    private readonly Channel<Job> _queue = Channel.CreateUnbounded<Job>(new() { SingleReader = true });

    public void Enqueue(Guid sessionId, Guid tenantId) => Enqueue(new Job(sessionId, tenantId, null, CallReason.ClassStarted));

    public void EnqueueReminder(Guid sessionId, Guid tenantId, IReadOnlyList<Guid> students, CallReason reason) =>
        Enqueue(new Job(sessionId, tenantId, students, reason));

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
                CallFailed(log, ex, job.SessionId); // Keep running for the next class.
            }
        }
    }

    private async Task CallAsync(Job job, CancellationToken ct)
    {
        var (sessionId, tenantId, only, reason) = job;
        using var scope = scopes.CreateScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<AlNoorDbContext>();

        var session = await db.ClassSessions
            .Where(s => s.Id == sessionId && s.Status == SessionStatus.Live)
            .Select(s => new { s.ClassId, s.Class!.Title })
            .SingleOrDefaultAsync(ct);
        if (session is null)
        {
            return; // Already ended.
        }

        var phones = ReachablePhones(db, time.GetUtcNow());
        if (only is not null)
        {
            phones = phones.Where(d => only.Contains(d.UserId));
        }

        var devices = await phones
            .Where(d => db.ClassStudents.Any(e => e.ClassId == session.ClassId && e.StudentId == d.UserId
                && e.EnrollmentStatus == EnrollmentStatus.Active && e.Student!.IsActive))
            .Select(d => new { d.Id, d.Token })
            .ToListAsync(ct);

        var call = new ClassCall(sessionId, session.Title, reason);
        var results = await Task.WhenAll(devices.Select(async d => (d.Id, d.Token, Result: await push.SendClassCallAsync(d.Token, call, ct))));

        foreach (var gone in results.Where(r => r.Result == PushResult.TokenGone))
        {
            // Only if it is still the same token: the phone may have registered a new one meanwhile.
            await db.PushDevices.Where(d => d.Id == gone.Id && d.Token == gone.Token).ExecuteDeleteAsync(ct);
        }

        var sent = results.Count(r => r.Result == PushResult.Sent);
        Called(log, sessionId, sent, results.Length);
    }

    [LoggerMessage(EventId = 7003, Level = LogLevel.Information, Message = "Class call for session {SessionId}: sent to {Sent} of {Devices} phones")]
    private static partial void Called(ILogger logger, Guid sessionId, int sent, int devices);

    [LoggerMessage(EventId = 7004, Level = LogLevel.Error, Message = "Class call for session {SessionId} failed")]
    private static partial void CallFailed(ILogger logger, Exception exception, Guid sessionId);
}
