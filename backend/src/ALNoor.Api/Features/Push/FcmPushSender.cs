using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace ALNoor.Api.Features.Push;

/// <summary>Why a phone rings.</summary>
public enum CallReason
{
    ClassStarted,

    /// <summary>Reminder from the teacher.</summary>
    Teacher,
}

/// <summary>What a phone needs to ring. No names or phone numbers: it passes through Google's servers (PRD 21.2).</summary>
public sealed record ClassCall(Guid SessionId, string ClassTitle, CallReason Reason = CallReason.ClassStarted);

/// <summary>Rings the teacher: a student asks to start this class (PRD FR-NTF-04). No student name, as above.</summary>
public sealed record StartClassCall(Guid ClassId, string ClassTitle);

public enum PushResult
{
    Sent,

    /// <summary>The app was uninstalled or got a new token: forget this one.</summary>
    TokenGone,
    Failed,
}

public interface IPushSender
{
    bool IsEnabled { get; }

    Task<PushResult> SendClassCallAsync(string deviceToken, ClassCall call, CancellationToken ct);

    Task<PushResult> SendStartClassCallAsync(string deviceToken, StartClassCall call, CancellationToken ct);
}

/// <summary>Firebase Cloud Messaging HTTP v1, authorized with a short-lived OAuth token from the service account.</summary>
public sealed partial class FcmPushSender(
    IHttpClientFactory http, IOptions<PushOptions> options, TimeProvider time, ILogger<FcmPushSender> log) : IPushSender, IDisposable
{
    public const string HttpClientName = "fcm";
    private static readonly Uri TokenEndpoint = new("https://oauth2.googleapis.com/token");

    private readonly FirebaseServiceAccount? _account = options.Value.ReadServiceAccount();
    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private string? _accessToken;
    private DateTimeOffset _accessTokenExpiresAt;

    public bool IsEnabled => _account is not null;

    public Task<PushResult> SendClassCallAsync(string deviceToken, ClassCall call, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(call);
        return SendAsync(deviceToken, call.SessionId, new()
        {
            ["type"] = "class_call",
            ["sessionId"] = call.SessionId.ToString(),
            ["classTitle"] = call.ClassTitle,
            ["reason"] = call.Reason == CallReason.Teacher ? "teacher" : "started",
        }, ct);
    }

    public Task<PushResult> SendStartClassCallAsync(string deviceToken, StartClassCall call, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(call);
        return SendAsync(deviceToken, call.ClassId, new()
        {
            ["type"] = "start_class_call",
            ["classId"] = call.ClassId.ToString(),
            ["classTitle"] = call.ClassTitle,
        }, ct);
    }

    private async Task<PushResult> SendAsync(string deviceToken, Guid id, Dictionary<string, string> data, CancellationToken ct)
    {
        if (_account is null)
        {
            return PushResult.Failed;
        }

        try
        {
            using var client = http.CreateClient(HttpClientName);
            using var request = new HttpRequestMessage(HttpMethod.Post, $"https://fcm.googleapis.com/v1/projects/{Uri.EscapeDataString(_account.ProjectId)}/messages:send");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await AccessTokenAsync(client, ct));
            request.Content = JsonContent.Create(new
            {
                message = new
                {
                    token = deviceToken,
                    // Data only, so the app itself shows the call. High priority wakes a sleeping phone; a phone that
                    // was offline for longer than the ttl must not ring late.
                    data,
                    android = new { priority = "HIGH", ttl = "60s" },
                },
            });
            using var response = await client.SendAsync(request, ct);
            if (response.IsSuccessStatusCode)
            {
                return PushResult.Sent;
            }

            var body = await response.Content.ReadAsStringAsync(ct);
            if (response.StatusCode == HttpStatusCode.NotFound && body.Contains("UNREGISTERED", StringComparison.Ordinal))
            {
                return PushResult.TokenGone;
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                _accessToken = null;
            }

            SendRejected(log, (int)response.StatusCode, id);
            return PushResult.Failed;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            SendFailed(log, ex, id);
            return PushResult.Failed;
        }
    }

    private async Task<string> AccessTokenAsync(HttpClient client, CancellationToken ct)
    {
        await _tokenLock.WaitAsync(ct);
        try
        {
            var now = time.GetUtcNow();
            if (_accessToken is not null && now < _accessTokenExpiresAt)
            {
                return _accessToken;
            }

            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
                ["assertion"] = CreateAssertion(_account!, now),
            });
            using var response = await client.PostAsync(TokenEndpoint, content, ct);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            if (!json.TryGetProperty("access_token", out var token) || !json.TryGetProperty("expires_in", out var seconds))
            {
                throw new JsonException("The token response has no access_token.");
            }

            _accessTokenExpiresAt = now.AddSeconds(seconds.GetInt32()).AddMinutes(-5);
            return _accessToken = token.GetString()!;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    private static string CreateAssertion(FirebaseServiceAccount account, DateTimeOffset now)
    {
        using var rsa = RSA.Create();
        rsa.ImportFromPem(account.PrivateKey);
        // No signature provider caching: the key object is disposed right after use.
        var key = new RsaSecurityKey(rsa) { CryptoProviderFactory = new CryptoProviderFactory { CacheSignatureProviders = false } };
        return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = account.ClientEmail,
            Audience = TokenEndpoint.ToString(),
            IssuedAt = now.UtcDateTime,
            Expires = now.AddMinutes(30).UtcDateTime,
            Claims = new Dictionary<string, object> { ["scope"] = "https://www.googleapis.com/auth/firebase.messaging" },
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.RsaSha256),
        });
    }

    public void Dispose() => _tokenLock.Dispose();

    // Never the device token or the response body.
    [LoggerMessage(EventId = 7001, Level = LogLevel.Warning, Message = "Firebase answered {Status} to a call for session or class {Id}")]
    private static partial void SendRejected(ILogger logger, int status, Guid id);

    [LoggerMessage(EventId = 7002, Level = LogLevel.Warning, Message = "Firebase could not be reached for a call for session or class {Id}")]
    private static partial void SendFailed(ILogger logger, Exception exception, Guid id);
}
