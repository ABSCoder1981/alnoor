using ALNoor.Api.Shared.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ALNoor.Api.Features.Auth;

/// <summary>Creates access/refresh token pairs and handles the web refresh cookie.</summary>
public sealed class TokenIssuer(AlNoorDbContext db, AccessTokenService accessTokens, IOptions<JwtOptions> jwt, TimeProvider time)
{
    public const string RefreshCookieName = "alnoor_rt";
    private const string RefreshCookiePath = "/api/auth";

    /// <summary>
    /// Adds a new refresh token (not yet saved) and returns the response. Pass familyId to rotate within a family.
    /// persistent: false only for a web sign-in with "Keep me signed in" unticked (browser-session cookie, short lifetime).
    /// </summary>
    public AuthResponse Issue(User user, HttpResponse response, ClientType client, string? deviceInfo, Guid? familyId, bool persistent, out RefreshToken stored)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(response);
        var now = time.GetUtcNow();
        var raw = RefreshTokenValue.NewRaw();
        // Android always keeps its sign-in (encrypted on the device); the choice exists only for the web.
        persistent = persistent || client != ClientType.Web;
        stored = new RefreshToken
        {
            UserId = user.Id,
            TokenHash = RefreshTokenValue.Hash(raw),
            FamilyId = familyId ?? Guid.CreateVersion7(),
            ExpiresAt = persistent ? now.AddDays(jwt.Value.RefreshTokenDays) : now.AddHours(jwt.Value.SessionRefreshTokenHours),
            IsPersistent = persistent,
            DeviceInfo = deviceInfo,
            CreatedAt = now,
        };
        db.RefreshTokens.Add(stored);

        var access = accessTokens.Create(user, stored.FamilyId);
        if (client == ClientType.Web)
        {
            var options = RefreshCookieOptions();
            // No Expires = a browser-session cookie: the browser forgets it when it closes.
            if (persistent) options.Expires = stored.ExpiresAt;
            response.Cookies.Append(RefreshCookieName, raw, options);
        }

        return new AuthResponse(
            access.Token,
            access.ExpiresAt,
            client == ClientType.Web ? null : raw,
            stored.ExpiresAt,
            new AuthUserDto(user.Id, user.FullName, user.Role, user.MustChangePassword));
    }

    public static string? ReadRawToken(HttpRequest request, string? fromBody) =>
        !string.IsNullOrWhiteSpace(fromBody) ? fromBody : request.Cookies[RefreshCookieName];

    public static void ClearCookie(HttpResponse response) => response.Cookies.Delete(RefreshCookieName, RefreshCookieOptions());

    /// <summary>
    /// The web app and the API are on different sites until there is a domain (Cloudflare Pages + the server's IP,
    /// PRD 17.1 change 2026-12-05), so the cookie must be sent cross-site: SameSite=None. Partitioned (CHIPS) keeps it
    /// tied to the web app's site, so it still works where third-party cookies are blocked. CSRF stays closed: every
    /// endpoint that reads it takes a JSON body (a cross-site form cannot send one) and CORS admits only our web origin.
    /// </summary>
    private static CookieOptions RefreshCookieOptions()
    {
        var options = new CookieOptions
        {
            HttpOnly = true,
            Secure = true, // Required with SameSite=None. Browsers accept Secure cookies on http://localhost in development.
            SameSite = SameSiteMode.None,
            Path = RefreshCookiePath,
            IsEssential = true,
        };
        options.Extensions.Add("Partitioned");
        return options;
    }

    /// <summary>Revokes every active refresh token of a user, optionally keeping one (e.g. the caller's own after a password change).</summary>
    public async Task RevokeAllAsync(Guid userId, Guid? exceptTokenId, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        await db.RefreshTokens.IgnoreQueryFilters()
            .Where(t => t.UserId == userId && t.RevokedAt == null && t.Id != exceptTokenId)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);
    }
}
