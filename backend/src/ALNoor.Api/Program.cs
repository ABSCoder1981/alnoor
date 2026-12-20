using System.Text.Json.Serialization;
using ALNoor.Api.Features.Admin;
using ALNoor.Api.Features.AppRelease;
using ALNoor.Api.Features.Attendance;
using ALNoor.Api.Features.Auth;
using ALNoor.Api.Features.Classes;
using ALNoor.Api.Features.Dev;
using ALNoor.Api.Features.Lessons;
using ALNoor.Api.Features.LiveKit;
using ALNoor.Api.Features.Push;
using ALNoor.Api.Features.Sessions;
using ALNoor.Api.Features.Students;
using ALNoor.Api.Features.Usage;
using ALNoor.Api.Features.Webhooks;
using ALNoor.Api.Shared.Audit;
using ALNoor.Api.Shared.Data;
using ALNoor.Api.Shared.Security;
using ALNoor.Api.Shared.Tenancy;
using ALNoor.Api.Shared.Web;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// Secrets come from environment variables or `dotnet user-secrets`, never from appsettings.
// Configuration is read when services are built (not here), so every configuration source applies.
builder.Services.AddOptions<DatabaseOptions>()
    .Configure<IConfiguration>((options, configuration) => options.ConnectionString = configuration.GetConnectionString("Default"))
    .Validate(options => !string.IsNullOrWhiteSpace(options.ConnectionString),
        "Connection string 'ConnectionStrings:Default' is not configured. See README (First-time setup).")
    .ValidateOnStart();

builder.Services.AddScoped<TenantContext>();
builder.Services.AddDbContext<AlNoorDbContext>((services, options) =>
    options.UseNpgsql(services.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString));

builder.Services.AddHealthChecks()
    .AddDbContextCheck<AlNoorDbContext>("database", tags: ["ready"]);

builder.Services.AddAlNoorProblemDetails();
// Request validation for minimal APIs (DataAnnotations on request records); failures become 400 ProblemDetails.
builder.Services.AddValidation();
builder.Services.ConfigureHttpJsonOptions(options =>
{
    // Enums as names ("Student"); reading is case-insensitive. Integers are rejected.
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false));
    options.SerializerOptions.Converters.Add(new UtcDateTimeOffsetConverter());
});
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHttpContextAccessor();
builder.Services.AddLiveKit(builder.Configuration);
builder.Services.AddPush(builder.Configuration);
builder.Services.AddOpenApi();

// --- Authentication (PRD 17) ---------------------------------------------------
builder.Services.AddOptions<JwtOptions>()
    .Bind(builder.Configuration.GetSection(JwtOptions.SectionName))
    .ValidateDataAnnotations()
    .Validate(o => o.SigningKeyBytes().Length >= 32, "Jwt:SigningKey must be base64 of at least 32 random bytes.")
    .ValidateOnStart();
