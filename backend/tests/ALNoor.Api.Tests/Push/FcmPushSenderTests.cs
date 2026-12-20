using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ALNoor.Api.Features.Push;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace ALNoor.Api.Tests.Push;

/// <summary>The requests sent to Google, checked against a fake Google (no network).</summary>
public sealed class FcmPushSenderTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly RSA _rsa = RSA.Create(2048);
    private readonly FakeGoogle _google = new();

    private PushOptions Options() => new()
    {
        ServiceAccountBase64 = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new
        {
            type = "service_account",
            project_id = "alnoor-test",
            client_email = "push@alnoor-test.example",
            private_key = _rsa.ExportPkcs8PrivateKeyPem(),
        })),
    };

    private FcmPushSender Sender(PushOptions options) =>
        new(_google, Microsoft.Extensions.Options.Options.Create(options), TimeProvider.System, NullLogger<FcmPushSender>.Instance);

    [Fact]
    public async Task Sends_a_high_priority_data_message_with_a_signed_assertion_and_reuses_the_access_token()
    {
        using var sender = Sender(Options());
        var call = new ClassCall(Guid.NewGuid(), "Hifz Group");

        Assert.True(sender.IsEnabled);
        Assert.Equal(PushResult.Sent, await sender.SendClassCallAsync("device-1", call, Ct));
        Assert.Equal(PushResult.Sent, await sender.SendClassCallAsync("device-2", call, Ct));

        var assertion = Assert.Single(_google.Assertions);
        var valid = await new JsonWebTokenHandler().ValidateTokenAsync(assertion, new TokenValidationParameters
        {
            ValidIssuer = "push@alnoor-test.example",
            ValidAudience = "https://oauth2.googleapis.com/token",
            IssuerSigningKey = new RsaSecurityKey(_rsa),
        });
        Assert.True(valid.IsValid, valid.Exception?.Message);
        Assert.Equal("https://www.googleapis.com/auth/firebase.messaging", valid.Claims["scope"]);

        Assert.Equal(2, _google.Messages.Count);
        var (uri, authorization, body) = _google.Messages[0];
        Assert.Equal("https://fcm.googleapis.com/v1/projects/alnoor-test/messages:send", uri);
        Assert.Equal("Bearer google-token", authorization);
        var message = body.GetProperty("message");
        Assert.Equal("device-1", message.GetProperty("token").GetString());
        Assert.Equal("HIGH", message.GetProperty("android").GetProperty("priority").GetString());
        Assert.Equal("60s", message.GetProperty("android").GetProperty("ttl").GetString());
        Assert.False(message.TryGetProperty("notification", out _));
        var data = message.GetProperty("data").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString());
        Assert.Equal(new Dictionary<string, string?> { ["type"] = "class_call", ["sessionId"] = call.SessionId.ToString(), ["classTitle"] = "Hifz Group", ["reason"] = "started" }, data);
    }

    [Fact]
    public async Task A_call_to_the_teacher_carries_only_the_class()
    {
        using var sender = Sender(Options());
        var call = new StartClassCall(Guid.NewGuid(), "Hifz Group");
        Assert.Equal(PushResult.Sent, await sender.SendStartClassCallAsync("teacher-phone", call, Ct));
        var message = Assert.Single(_google.Messages).Body.GetProperty("message");
        Assert.Equal("teacher-phone", message.GetProperty("token").GetString());
        Assert.Equal("60s", message.GetProperty("android").GetProperty("ttl").GetString());
        var data = message.GetProperty("data").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString());
        Assert.Equal(new Dictionary<string, string?> { ["type"] = "start_class_call", ["classId"] = call.ClassId.ToString(), ["classTitle"] = "Hifz Group" }, data);
    }

    [Theory]
    [InlineData(404, """{"error":{"status":"NOT_FOUND","details":[{"errorCode":"UNREGISTERED"}]}}""", PushResult.TokenGone)]
    [InlineData(404, """{"error":{"status":"NOT_FOUND"}}""", PushResult.Failed)]
    [InlineData(400, """{"error":{"status":"INVALID_ARGUMENT"}}""", PushResult.Failed)]
    [InlineData(503, "", PushResult.Failed)]
    public async Task Reports_what_firebase_answered(int status, string body, PushResult expected)
    {
        _google.Answer = (status, body);
        using var sender = Sender(Options());
        Assert.Equal(expected, await sender.SendClassCallAsync("device", new ClassCall(Guid.NewGuid(), "A"), Ct));
    }

    [Fact]
    public async Task An_unreachable_google_is_a_failure_not_an_exception()
    {
        _google.Down = true;
        using var sender = Sender(Options());
        Assert.Equal(PushResult.Failed, await sender.SendClassCallAsync("device", new ClassCall(Guid.NewGuid(), "A"), Ct));
    }

    [Fact]
    public void Without_a_key_calls_are_off_and_a_broken_key_is_recognized()
    {
        using var sender = Sender(new PushOptions());
        Assert.False(sender.IsEnabled);
        Assert.Null(new PushOptions { ServiceAccountBase64 = "not base64!" }.ReadServiceAccount());
        Assert.Null(new PushOptions { ServiceAccountBase64 = Convert.ToBase64String("""{"project_id":"p","client_email":"e","private_key":"x"}"""u8) }.ReadServiceAccount());
    }

    public void Dispose()
    {
        _rsa.Dispose();
        _google.Dispose();
    }

    private sealed class FakeGoogle : HttpMessageHandler, IHttpClientFactory
    {
        public List<string> Assertions { get; } = [];
        public List<(string Uri, string Authorization, JsonElement Body)> Messages { get; } = [];
        public (int Status, string Body) Answer { get; set; } = (200, "{}");
        public bool Down { get; set; }

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Down)
            {
                throw new HttpRequestException("fake: no network");
            }

            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            if (request.RequestUri!.Host == "oauth2.googleapis.com")
            {
                var form = body.Split('&').Select(p => p.Split('=')).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
                Assertions.Add(form["assertion"]);
                return Json(200, """{"access_token":"google-token","expires_in":3599}""");
            }

            Messages.Add((request.RequestUri.ToString(), request.Headers.Authorization!.ToString(), JsonDocument.Parse(body).RootElement.Clone()));
            return Json(Answer.Status, Answer.Body);
        }

        private static HttpResponseMessage Json(int status, string body) =>
            new((HttpStatusCode)status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}
