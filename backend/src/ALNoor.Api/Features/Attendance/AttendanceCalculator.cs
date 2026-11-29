using ALNoor.Api.Shared.Data;

namespace ALNoor.Api.Features.Attendance;

/// <summary>A connection interval as stored (JoinedAt is null while only the leave event has arrived).</summary>
public readonly record struct SegmentTimes(DateTimeOffset? JoinedAt, DateTimeOffset? LeftAt);

public sealed record AttendanceTotals(
    int DurationSeconds,
    DateTimeOffset? FirstJoinedAt,
    DateTimeOffset? LastLeftAt,
    int ConnectionCount,
    bool IsConnected,
    AttendanceStatus Status);

/// <summary>Attendance rules of PRD 19.1, as pure functions.</summary>
public static class AttendanceCalculator
{
    /// <summary>A student who rejoins within this time is treated as connected during the gap.</summary>
    public static readonly TimeSpan ReconnectGrace = TimeSpan.FromSeconds(60);

    /// <summary>Present if connected at least this long [PRD ASSUMPTION: 1 min].</summary>
    public static readonly TimeSpan PresentThreshold = TimeSpan.FromMinutes(1);

    /// <param name="segments">The student's segments in this session.</param>
    /// <param name="sessionStart">Time is never counted before the session started.</param>
    /// <param name="until">Session end, or "now" while the session is live; open segments run until here.</param>
    public static AttendanceTotals Compute(IEnumerable<SegmentTimes> segments, DateTimeOffset sessionStart, DateTimeOffset until)
    {
        ArgumentNullException.ThrowIfNull(segments);
        var joined = segments.Where(s => s.JoinedAt is not null).ToList();

        var intervals = joined
            .Select(s => (Start: Max(s.JoinedAt!.Value, sessionStart), End: Min(s.LeftAt ?? until, until)))
            .Where(i => i.End > i.Start)
            .OrderBy(i => i.Start)
            .ToList();

        var total = TimeSpan.Zero;
        (DateTimeOffset Start, DateTimeOffset End)? current = null;
        foreach (var i in intervals)
        {
            if (current is { } c && i.Start - c.End <= ReconnectGrace)
            {
                current = (c.Start, Max(c.End, i.End)); // Overlap or short gap: one continuous stay (FR-ATT-02).
            }
            else
            {
                if (current is { } done)
                {
                    total += done.End - done.Start;
                }

                current = i;
            }
        }

        if (current is { } last)
        {
            total += last.End - last.Start;
        }

        var isConnected = joined.Any(s => s.LeftAt is null);
        var seconds = (int)total.TotalSeconds;
        return new AttendanceTotals(
            seconds,
            joined.Count == 0 ? null : joined.Min(s => s.JoinedAt),
            joined.Count == 0 || isConnected ? null : joined.Max(s => s.LeftAt),
            joined.Count,
            isConnected,
            seconds >= PresentThreshold.TotalSeconds ? AttendanceStatus.Present : AttendanceStatus.Absent);
    }

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;

    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;
}