builder.Services.AddOptions<LoginPolicyOptions>()
    .Bind(builder.Configuration.GetSection(LoginPolicyOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtOptions>>((bearer, jwt) =>
    {
        bearer.MapInboundClaims = false; // Keep "sub", "role" as issued.
        bearer.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwt.Value.Issuer,
            ValidAudience = jwt.Value.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(jwt.Value.SigningKeyBytes()),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ClockSkew = TimeSpan.FromSeconds(30),
        };
    });
builder.Services.AddAuthorization();

builder.Services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.AddSingleton<AccessTokenService>();
builder.Services.AddSingleton<LoginRateLimiter>();
builder.Services.AddScoped<TokenIssuer>();
builder.Services.AddScoped<AuditLogger>();
builder.Services.AddScoped<CurrentUser>();
builder.Services.AddScoped<LiveRoomCleanup>();

// --- Android app updates (PRD FR-APP-01) --------------------------------------------
builder.Services.AddOptions<AppReleaseOptions>().Bind(builder.Configuration.GetSection(AppReleaseOptions.SectionName));
builder.Services.AddSingleton<AppReleaseStore>();

// --- Attendance, webhooks, automatic end, usage (Phase 5) ------------------------
builder.Services.AddOptions<SessionsOptions>()
    .Bind(builder.Configuration.GetSection(SessionsOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddOptions<UsageOptions>()
    .Bind(builder.Configuration.GetSection(UsageOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddScoped<AttendanceRecorder>();
builder.Services.AddScoped<SessionCloser>();
builder.Services.AddScoped<UsageService>();
builder.Services.AddScoped<WebhookProcessor>();
builder.Services.AddScoped<RetentionService>();
builder.Services.AddSingleton<LiveKitWebhookVerifier>();
builder.Services.AddSingleton<SessionMonitor>();
builder.Services.AddSingleton<ClassroomComments>();
builder.Services.AddHostedService(services => services.GetRequiredService<SessionMonitor>());

// Join endpoint: 20 requests/minute per signed-in user (PRD 21.1). Configurable so tests can lower it.
builder.Services.AddRateLimiter(options =>
{
    options.AddPolicy(SessionEndpoints.JoinRateLimitPolicy, http =>
    {
        var permits = http.RequestServices.GetRequiredService<IConfiguration>().GetValue("Sessions:JoinRequestsPerMinute", 20);
        var user = http.User.FindFirst("sub")?.Value ?? http.Connection.RemoteIpAddress?.ToString() ?? "anonymous";
        return RateLimitPartition.GetFixedWindowLimiter(user, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permits,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        });
    });
    // Comments in a live class: 10 per minute per user (owner request 2026-12-11), enough to talk, too few to flood.
    options.AddPolicy(ClassroomInteractionEndpoints.CommentRateLimitPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
        http.User.FindFirst("sub")?.Value ?? http.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = http.RequestServices.GetRequiredService<IConfiguration>().GetValue("Sessions:CommentsPerMinute", 10), Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    // Reminder calls: how often a phone may be rung is checked in the database; this only stops floods of requests.
    options.AddPolicy(ReminderEndpoints.RateLimitPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
        http.User.FindFirst("sub")?.Value ?? http.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 40, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    // App update check and download: anonymous, so limited per client address. A whole class behind one Wi-Fi fits.
    options.AddPolicy(AppReleaseEndpoints.LatestRateLimitPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy(AppReleaseEndpoints.DownloadRateLimitPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    // Webhooks are signature-checked; this only stops floods. LiveKit Cloud sends from many addresses.
    options.AddPolicy(WebhookEndpoints.RateLimitPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 600, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.OnRejected = async (context, ct) =>
    {
        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        context.HttpContext.Response.Headers.RetryAfter = "60";
        await context.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new ProblemDetailsContext
        {
            HttpContext = context.HttpContext,
            ProblemDetails = { Status = StatusCodes.Status429TooManyRequests, Title = "Too many requests. Wait a minute and try again." },
        });
    };
});

builder.Services.AddReverseProxySupport();
builder.Services.AddCors();
builder.Services.AddOptions<CorsOptions>().Configure<IConfiguration>((options, configuration) =>
{
    var allowedOrigins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
    options.AddDefaultPolicy(policy => policy
        .WithOrigins(allowedOrigins)
        .AllowAnyHeader()
        .AllowAnyMethod()
        .AllowCredentials());
});

var app = builder.Build();

// Developer commands (seed-teacher, reset-teacher-password) run instead of the web server.
if (AdminCommands.IsCommand(args))
{
    return await AdminCommands.RunAsync(app.Services, args, Console.Out, AdminCommands.ReadPasswordFromEnvironmentOrConsole);
}

// First, so rate limits, audit logs and HTTPS detection see the real client address behind Caddy.
app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

// Unhandled errors become RFC 9457 ProblemDetails without stack traces or internals.
app.UseExceptionHandler(new ExceptionHandlerOptions
{
    // Malformed request bodies are client errors (400), not server errors.
    StatusCodeSelector = exception => exception is BadHttpRequestException badRequest
        ? badRequest.StatusCode
        : StatusCodes.Status500InternalServerError,
});
app.UseStatusCodePages();
app.UseSecurityHeaders();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    // Phase 2 proof of concept only: unauthenticated token endpoint. Never mapped outside Development.
    app.MapDevLiveKitEndpoints();
}

// Liveness: the process is up. No dependencies checked.
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
// Readiness (used by uptime monitoring, PRD section 22.3): includes the database.
app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });

app.MapAuthEndpoints();
app.MapStudentEndpoints();
app.MapClassEndpoints();
app.MapSessionEndpoints();
app.MapClassroomInteractionEndpoints();
app.MapReminderEndpoints();
app.MapTeacherCallEndpoints();
app.MapLessonEndpoints();
app.MapPushEndpoints();
app.MapAttendanceEndpoints();
app.MapUsageEndpoints();
app.MapAppReleaseEndpoints();
app.MapWebhookEndpoints();

await app.RunAsync();
return 0;

/// <summary>Entry point marker used by integration tests (WebApplicationFactory).</summary>
public partial class Program;
