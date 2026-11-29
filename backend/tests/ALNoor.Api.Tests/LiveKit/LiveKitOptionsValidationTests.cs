using ALNoor.Api.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace ALNoor.Api.Tests.LiveKit;

public sealed class LiveKitOptionsValidationTests
{
    private static void AssertStartupFails(string key, string? value)
    {
        // WebApplicationFactory's DeferredHost sometimes reads from the already disposed service provider after the
        // app's own start failed, and reports ObjectDisposedException instead of the real error (a race in the test
        // host, seen about 1 run in 5 when tests run in parallel). Retry then; the real error must still appear, and an
        // app that wrongly starts throws nothing, so the test still fails.
        for (var attempt = 1; ; attempt++)
        {
            using var factory = new ApiFactory(ApiFactory.UnreachableDatabase).WithWebHostBuilder(builder =>
                builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?> { [key] = value })));
            try
            {
                factory.CreateClient().Dispose();
            }
            catch (ObjectDisposedException) when (attempt < 5)
            {
                continue;
            }
            catch (OptionsValidationException)
            {
                return;
            }

            Assert.Fail($"The API started although {key} was invalid.");
        }
    }

    [Fact]
    public void Short_api_secret_prevents_startup() => AssertStartupFails("LiveKit:ApiSecret", "too-short");

    [Fact]
    public void Missing_api_key_prevents_startup() => AssertStartupFails("LiveKit:ApiKey", "");

    [Fact]
    public void Http_url_prevents_startup() => AssertStartupFails("LiveKit:Url", "http://localhost:7880");

    [Fact]
    public void Missing_connection_string_prevents_startup() => AssertStartupFails("ConnectionStrings:Default", "");
}
