using ALNoor.Api.Shared.Web;

namespace ALNoor.Api.Features.AppRelease;

/// <summary>
/// "Please update" for the Android app (PRD FR-APP-01). Anonymous on purpose: the app checks before anyone is signed in,
/// and the APK is the same file anyone could be given. Android installs it only if it is signed with the same key as
/// the installed app, so a download is never a way to replace the app with someone else's build.
/// </summary>
internal static class AppReleaseEndpoints
{
    public const string LatestRateLimitPolicy = "app-latest";
    public const string DownloadRateLimitPolicy = "app-download";
    public const string ApkContentType = "application/vnd.android.package-archive";

    public static IEndpointRouteBuilder MapAppReleaseEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/app").WithTags("App").AllowAnonymous();

        group.MapGet("/latest", (AppReleaseStore store, HttpContext http) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var release = store.Current();
            return release is null
                ? Problems.Create(StatusCodes.Status404NotFound, "NO_RELEASE", "No app release has been published.") as IResult
                : TypedResults.Ok(release.Info);
        }).RequireRateLimiting(LatestRateLimitPolicy);

        group.MapGet("/download", (AppReleaseStore store, HttpContext http) =>
        {
            var release = store.Current();
            if (release is null)
            {
                return Problems.Create(StatusCodes.Status404NotFound, "NO_RELEASE", "No app release has been published.") as IResult;
            }

            http.Response.Headers.CacheControl = "no-store";
            // Range support lets a phone resume or a browser retry a large download.
            return TypedResults.PhysicalFile(release.ApkPath, ApkContentType, $"ALNoor-{release.Info.VersionName}.apk", enableRangeProcessing: true);
        }).RequireRateLimiting(DownloadRateLimitPolicy);

        return app;
    }
}
