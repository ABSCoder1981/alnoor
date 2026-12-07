using System.ComponentModel.DataAnnotations;

namespace ALNoor.Api.Features.Auth;

/// <summary>Access-token signing settings (PRD 17.1). Jwt__SigningKey comes from user-secrets / environment only.</summary>
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    /// <summary>Base64 of at least 32 random bytes (HS256 needs a 256-bit key).</summary>
    [Required]
    public string SigningKey { get; set; } = string.Empty;

    [Required]
    public string Issuer { get; set; } = "alnoor-api";

    [Required]
    public string Audience { get; set; } = "alnoor-clients";

    [Range(1, 60)]
    public int AccessTokenMinutes { get; set; } = 15;

    [Range(1, 90)]
    public int RefreshTokenDays { get; set; } = 30;

    /// <summary>
    /// Web sign-in with "Keep me signed in" unticked: the cookie ends with the browser, and the server ends the
    /// session after this many hours without use (each refresh extends it).
    /// </summary>
    [Range(1, 24)]
    public int SessionRefreshTokenHours { get; set; } = 12;

    public byte[] SigningKeyBytes()
    {
        try
        {
            return Convert.FromBase64String(SigningKey);
        }
        catch (FormatException)
        {
            return [];
        }
    }
}

/// <summary>
/// Password and wrong-password policy (PRD 17.3, changed 2026-12-08): an account is never locked. After
/// MaxFailedAttempts wrong passwords in a row, each further try must wait SlowDownSeconds (a real person barely
/// notices; password guessing slows to about one try a minute). A correct password resets the count.
/// Rate limits are configurable so tests can raise them.
/// </summary>
public sealed class LoginPolicyOptions
{
    public const string SectionName = "Auth:LoginPolicy";

    [Range(1, 100)]
    public int MaxFailedAttempts { get; set; } = 5;

    [Range(1, 3600)]
    public int SlowDownSeconds { get; set; } = 60;

    [Range(1, 10_000)]
    public int LoginRequestsPerMinutePerIp { get; set; } = 10;

    [Range(1, 10_000)]
    public int LoginRequestsPerMinutePerPhone { get; set; } = 5;
}
