using System.ComponentModel.DataAnnotations;
using ALNoor.Api.Features.LiveKit;
using ALNoor.Api.Features.Usage;
using ALNoor.Api.Shared.Data;
using ALNoor.Api.Shared.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ALNoor.Api.Features.Sessions;

/// <summary>Session settings (section "Sessions").</summary>
public sealed class SessionsOptions
{
    public const string SectionName = "Sessions";

    /// <summary>End a live session when the teacher has been out of the room this long (FR-SES-04, default 10 min).</summary>
    [Range(1, 180)]
    public int AutoEndMinutes { get; set; } = 10;

    /// <summary>How often the monitor checks live sessions.</summary>
    [Range(5, 600)]
    public int MonitorIntervalSeconds { get; set; } = 60;

    /// <summary>Tests switch the timer off and call <see cref="SessionMonitor.RunOnceAsync"/> themselves.</summary>
    public bool MonitorEnabled { get; set; } = true;
}

/// <summary>
/// Background check of live sessions (FR-SES-04): asks LiveKit who is in each room; while the teacher is there,
/// remembers when; once the teacher (and so possibly everyone) has been absent for AutoEndMinutes, ends the session
/// with reason Timeout. An empty room counts as "teacher absent". If LiveKit cannot be reached nothing is ended,
/// because absence cannot be told apart from an outage. Also raises usage alerts (PRD 14.8).
/// </summary>
public sealed class SessionMonitor(
    IServiceScopeFactory scopes, IOptions<SessionsOptions> options, TimeProvider time, ILogger<SessionMonitor> log) : BackgroundService
{
    private DateTimeOffset? _lastRetentionRun;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.MonitorEnabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.MonitorIntervalSeconds), time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                SessionLog.MonitorRunFailed(log, ex); // Keep running; the next tick tries again.
            }
        }
    }

    public async Task RunOnceAsync(CancellationToken ct)
    {
        List<Guid> live;
        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AlNoorDbContext>();
            live = await db.ClassSessions.IgnoreQueryFilters().Where(s => s.Status == SessionStatus.Live).Select(s => s.Id).ToListAsync(ct);
        }

        foreach (var id in live)
        {
            try
            {
                await CheckAsync(id, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                SessionLog.MonitorCheckFailed(log, ex, id);
            }
        }

        using (var scope = scopes.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<UsageService>().RaiseAlertsAsync(ct);
        }

        // Data retention (PRD M13), once a day.
        var now = time.GetUtcNow();
        if (_lastRetentionRun is null || now - _lastRetentionRun >= TimeSpan.FromDays(1))
        {
            using var scope = scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<RetentionService>().CleanAsync(ct);
            _lastRetentionRun = now;
        }
    }

    private async Task CheckAsync(Guid sessionId, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<AlNoorDbContext>();
        var row = await db.ClassSessions.IgnoreQueryFilters()
            .Where(s => s.Id == sessionId && s.Status == SessionStatus.Live)
            .Select(s => new { Session = s, s.Class!.TeacherId, s.Class.TenantId })
            .SingleOrDefaultAsync(ct);
        if (row is null)
        {
            return;
        }

        services.GetRequiredService<TenantContext>().Set(row.TenantId); // Audit entries get the class's tenant.

        IReadOnlyList<LiveKitParticipant> inRoom;
        try
        {
            inRoom = await services.GetRequiredService<ILiveKitRoomService>().ListParticipantsAsync(row.Session.RoomName, ct);
        }
        catch (LiveKitUnavailableException ex)
        {
            SessionLog.MonitorCheckFailed(log, ex, sessionId);
            return;
        }

        var now = time.GetUtcNow();
        if (inRoom.Any(p => p.Identity == row.TeacherId.ToString()))
        {
            await db.ClassSessions.IgnoreQueryFilters()
                .Where(s => s.Id == sessionId)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.TeacherLastSeenAt, now), ct);
            return;
        }

        var absentSince = row.Session.TeacherLastSeenAt ?? row.Session.StartedAt;
        var limit = TimeSpan.FromMinutes(options.Value.AutoEndMinutes);
        if (now - absentSince >= limit)
        {
            await services.GetRequiredService<SessionCloser>().EndAsync(sessionId, SessionEndReason.Timeout, actorUserId: null, ct);
            SessionLog.AutoEnded(log, sessionId, options.Value.AutoEndMinutes);
        }
    }
}
