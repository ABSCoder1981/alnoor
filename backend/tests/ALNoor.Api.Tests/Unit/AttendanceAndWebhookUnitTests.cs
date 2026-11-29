using System.Text;
using ALNoor.Api.Features.Attendance;
using ALNoor.Api.Features.LiveKit;
using ALNoor.Api.Features.Webhooks;
using ALNoor.Api.Shared.Data;
using ALNoor.Api.Tests.Infrastructure;
using Microsoft.Extensions.Options;

namespace ALNoor.Api.Tests.Unit;

public sealed class AttendanceCalculatorTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 29, 10, 0, 0, TimeSpan.Zero);

    private static SegmentTimes Seg(int joinMin, int? leftMin, int joinSec = 0, int leftSec = 0) =>
        new(Start.AddMinutes(joinMin).AddSeconds(joinSec), leftMin is null ? null : Start.AddMinutes(leftMin.Value).AddSeconds(leftSec));

    [Fact]
    public void Short_gaps_are_merged_and_long_gaps_are_not()
    {
        // 1–4 min, back after 30 s (merged), 4:30–6; then away 2 min (not merged), 8–9.
        var totals = AttendanceCalculator.Compute([Seg(1, 4), Seg(4, 6, joinSec: 30), Seg(8, 9)], Start, Start.AddMinutes(60));

        Assert.Equal(6 * 60, totals.DurationSeconds); // 1→6 (5 min incl. the short gap) + 8→9 (1 min).
        Assert.Equal(3, totals.ConnectionCount);
        Assert.Equal(Start.AddMinutes(1), totals.FirstJoinedAt);
        Assert.Equal(Start.AddMinutes(9), totals.LastLeftAt);
        Assert.Equal(AttendanceStatus.Present, totals.Status);
        Assert.False(totals.IsConnected);
    }

    [Fact]
    public void Gap_of_exactly_sixty_seconds_counts_as_present()
    {
        var totals = AttendanceCalculator.Compute([Seg(0, 1), Seg(2, 3)], Start, Start.AddMinutes(10));
        Assert.Equal(3 * 60, totals.DurationSeconds);
    }

    [Fact]
    public void Time_is_capped_to_the_session_and_open_segments_run_until_the_end()
    {
        var before = new SegmentTimes(Start.AddMinutes(-5), Start.AddMinutes(2));
        var open = new SegmentTimes(Start.AddMinutes(8), null);

        var totals = AttendanceCalculator.Compute([before, open], Start, Start.AddMinutes(10));

        Assert.Equal(4 * 60, totals.DurationSeconds); // 0→2 and 8→10.
        Assert.True(totals.IsConnected);
        Assert.Null(totals.LastLeftAt);
    }

    [Fact]
    public void Overlapping_connections_are_not_counted_twice_and_leave_only_segments_are_ignored()
    {
        var leaveOnly = new SegmentTimes(null, Start.AddMinutes(9));
        var totals = AttendanceCalculator.Compute([Seg(0, 5), Seg(3, 6), leaveOnly], Start, Start.AddMinutes(10));

        Assert.Equal(6 * 60, totals.DurationSeconds);
        Assert.Equal(2, totals.ConnectionCount);
    }

    [Fact]
    public void Under_one_minute_is_absent()
    {
        Assert.Equal(AttendanceStatus.Absent, AttendanceCalculator.Compute([Seg(0, 0, leftSec: 59)], Start, Start.AddHours(1)).Status);
        Assert.Equal(AttendanceStatus.Present, AttendanceCalculator.Compute([Seg(0, 1)], Start, Start.AddHours(1)).Status);
        Assert.Equal(AttendanceStatus.Absent, AttendanceCalculator.Compute([], Start, Start.AddHours(1)).Status);
    }
}

public sealed class LiveKitWebhookVerifierTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 10, 0, 0, TimeSpan.Zero);

    private static LiveKitWebhookVerifier Verifier(DateTimeOffset now) => new(
        Options.Create(new LiveKitOptions { Url = new Uri(ApiFactory.LiveKitUrl), ApiKey = ApiFactory.LiveKitApiKey, ApiSecret = ApiFactory.LiveKitApiSecret }),
        new FixedTimeProvider(now));

    private static readonly string Body = LiveKitWebhooks.Body("participant_joined", "s_abc", "u1", "PA_1", Now);

    [Fact]
    public async Task Accepts_a_livekit_signed_body_with_or_without_bearer()
    {
        var token = LiveKitWebhooks.Sign(Body, Now);
        Assert.True(await Verifier(Now).IsValidAsync(token, Encoding.UTF8.GetBytes(Body)));
        Assert.True(await Verifier(Now.AddMinutes(4)).IsValidAsync("Bearer " + token, Encoding.UTF8.GetBytes(Body)));
    }

    [Fact]
    public async Task Rejects_wrong_secret_wrong_key_changed_body_expired_and_missing_tokens()
    {
        var bytes = Encoding.UTF8.GetBytes(Body);
        Assert.False(await Verifier(Now).IsValidAsync(LiveKitWebhooks.Sign(Body, Now, secret: "another-secret-0123456789-abcdefghijk"), bytes));
        Assert.False(await Verifier(Now).IsValidAsync(LiveKitWebhooks.Sign(Body, Now, key: "other-key"), bytes));
        Assert.False(await Verifier(Now).IsValidAsync(LiveKitWebhooks.Sign(Body, Now), Encoding.UTF8.GetBytes(Body.Replace("u1", "u2", StringComparison.Ordinal))));
        Assert.False(await Verifier(Now.AddMinutes(7)).IsValidAsync(LiveKitWebhooks.Sign(Body, Now), bytes)); // 5 min + 1 min skew.
        Assert.False(await Verifier(Now).IsValidAsync(null, bytes));
        Assert.False(await Verifier(Now).IsValidAsync("not-a-jwt", bytes));
    }
}

public sealed class LiveKitWebhookEventTests
{
    [Fact]
    public void Parses_the_livekit_format_and_stores_no_secrets_or_names()
    {
        var at = new DateTimeOffset(2026, 11, 29, 10, 0, 7, TimeSpan.Zero);
        var body = LiveKitWebhooks.Body("participant_left", "s_room", "user-1", "PA_9", at, "EV_abc");

        var e = LiveKitWebhookEvent.Parse(Encoding.UTF8.GetBytes(body))!;

        Assert.Equal(("EV_abc", "participant_left", at, "s_room", "user-1", "PA_9"), (e.Id, e.Type, e.CreatedAt, e.RoomName, e.ParticipantIdentity, e.ParticipantSid));
        var stored = e.ToStoredPayload();
        Assert.DoesNotContain("turn", stored, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Someone", stored, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"event":"room_started","createdAt":"1795926733"}""")]
    [InlineData("""{"id":"EV_1","createdAt":"1795926733"}""")]
    [InlineData("""{"id":"EV_1","event":"room_started","createdAt":"soon"}""")]
    [InlineData("""[1,2,3]""")]
    [InlineData("""not json""")]
    public void Rejects_unusable_bodies(string body) => Assert.Null(LiveKitWebhookEvent.Parse(Encoding.UTF8.GetBytes(body)));
}
