using ALNoor.Api.Features.Attendance;
using ALNoor.Api.Shared.Data;
using ALNoor.Api.Shared.Tenancy;
using ALNoor.Api.Shared.Web;
using Microsoft.EntityFrameworkCore;

namespace ALNoor.Api.Features.Webhooks;

/// <summary>PRD 16.7: <c>POST /api/webhooks/livekit</c>. Public, but only accepted with a valid LiveKit signature.</summary>
internal static class WebhookEndpoints
{
    public const string RateLimitPolicy = "webhooks";

    /// <summary>Real events are about 1–3 KB.</summary>
    public const int MaxBodyBytes = 64 * 1024;

    public static IEndpointRouteBuilder MapWebhookEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/webhooks/livekit", ReceiveAsync)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicy)
            .WithTags("Webhooks");
        return app;
    }

    private static async Task<IResult> ReceiveAsync(HttpRequest request, LiveKitWebhookVerifier verifier, WebhookProcessor processor, CancellationToken ct)
    {
        var body = await ReadBodyAsync(request, ct);
        if (body is null)
        {
            return Problems.Create(StatusCodes.Status400BadRequest, "INVALID_WEBHOOK", "The request body could not be read.");
        }

        // Signature first: nothing from an unverified body is parsed further or stored.
        if (!await verifier.IsValidAsync(request.Headers.Authorization, body))
        {
            return Problems.Create(StatusCodes.Status401Unauthorized, "INVALID_SIGNATURE", "The webhook signature is not valid.");
        }

        var evt = LiveKitWebhookEvent.Parse(body);
        if (evt is null)
        {
            return Problems.Create(StatusCodes.Status400BadRequest, "INVALID_WEBHOOK", "The request body could not be read.");
        }

        await processor.ProcessAsync(evt, ct); // A duplicate is fine: 200 and nothing changes.
        return TypedResults.Ok();
    }

    private static async Task<byte[]?> ReadBodyAsync(HttpRequest request, CancellationToken ct)
    {
        if (request.ContentLength is > MaxBodyBytes)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > MaxBodyBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.Length == 0 ? null : buffer.ToArray();
    }
}

/// <summary>
/// Stores each event once (unique EventId, PRD 14.6) and updates attendance for participant events. Runs in one
/// transaction: if processing fails nothing is stored, the API answers 500 and LiveKit can deliver the event again.
/// Event times come from LiveKit (createdAt), not arrival time, so late or reordered events are handled.
/// </summary>
public sealed class WebhookProcessor(AlNoorDbContext db, AttendanceRecorder attendance, TenantContext tenant, TimeProvider time)
{
    /// <returns>False if this event was already processed.</returns>
    public async Task<bool> ProcessAsync(LiveKitWebhookEvent e, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(e);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var payload = e.ToStoredPayload();
        var inserted = await db.Database.ExecuteSqlAsync(
            $"INSERT INTO \"WebhookEvents\" (\"Id\", \"EventId\", \"EventType\", \"RoomName\", \"ParticipantIdentity\", \"EventCreatedAt\", \"ReceivedAt\", \"Payload\") VALUES ({Guid.CreateVersion7()}, {e.Id}, {e.Type}, {e.RoomName}, {e.ParticipantIdentity}, {e.CreatedAt}, {time.GetUtcNow()}, {payload}::jsonb) ON CONFLICT (\"EventId\") DO NOTHING",
            ct);
        if (inserted == 0)
        {
            await transaction.CommitAsync(ct);
            return false;
        }

        var isJoin = e.Type == LiveKitWebhookEvent.ParticipantJoined;
        var isLeave = e.Type is LiveKitWebhookEvent.ParticipantLeft or LiveKitWebhookEvent.ParticipantConnectionAborted;
        if ((isJoin || isLeave) && e.RoomName is not null && e.ParticipantIdentity is not null && e.ParticipantSid is not null)
        {
            var row = await db.ClassSessions.IgnoreQueryFilters()
                .Where(s => s.RoomName == e.RoomName)
                .Select(s => new { Session = s, s.Class!.TeacherId, s.Class.TenantId })
                .SingleOrDefaultAsync(ct);
            if (row is not null) // Rooms we did not create (e.g. the dev test room) are ignored.
            {
                tenant.Set(row.TenantId);
                if (isJoin)
                {
                    await attendance.RecordJoinAsync(row.Session, row.TeacherId, e.ParticipantIdentity, e.ParticipantSid, e.CreatedAt, ct);
                }
                else
                {
                    var reason = e.Type == LiveKitWebhookEvent.ParticipantLeft ? AttendanceRecorder.ReasonLeft : AttendanceRecorder.ReasonAborted;
                    await attendance.RecordLeaveAsync(row.Session, row.TeacherId, e.ParticipantIdentity, e.ParticipantSid, e.CreatedAt, reason, ct);
                }
            }
        }

        await db.Database.ExecuteSqlAsync($"UPDATE \"WebhookEvents\" SET \"ProcessedAt\" = {time.GetUtcNow()} WHERE \"EventId\" = {e.Id}", ct);
        await transaction.CommitAsync(ct);
        return true;
    }
}
