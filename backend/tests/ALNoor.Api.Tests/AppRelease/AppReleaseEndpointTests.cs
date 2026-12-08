using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ALNoor.Api.Tests.Infrastructure;

namespace ALNoor.Api.Tests.AppRelease;

/// <summary>PRD FR-APP-01: the app asks the server whether a newer version exists and downloads it. No database needed.</summary>
public sealed class AppReleaseEndpointTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "alnoor-release-test-" + Guid.NewGuid().ToString("N"));
    private readonly byte[] _apk = RandomNumberGenerator.GetBytes(300_000);

    public AppReleaseEndpointTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private ApiFactory Api() => new(ApiFactory.UnreachableDatabase, overrides: new Dictionary<string, string?> { ["AppRelease:Directory"] = _folder });

    private static string Sha(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    private void Publish(string? file = "alnoor-26120900.apk", string? manifest = null, bool bom = false)
    {
        if (file is not null && !file.Contains('/') && !file.Contains('\\'))
        {
            File.WriteAllBytes(Path.Combine(_folder, file), _apk);
        }

        manifest ??= JsonSerializer.Serialize(new { versionCode = 26120900, versionName = "1.0.3", minVersionCode = 26120700, file, sha256 = Sha(_apk), releaseNotes = "Front and back camera." });
        File.WriteAllText(Path.Combine(_folder, "latest.json"), manifest, new UTF8Encoding(encoderShouldEmitUTF8Identifier: bom));
    }

    [Fact]
    public async Task Without_a_published_release_both_endpoints_say_so()
    {
        await using var factory = Api();
        using var client = factory.CreateClient();

        foreach (var path in new[] { "/api/app/latest", "/api/app/download" })
        {
            using var response = await client.GetAsync(path, Ct);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("NO_RELEASE", (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task Latest_describes_the_release_without_signing_in()
    {
        Publish();
        await using var factory = Api();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/app/latest", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(26120900, body.GetProperty("versionCode").GetInt32());
        Assert.Equal("1.0.3", body.GetProperty("versionName").GetString());
        Assert.Equal(26120700, body.GetProperty("minVersionCode").GetInt32());
        Assert.Equal(_apk.Length, body.GetProperty("sizeBytes").GetInt64());
        Assert.Equal(Sha(_apk), body.GetProperty("sha256").GetString());
        Assert.Equal("Front and back camera.", body.GetProperty("releaseNotes").GetString());
        Assert.False(body.TryGetProperty("file", out _), "the server's file name is not part of the answer");
    }

    [Fact]
    public async Task Download_returns_exactly_the_published_file_as_an_apk()
    {
        Publish();
        await using var factory = Api();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/app/download", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/vnd.android.package-archive", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("ALNoor-1.0.3.apk", response.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        Assert.Equal(_apk, await response.Content.ReadAsByteArrayAsync(Ct));
    }

    [Fact]
    public async Task Download_can_be_resumed_with_a_range_request()
    {
        Publish();
        await using var factory = Api();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/app/download") { Headers = { Range = new RangeHeaderValue(1000, 1999) } };

        using var response = await client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.PartialContent, response.StatusCode);
        Assert.Equal(_apk[1000..2000], await response.Content.ReadAsByteArrayAsync(Ct));
    }

    [Fact]
    public async Task A_manifest_with_a_byte_order_mark_still_works()
    {
        Publish(bom: true);
        await using var factory = Api();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/app/latest", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("../outside.apk")]
    [InlineData("..\\outside.apk")]
    [InlineData("sub/inside.apk")]
    [InlineData("/etc/passwd")]
    [InlineData("C:\\Windows\\win.ini")]
    [InlineData("notes.txt")]
    [InlineData("release.apk.exe")]
    [InlineData("")]
    public async Task A_manifest_cannot_point_at_other_files(string file)
    {
        File.WriteAllBytes(Path.Combine(Path.GetTempPath(), "outside.apk"), _apk);
        File.WriteAllText(Path.Combine(_folder, "notes.txt"), "not an apk");
        Publish(file: null, manifest: JsonSerializer.Serialize(new { versionCode = 5, versionName = "1.0.3", minVersionCode = 0, file, sha256 = Sha(_apk) }));
        await using var factory = Api();
        using var client = factory.CreateClient();

        using var latest = await client.GetAsync("/api/app/latest", Ct);
        using var download = await client.GetAsync("/api/app/download", Ct);

        Assert.Equal(HttpStatusCode.NotFound, latest.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, download.StatusCode);
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("{}")]
    [InlineData("""{"versionCode":0,"versionName":"1.0.3","minVersionCode":0,"file":"alnoor-26120900.apk","sha256":"SHA"}""")]
    [InlineData("""{"versionCode":10,"versionName":"1.0.3","minVersionCode":11,"file":"alnoor-26120900.apk","sha256":"SHA"}""")]
    [InlineData("""{"versionCode":10,"versionName":"../x","minVersionCode":0,"file":"alnoor-26120900.apk","sha256":"SHA"}""")]
    [InlineData("""{"versionCode":10,"versionName":"1.0.3","minVersionCode":0,"file":"alnoor-26120900.apk","sha256":"not-a-hash"}""")]
    [InlineData("""{"versionCode":10,"versionName":"1.0.3","minVersionCode":0,"file":"missing.apk","sha256":"SHA"}""")]
    public async Task A_damaged_manifest_means_no_release_not_an_error(string manifest)
    {
        Publish(manifest: manifest.Replace("SHA", Sha(_apk), StringComparison.Ordinal));
        await using var factory = Api();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/app/latest", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Long_release_notes_are_cut_to_500_characters()
    {
        Publish(manifest: JsonSerializer.Serialize(new { versionCode = 9, versionName = "1.0.3", minVersionCode = 0, file = "alnoor-26120900.apk", sha256 = Sha(_apk), releaseNotes = new string('x', 2000) }));
        await using var factory = Api();
        using var client = factory.CreateClient();

        var body = await client.GetFromJsonAsync<JsonElement>("/api/app/latest", Ct);

        Assert.Equal(500, body.GetProperty("releaseNotes").GetString()!.Length);
    }

    [Fact]
    public async Task The_update_check_is_rate_limited_per_client()
    {
        Publish();
        await using var factory = Api();
        using var client = factory.CreateClient();

        for (var i = 0; i < 60; i++)
        {
            using var ok = await client.GetAsync("/api/app/latest", Ct);
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }

        using var tooMany = await client.GetAsync("/api/app/latest", Ct);
        Assert.Equal(HttpStatusCode.TooManyRequests, tooMany.StatusCode);
    }
}
