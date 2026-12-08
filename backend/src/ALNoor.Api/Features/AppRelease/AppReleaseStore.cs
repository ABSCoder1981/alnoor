using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace ALNoor.Api.Features.AppRelease;

/// <summary>Where the published Android app lives on the server (a folder mounted read-only into the API container).</summary>
public sealed class AppReleaseOptions
{
    public const string SectionName = "AppRelease";

    /// <summary>Holds latest.json and the APK it names. Written by scripts/publish-apk.ps1, never by the API.</summary>
    public string Directory { get; set; } = "/app-release";
}

/// <summary>What the app is told about the newest release (PRD FR-APP-01).</summary>
public sealed record AppReleaseDto(int VersionCode, string VersionName, int MinVersionCode, long SizeBytes, string Sha256, string? ReleaseNotes);

/// <summary>The newest release, with the APK file the download endpoint serves.</summary>
internal sealed record PublishedRelease(AppReleaseDto Info, string ApkPath);

/// <summary>
/// Reads the release published by scripts/publish-apk.ps1: latest.json plus the APK it names. Everything in the
/// file is treated as untrusted input: a damaged or hand-edited manifest means "no release", never an error and
/// never a file outside the release folder.
/// </summary>
internal sealed partial class AppReleaseStore(IOptions<AppReleaseOptions> options)
{
    public const string ManifestFileName = "latest.json";
    private const int MaxManifestBytes = 16 * 1024;
    private const int MaxNotesLength = 500;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // Plain file name only (no folders), ending in .apk.
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,80}\.apk$")]
    private static partial Regex ApkNamePattern();

    [GeneratedRegex(@"^[0-9A-Za-z][0-9A-Za-z._+-]{0,29}$")]
    private static partial Regex VersionNamePattern();

    [GeneratedRegex(@"^[0-9a-f]{64}$")]
    private static partial Regex Sha256Pattern();

    private sealed record Manifest(int VersionCode, string? VersionName, int MinVersionCode, string? File, string? Sha256, string? ReleaseNotes);

    public PublishedRelease? Current()
    {
        try
        {
            var directory = Path.GetFullPath(options.Value.Directory);
            var manifestPath = Path.Combine(directory, ManifestFileName);
            var manifestFile = new FileInfo(manifestPath);
            if (!manifestFile.Exists || manifestFile.Length is 0 or > MaxManifestBytes)
            {
                return null;
            }

            // A UTF-8 byte-order mark (some Windows tools add one) is not part of the JSON.
            var text = File.ReadAllText(manifestPath).TrimStart('﻿');
            var manifest = JsonSerializer.Deserialize<Manifest>(text, Json);
            if (manifest is null
                || manifest.VersionCode <= 0
                || manifest.MinVersionCode < 0
                || manifest.MinVersionCode > manifest.VersionCode
                || manifest.VersionName is null || !VersionNamePattern().IsMatch(manifest.VersionName)
                || manifest.File is null || !ApkNamePattern().IsMatch(manifest.File)
                || manifest.Sha256 is null || !Sha256Pattern().IsMatch(manifest.Sha256))
            {
                return null;
            }

            var apkPath = Path.GetFullPath(Path.Combine(directory, manifest.File));
            if (!string.Equals(Path.GetDirectoryName(apkPath), directory.TrimEnd(Path.DirectorySeparatorChar), StringComparison.Ordinal))
            {
                return null;
            }

            var apk = new FileInfo(apkPath);
            if (!apk.Exists || apk.Length == 0)
            {
                return null;
            }

            var notes = manifest.ReleaseNotes?.Trim();
            if (notes is { Length: > MaxNotesLength })
            {
                notes = notes[..MaxNotesLength];
            }

            return new PublishedRelease(
                new AppReleaseDto(manifest.VersionCode, manifest.VersionName, manifest.MinVersionCode, apk.Length, manifest.Sha256, string.IsNullOrEmpty(notes) ? null : notes),
                apkPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
        {
            return null; // Half-written or unreadable: treat as "no release" until the next good publish.
        }
    }
}
