using System.Security.Cryptography;
using System.Text;
using ALNoor.Api.Features.LiveKit;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace ALNoor.Api.Features.Webhooks;

/// <summary>
/// Verifies a LiveKit webhook (PRD 14.6). Format checked against livekit-server 1.13.11 on 2026-11-29: the
/// Authorization header holds a bare HS256 JWT (no "Bearer"), signed with our API secret, iss = our API key,
/// valid 5 minutes, and a "sha256" claim with the base64 SHA-256 of the exact request body.
/// </summary>
public sealed class LiveKitWebhookVerifier(IOptions<LiveKitOptions> options, TimeProvider time)
{
    private static readonly TimeSpan ClockSkew = TimeSpan.FromSeconds(60);
    private readonly JsonWebTokenHandler _handler = new();

    public async Task<bool> IsValidAsync(string? authorization, byte[] body)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (string.IsNullOrWhiteSpace(authorization))
        {
            return false;
        }

        var token = authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? authorization[7..].Trim() : authorization.Trim();
        var settings = options.Value;
        var result = await _handler.ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = settings.ApiKey,
            ValidateAudience = false,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(settings.ApiSecret)),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            RequireExpirationTime = true,
            // Our TimeProvider (not the system clock) so tests can replay a recorded webhook.
            LifetimeValidator = (notBefore, expires, _, _) =>
            {
                var now = time.GetUtcNow().UtcDateTime;
                return expires is not null && now <= expires.Value + ClockSkew && (notBefore is null || now >= notBefore.Value - ClockSkew);
            },
        });
        if (!result.IsValid || !result.Claims.TryGetValue("sha256", out var claim) || claim is not string sha256)
        {
            return false;
        }

        var expected = Encoding.ASCII.GetBytes(Convert.ToBase64String(SHA256.HashData(body)));
        var actual = Encoding.ASCII.GetBytes(sha256);
        return CryptographicOperations.FixedTimeEquals(expected, actual);
    }
}
