using System.ComponentModel.DataAnnotations;
using ALNoor.Api.Features.Attendance;
using ALNoor.Api.Shared.Audit;
using ALNoor.Api.Shared.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ALNoor.Api.Features.Usage;

/// <summary>LiveKit plan allowance (section "Usage"). Default: Build (free) plan, 5,000 participant-minutes (PRD 14.7).</summary>
public sealed class UsageOptions
{
    public const string SectionName = "Usage";

    [Range(1, 100_000_000)]
    public int MonthlyParticipantMinutes { get; set; } = 5000;
}

/// <param name="AlertPercent">Highest alert level reached this month (60, 80 or 95), or null.</param>
public sealed record UsageDto(DateOnly Month, int UsedMinutes, int AllowanceMinutes, int Percent, int? AlertPercent);

/// <summary>
/// PRD 14.8: estimates this month's LiveKit participant-minutes from our own data and raises alerts at 60/80/95 %.
/// Students: their attendance time. Teacher: the whole session (a slight over-estimate, which is the safe side).
/// LiveKit counts per project and resets on the 1st (UTC), so this is not per tenant.
/// The LiveKit Cloud dashboard remains the source of truth; check it weekly during the pilot.
/// </summary>
public sealed partial class UsageService(
    AlNoorDbContext db, IOptions<UsageOptions> options, AuditLogger audit, TimeProvider time, ILogger<UsageService> log)
{
    public static readonly int[] AlertThresholds = [60, 80, 95];

    public async Task<UsageDto> CurrentAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var month = new DateOnly(now.Year, now.Month, 1);
        var monthStart = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);

        var sessions = await db.ClassSessions.IgnoreQueryFilters()
            .Where(s => s.StartedAt >= monthStart || s.EndedAt == null || s.EndedAt >= monthStart)
            .AsNoTracking()
            .ToListAsync(ct);
        var ids = sessions.Select(s => s.Id).ToList();
        var records = await db.AttendanceRecords.IgnoreQueryFilters()
            .Include(a => a.Segments)
            .Where(a => ids.Contains(a.SessionId))
            .AsNoTracking()
            .ToListAsync(ct);

        double seconds = 0;
        foreach (var s in sessions)
        {
            var end = s.EndedAt ?? now;
            var start = s.StartedAt < monthStart ? monthStart : s.StartedAt;
            if (end > start)
            {
                seconds += (end - start).TotalSeconds; // Teacher.
            }
        }

        foreach (var r in records)
        {
            var session = sessions.First(s => s.Id == r.SessionId);
            var clipped = new ClassSession { RoomName = session.RoomName, StartedAt = session.StartedAt < monthStart ? monthStart : session.StartedAt, EndedAt = session.EndedAt };
            seconds += AttendanceRecorder.Totals(r, clipped, now).DurationSeconds;
        }

        var used = (int)Math.Ceiling(seconds / 60);
        var allowance = options.Value.MonthlyParticipantMinutes;
        var percent = (int)Math.Min(999, Math.Floor(used * 100.0 / allowance));
        var alert = AlertThresholds.Where(t => percent >= t).Select(t => (int?)t).LastOrDefault();
        return new UsageDto(month, used, allowance, percent, alert);
    }

    /// <summary>Records each threshold once per month, logs a warning and writes an audit entry (PRD 14.8 step 3).</summary>
    public async Task RaiseAlertsAsync(CancellationToken ct)
    {
        var usage = await CurrentAsync(ct);
        foreach (var threshold in AlertThresholds.Where(t => usage.Percent >= t))
        {
            var inserted = await db.Database.ExecuteSqlAsync(
                $"INSERT INTO \"UsageAlerts\" (\"Id\", \"Month\", \"ThresholdPercent\", \"UsedMinutes\", \"AllowanceMinutes\", \"CreatedAt\") VALUES ({Guid.CreateVersion7()}, {usage.Month}, {threshold}, {usage.UsedMinutes}, {usage.AllowanceMinutes}, {time.GetUtcNow()}) ON CONFLICT (\"Month\", \"ThresholdPercent\") DO NOTHING",
                ct);
            if (inserted == 1)
            {
                UsageAlertRaised(log, threshold, usage.UsedMinutes, usage.AllowanceMinutes, usage.Month);
                audit.Add(AuditActions.UsageAlert, null, details: new { threshold, usage.UsedMinutes, usage.AllowanceMinutes, month = usage.Month });
                await db.SaveChangesAsync(ct);
            }
        }
    }

    [LoggerMessage(EventId = 5001, Level = LogLevel.Warning,
        Message = "LiveKit usage alert: {Threshold}% reached ({Used} of {Allowance} participant-minutes in {Month}). At 80% the owner decides: switch plan or reduce use (PRD 14.8).")]
    private static partial void UsageAlertRaised(ILogger logger, int threshold, int used, int allowance, DateOnly month);
}
