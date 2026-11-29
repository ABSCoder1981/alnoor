using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ALNoor.Api.Features.Sessions;
using ALNoor.Api.Features.Usage;
using ALNoor.Api.Shared.Data;
using ALNoor.Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ALNoor.Api.Tests.Attendance;

/// <summary>Own database (this class's fixture), so the month's usage contains only what these tests create.</summary>
public sealed class UsageTests(DatabaseApiFixture fx) : IClassFixture<DatabaseApiFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Usage_counts_teacher_and_student_minutes_and_alerts_once_per_threshold()
    {
        // A tiny allowance so a short session crosses the thresholds (options are per test server).
        fx.Api.Services.GetRequiredService<IOptions<UsageOptions>>().Value.MonthlyParticipantMinutes = 10;

        var teacherPhone = await fx.CreateTeacherAsync();
        using var teacher = await fx.ClientForAsync(teacherPhone);
        var student = await fx.CreateActiveStudentAsync(teacher, "Usage Student");
        using var create = await teacher.PostAsJsonAsync("/api/classes", new { title = "Usage", timeZoneId = "Asia/Kolkata", defaultDurationMinutes = 60, schedule = Array.Empty<object>() }, Ct);
        var classId = (await create.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        (await teacher.PostAsJsonAsync($"/api/classes/{classId}/students", new { studentIds = new[] { student.Id } }, Ct)).Dispose();
        using var start = await teacher.PostAsync($"/api/classes/{classId}/sessions", null, Ct);
        var sessionId = (await start.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        await using var scope = fx.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AlNoorDbContext>();
        var startedAt = DateTimeOffset.UtcNow.AddMinutes(-5);
        await db.ClassSessions.IgnoreQueryFilters().Where(s => s.Id == sessionId).ExecuteUpdateAsync(u => u.SetProperty(s => s.StartedAt, startedAt), Ct);
        var room = await db.ClassSessions.IgnoreQueryFilters().Where(s => s.Id == sessionId).Select(s => s.RoomName).SingleAsync(Ct);
        using (var client = fx.Client())
        {
            var body = LiveKitWebhooks.Body("participant_joined", room, student.Id.ToString(), "PA_u", startedAt.AddMinutes(2));
            (await LiveKitWebhooks.PostAsync(client, body)).Dispose();
        }

        // Teacher ~5 min (whole session) + student ~3 min = ~8 of 10 → 80 %.
        var usage = await teacher.GetFromJsonAsync<JsonElement>("/api/usage/current", Ct);
        Assert.InRange(usage.GetProperty("usedMinutes").GetInt32(), 8, 9);
        Assert.Equal(10, usage.GetProperty("allowanceMinutes").GetInt32());
        Assert.Equal(80, usage.GetProperty("alertPercent").GetInt32());

        var monitor = fx.Api.Services.GetRequiredService<SessionMonitor>();
        await monitor.RunOnceAsync(Ct);
        await monitor.RunOnceAsync(Ct);
        var alerts = await db.UsageAlerts.OrderBy(a => a.ThresholdPercent).Select(a => a.ThresholdPercent).ToListAsync(Ct);
        Assert.Equal([60, 80], alerts); // Each threshold once, however often the monitor runs.
        Assert.True(await db.AuditLogs.IgnoreQueryFilters().AnyAsync(a => a.Action == "usage.alert", Ct));

        using var asStudent = await fx.ClientForAsync(student.Phone);
        using var forbidden = await asStudent.GetAsync("/api/usage/current", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }
}
