using System.Threading.Channels;
using ALNoor.Api.Shared.Data;
using ALNoor.Api.Shared.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace ALNoor.Api.Features.Push;

/// <summary>
/// Rings the students of a class that just started (PRD FR-NTF-02). Runs in the background: the teacher's Start never
/// waits for, or fails because of, Firebase. Calls still waiting when the server stops are dropped (a late call is useless).
/// </summary>
public sealed partial class ClassCallService(
    IServiceScopeFactory scopes, IPushSender push, TimeProvider time, ILogger<ClassCallService> log) : BackgroundService
{
    private readonly Channel<(Guid SessionId, Guid TenantId)> _queue = Channel.CreateUnbounded<(Guid, Guid)>(new() { SingleReader = true });

    public void Enqueue(Guid sessionId, Guid tenantId)
    {
        if (push.IsEnabled)
        {
            _queue.Writer.TryWrite((sessionId, tenantId));
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var (sessionId, tenantId) in _queue.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await CallAsync(sessionId, tenantId, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                CallFailed(log, ex, sessionId); // Keep running for the next class.
            }
        }
    }

    private async Task CallAsync(Guid sessionId, Guid tenantId, CancellationToken ct)
    {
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

        // Only phones that are still signed in: signing out, a password reset, deactivation or signing in on another
        // phone all revoke the sign-in the phone registered with, so it stops ringing without any further step.
        var now = time.GetUtcNow();
        var devices = await db.PushDevices
            .Where(d => db.ClassStudents.Any(e => e.ClassId == session.ClassId && e.StudentId == d.UserId
                && e.EnrollmentStatus == EnrollmentStatus.Active && e.Student!.IsActive))
            .Where(d => db.RefreshTokens.Any(t => t.FamilyId == d.SessionFamilyId && t.UserId == d.UserId && t.RevokedAt == null && t.ExpiresAt > now))
            .Select(d => new { d.Id, d.Token })
            .ToListAsync(ct);

        var call = new ClassCall(sessionId, session.Title);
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
