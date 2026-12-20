using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ALNoor.Api.Features.Auth;
using ALNoor.Api.Shared.Data;
using ALNoor.Api.Shared.Security;
using ALNoor.Api.Shared.Web;
using Microsoft.EntityFrameworkCore;

namespace ALNoor.Api.Features.Push;

public sealed record RegisterPushDeviceRequest([property: Required, StringLength(PushDevice.MaxTokenLength, MinimumLength = 20)] string Token);

/// <summary>A phone tells where it can be called: a student's when a class starts (PRD FR-NTF-02), the teacher's when a student asks to start (FR-NTF-04).</summary>
internal static class PushEndpoints
{
    public static IServiceCollection AddPush(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<PushOptions>()
            .Bind(configuration.GetSection(PushOptions.SectionName))
            .Validate(o => !o.IsConfigured || o.ReadServiceAccount() is not null,
                "Push:ServiceAccountBase64 must be the base64 of a Firebase service account key file (or empty to turn calls off).")
            .ValidateOnStart();
        services.AddHttpClient(FcmPushSender.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(10));
        services.AddSingleton<IPushSender, FcmPushSender>();
        services.AddSingleton<ClassCallService>();
        services.AddHostedService(provider => provider.GetRequiredService<ClassCallService>());
        return services;
    }

    public static IEndpointRouteBuilder MapPushEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPut("/api/push/device", RegisterAsync).RequireAppUser(UserRole.Teacher, UserRole.Student).WithTags("Push");
        return app;
    }

    private static async Task<IResult> RegisterAsync(
        RegisterPushDeviceRequest request, HttpContext http, AlNoorDbContext db, CurrentUser current, TimeProvider time, CancellationToken ct)
    {
        if (!Guid.TryParse(http.User.FindFirstValue(AccessTokenService.SessionFamilyClaim), out var family))
        {
            return Problems.Create(StatusCodes.Status401Unauthorized, "UNAUTHENTICATED", "Sign in again.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // One phone per person (a teacher with several: the one opened last), and one person per phone: whoever used this phone before is not called on it.
        await db.PushDevices.IgnoreQueryFilters().Where(d => d.UserId == current.Id || d.Token == request.Token).ExecuteDeleteAsync(ct);
        db.PushDevices.Add(new PushDevice { UserId = current.Id, Token = request.Token, SessionFamilyId = family, UpdatedAt = time.GetUtcNow() });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            return Problems.Conflict("CONCURRENT_UPDATE", "This phone was registered at the same moment. Try again.");
        }

        await transaction.CommitAsync(ct);
        return TypedResults.NoContent();
    }
}
