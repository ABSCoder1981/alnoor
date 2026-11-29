using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ALNoor.Api.Tests.Infrastructure;

/// <summary>
/// Builds and signs webhooks exactly as livekit-server 1.13.11 does (checked 2026-11-29): protobuf-JSON body with
/// camelCase names and int64 as strings; "Authorization: &lt;JWT&gt;" without "Bearer", HS256 with the API secret,
/// claims iss/exp(+5 min)/nbf/iat and sha256 = base64(SHA-256(body)).
/// </summary>
internal static class LiveKitWebhooks
{
    public static string Body(string type, string room, string? identity = null, string? sid = null, DateTimeOffset? at = null, string? id = null)
    {
        var created = (at ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var body = new Dictionary<string, object?>
        {
            ["event"] = type,
            // Real room objects carry a TURN password; it must never be stored.
            ["room"] = new { sid = "RM_test", name = room, emptyTimeout = 600, turnPassword = "turn-secret-not-stored" },
            ["id"] = id ?? $"EV_{Guid.NewGuid():N}"[..15],
            ["createdAt"] = created,
        };
        if (identity is not null)
        {
            body["participant"] = new { sid, identity, name = "Someone", state = "ACTIVE", joinedAt = created };
        }

        return JsonSerializer.Serialize(body);
    }

    public static string Sign(string body, DateTimeOffset? now = null, string key = ApiFactory.LiveKitApiKey, string secret = ApiFactory.LiveKitApiSecret)
    {
        var t = (now ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
        static string B64(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var header = B64(Encoding.UTF8.GetBytes("""{"alg":"HS256","typ":"JWT"}"""));
        var claims = B64(JsonSerializer.SerializeToUtf8Bytes(new
        {
            iss = key,
            exp = t + 300,
            nbf = t,
            iat = t,
            sha256 = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(body))),
        }));
        var signature = B64(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{header}.{claims}")));
        return $"{header}.{claims}.{signature}";
    }

    public static async Task<HttpResponseMessage> PostAsync(HttpClient client, string body, string? authorization = "sign")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/webhooks/livekit")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/webhook+json"),
        };
        if (authorization is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", authorization == "sign" ? Sign(body) : authorization);
        }

        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }
}
