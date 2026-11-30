using System.Net;
using System.Net.Http.Json;
using ALNoor.Api.Shared.Web;
using ALNoor.Api.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ALNoor.Api.Tests.Security;

/// <summary>Behind Caddy, X-Forwarded-For is trusted only from the configured proxy network (PRD 22.2, 21.1).</summary>
public sealed class ReverseProxyTests
{
    private const string ProxyAddress = "172.30.0.10"; // Where Caddy runs (the Docker network).

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ApiFactory Factory(string? knownNetwork) => new(ApiFactory.UnreachableDatabase, overrides: new Dictionary<string, string?>
    {
        ["Auth:LoginPolicy:LoginRequestsPerMinutePerIp"] = "1",
        [$"{ReverseProxy.KnownNetworksKey}:0"] = knownNetwork,
    });

    /// <summary>Every request reaches the API from <see cref="ProxyAddress"/>, like requests passing through Caddy.</summary>
    private static HttpClient ClientViaProxy(ApiFactory factory) => factory
        .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<IStartupFilter>(new RemoteAddressFilter(IPAddress.Parse(ProxyAddress)))))
        .CreateClient();

    private static async Task<HttpStatusCode> LoginFromAsync(HttpClient client, string clientAddress, string phone)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { phoneNumber = phone, password = "x" }),
        };
        request.Headers.Add("X-Forwarded-For", clientAddress);
        using var response = await client.SendAsync(request, Ct);
        return response.StatusCode;
    }

    [Fact]
    public async Task Clients_behind_the_trusted_proxy_get_their_own_rate_limit()
    {
        await using var factory = Factory("172.30.0.0/24");
        using var client = ClientViaProxy(factory);

        Assert.NotEqual(HttpStatusCode.TooManyRequests, await LoginFromAsync(client, "203.0.113.1", "bad-1"));
        // A different student's phone, same proxy: not throttled by the first one's attempt.
        Assert.NotEqual(HttpStatusCode.TooManyRequests, await LoginFromAsync(client, "203.0.113.2", "bad-2"));
        // The same client again: throttled.
        Assert.Equal(HttpStatusCode.TooManyRequests, await LoginFromAsync(client, "203.0.113.1", "bad-3"));
    }

    [Fact]
    public async Task Forwarded_header_from_an_untrusted_address_is_ignored()
    {
        // The proxy network is not configured, so a client cannot pick a fresh address per request to dodge limits.
        await using var factory = Factory(null);
        using var client = ClientViaProxy(factory);

        Assert.NotEqual(HttpStatusCode.TooManyRequests, await LoginFromAsync(client, "203.0.113.1", "bad-1"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await LoginFromAsync(client, "203.0.113.2", "bad-2"));
    }

    [Theory]
    [InlineData("not-a-network")]
    [InlineData("0.0.0.0/0")]
    [InlineData("::/0")]
    public void Invalid_or_trust_everyone_networks_are_rejected(string value)
    {
        Assert.Throws<InvalidOperationException>(() => ReverseProxy.ParseNetworks([value]));
    }

    [Fact]
    public async Task A_mistyped_network_stops_the_api_at_start_up()
    {
        await using var factory = Factory("172.30.0.0/99");

        Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
    }

    [Fact]
    public void Valid_networks_are_parsed()
    {
        var networks = ReverseProxy.ParseNetworks(["172.30.0.0/24", " fd00::/64 ", ""]);

        Assert.Equal(["172.30.0.0/24", "fd00::/64"], networks.Select(n => n.ToString()));
    }

    private sealed class RemoteAddressFilter(IPAddress address) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.Connection.RemoteIpAddress = address;
                return nextMiddleware(context);
            });
            next(app);
        };
    }
}
