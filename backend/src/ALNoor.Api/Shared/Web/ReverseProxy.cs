using IPNetwork = System.Net.IPNetwork;
using Microsoft.AspNetCore.HttpOverrides;

namespace ALNoor.Api.Shared.Web;

/// <summary>
/// Production runs behind Caddy (PRD section 22.2). Caddy sends the real client address in X-Forwarded-For; it is
/// trusted only when the request comes from a network listed in <c>ReverseProxy:KnownNetworks</c> (the Docker network
/// Caddy runs on). Anyone else sending that header is ignored, so it cannot be used to dodge rate limits or fake
/// audit-log addresses. With no networks configured, only loopback is trusted (the ASP.NET Core default).
/// </summary>
internal static class ReverseProxy
{
    public const string KnownNetworksKey = "ReverseProxy:KnownNetworks";

    public static IServiceCollection AddReverseProxySupport(this IServiceCollection services)
    {
        // Read when the options are first used (building the middleware pipeline at start-up), so every configuration
        // source applies and a typo stops the app at start-up instead of silently trusting nobody.
        services.AddOptions<ForwardedHeadersOptions>().Configure<IConfiguration>((options, configuration) =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = 1; // Only the address Caddy saw; earlier entries are client-supplied.
            foreach (var network in ParseNetworks(configuration.GetSection(KnownNetworksKey).Get<string[]>() ?? []))
            {
                options.KnownIPNetworks.Add(network);
            }
        });
        return services;
    }

    public static IReadOnlyList<IPNetwork> ParseNetworks(IEnumerable<string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var result = new List<IPNetwork>();
        foreach (var value in values.Where(v => !string.IsNullOrWhiteSpace(v)))
        {
            if (!IPNetwork.TryParse(value.Trim(), out var network))
            {
                throw new InvalidOperationException($"{KnownNetworksKey} contains '{value}', which is not a network such as 172.30.0.0/24.");
            }

            if (network.PrefixLength == 0)
            {
                throw new InvalidOperationException($"{KnownNetworksKey} must not trust every address ('{value}').");
            }

            result.Add(network);
        }

        return result;
    }
}
