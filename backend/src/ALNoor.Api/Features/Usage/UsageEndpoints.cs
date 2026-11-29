using ALNoor.Api.Shared.Data;
using ALNoor.Api.Shared.Security;

namespace ALNoor.Api.Features.Usage;

/// <summary>PRD 14.8 step 2: "LiveKit usage this month" for the teacher's dashboard.</summary>
internal static class UsageEndpoints
{
    public static IEndpointRouteBuilder MapUsageEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/usage/current", (UsageService usage, CancellationToken ct) => usage.CurrentAsync(ct))
            .RequireAppUser(UserRole.Teacher)
            .WithTags("Usage");
        return app;
    }
}
