using System.Globalization;
using System.Text.Json;

namespace ALNoor.Api.Features.Webhooks;

/// <summary>
/// The fields we use from a LiveKit webhook body (protobuf JSON, camelCase; int64 values are JSON strings).
/// Example (livekit-server 1.13.11): {"event":"participant_joined","room":{"sid":"RM_…","name":"s_…",…},
/// "participant":{"sid":"PA_…","identity":"&lt;user id&gt;",…},"id":"EV_…","createdAt":"1795926733"}.
/// </summary>
public sealed record LiveKitWebhookEvent(
    string Id,
    string Type,
    DateTimeOffset CreatedAt,
    string? RoomName,
    string? RoomSid,
    string? ParticipantIdentity,
    string? ParticipantSid)
{
    public const string ParticipantJoined = "participant_joined";
    public const string ParticipantLeft = "participant_left";
    public const string ParticipantConnectionAborted = "participant_connection_aborted";

    /// <summary>Null if the body is not a usable event (no id, type or creation time).</summary>
    public static LiveKitWebhookEvent? Parse(byte[] body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var id = Text(root, "id");
            var type = Text(root, "event");
            var created = Seconds(root, "createdAt");
            if (string.IsNullOrEmpty(id) || id.Length > 64 || string.IsNullOrEmpty(type) || type.Length > 40 || created is null)
            {
                return null;
            }

            root.TryGetProperty("room", out var room);
            root.TryGetProperty("participant", out var participant);
            return new LiveKitWebhookEvent(
                id,
                type,
                created.Value,
                Limit(Text(room, "name")),
                Limit(Text(room, "sid")),
                Limit(Text(participant, "identity")),
                Limit(Text(participant, "sid")));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>What is stored in WebhookEvents.Payload: no names and no room secrets (the body has a TURN password).</summary>
    public string ToStoredPayload() => JsonSerializer.Serialize(new
    {
        @event = Type,
        id = Id,
        createdAt = CreatedAt.ToUnixTimeSeconds(),
        room = new { name = RoomName, sid = RoomSid },
        participant = ParticipantSid is null && ParticipantIdentity is null ? null : new { sid = ParticipantSid, identity = ParticipantIdentity },
    });

    private static string? Limit(string? value) => value is { Length: > 0 and <= 64 } ? value : null;

    private static string? Text(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static DateTimeOffset? Seconds(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v))
        {
            return null;
        }

        long seconds = v.ValueKind switch
        {
            JsonValueKind.String when long.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) => s,
            JsonValueKind.Number when v.TryGetInt64(out var n) => n,
            _ => 0,
        };
        return seconds > 0 && seconds < 32503680000 ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;
    }
}
