using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ALNoor.Api.Features.Admin;
using ALNoor.Api.Shared.Data;
using ALNoor.Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ALNoor.Api.Tests.Security;

/// <summary>PRD 21.2 / M13: retention and deletion on request.</summary>
public sealed class PrivacyTests(DatabaseApiFixture fx) : IClassFixture<DatabaseApiFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Retention_removes_old_audit_logs_and_webhook_records_only()
    {
        await using var scope = fx.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AlNoorDbContext>();
        var now = DateTimeOffset.UtcNow;
        db.AuditLogs.AddRange(
            new AuditLog { TenantId = Tenant.DefaultId, Action = "test.old", CreatedAt = now.AddDays(-400) },
            new AuditLog { TenantId = Tenant.DefaultId, Action = "test.recent", CreatedAt = now.AddDays(-300) });
        db.WebhookEvents.AddRange(
            new WebhookEvent { EventId = $"EV_old_{Guid.NewGuid():N}"[..20], EventType = "room_started", ReceivedAt = now.AddDays(-31), EventCreatedAt = now.AddDays(-31), Payload = "{}" },
            new WebhookEvent { EventId = $"EV_new_{Guid.NewGuid():N}"[..20], EventType = "room_started", ReceivedAt = now.AddDays(-29), EventCreatedAt = now.AddDays(-29), Payload = "{}" });
        await db.SaveChangesAsync(Ct);

        var (audit, webhooks) = await scope.ServiceProvider.GetRequiredService<RetentionService>().CleanAsync(Ct);

        Assert.True(audit >= 1 && webhooks >= 1);
        Assert.False(await db.AuditLogs.AnyAsync(a => a.Action == "test.old", Ct));
        Assert.True(await db.AuditLogs.AnyAsync(a => a.Action == "test.recent", Ct));
        Assert.False(await db.WebhookEvents.AnyAsync(w => w.EventId.StartsWith("EV_old_"), Ct));
        Assert.True(await db.WebhookEvents.AnyAsync(w => w.EventId.StartsWith("EV_new_"), Ct));
    }

    [Fact]
    public async Task Delete_student_needs_deactivation_and_confirmation_then_removes_all_their_data()
    {
        var teacherPhone = await fx.CreateTeacherAsync();
        using var teacher = await fx.ClientForAsync(teacherPhone);
        var student = await fx.CreateActiveStudentAsync(teacher, "Delete Me");
        using (var phone = await fx.ClientForAsync(student.Phone))
        {
            using var register = await phone.PutAsJsonAsync("/api/push/device", new { token = $"fcm-token-{Guid.NewGuid():N}" }, Ct);
            Assert.Equal(HttpStatusCode.NoContent, register.StatusCode);
        }

        using var create = await teacher.PostAsJsonAsync("/api/classes", new { title = "Privacy", timeZoneId = "Asia/Kolkata", defaultDurationMinutes = 60, schedule = Array.Empty<object>() }, Ct);
        var classId = (await create.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        (await teacher.PostAsJsonAsync($"/api/classes/{classId}/students", new { studentIds = new[] { student.Id } }, Ct)).Dispose();
        using var start = await teacher.PostAsync($"/api/classes/{classId}/sessions", null, Ct);
        var sessionId = (await start.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        (await teacher.PutAsJsonAsync($"/api/classes/{classId}/caller", new { studentId = student.Id }, Ct)).Dispose();
        await fx.WithDbAsync(async db =>
        {
            db.TeacherCalls.Add(new TeacherCall { ClassId = classId, StudentId = student.Id, CreatedAt = DateTimeOffset.UtcNow });
            db.SessionReminders.Add(new SessionReminder { SessionId = sessionId, StudentId = student.Id, RungByUserId = student.Id, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(Ct);
        });
        await using (var scope = fx.Api.Services.CreateAsyncScope())
        {
            var room = await scope.ServiceProvider.GetRequiredService<AlNoorDbContext>().ClassSessions.IgnoreQueryFilters()
                .Where(s => s.Id == sessionId).Select(s => s.RoomName).SingleAsync(Ct);
            using var client = fx.Client();
            (await LiveKitWebhooks.PostAsync(client, LiveKitWebhooks.Body("participant_joined", room, student.Id.ToString(), "PA_del"))).Dispose();
        }

        (await teacher.PostAsync($"/api/sessions/{sessionId}/end", null, Ct)).Dispose();

        async Task<(int Exit, string Output)> RunAsync(params string[] extra)
        {
            using var output = new StringWriter();
            var exit = await AdminCommands.RunAsync(fx.Api.Services, ["delete-student", "--phone", student.Phone, .. extra], output, () => null);
            return (exit, output.ToString());
        }

        Assert.Equal(4, (await RunAsync("--confirm", "DELETE")).Exit); // Still active.

        using var deactivate = await teacher.PutAsJsonAsync($"/api/students/{student.Id}/status", new { isActive = false }, Ct);
        Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
        var unconfirmed = await RunAsync();
        Assert.Equal(5, unconfirmed.Exit);
        Assert.Contains("--confirm DELETE", unconfirmed.Output, StringComparison.Ordinal);

        var done = await RunAsync("--confirm", "DELETE");
        Assert.Equal(0, done.Exit);
        Assert.Contains("1 attendance records", done.Output, StringComparison.Ordinal);

        await using var check = fx.Api.Services.CreateAsyncScope();
        var db = check.ServiceProvider.GetRequiredService<AlNoorDbContext>();
        var id = student.Id;
        Assert.False(await db.Users.IgnoreQueryFilters().AnyAsync(u => u.Id == id, Ct));
        Assert.False(await db.AttendanceRecords.IgnoreQueryFilters().AnyAsync(a => a.StudentId == id, Ct));
        Assert.False(await db.ClassStudents.IgnoreQueryFilters().AnyAsync(e => e.StudentId == id, Ct));
        Assert.False(await db.PushDevices.IgnoreQueryFilters().AnyAsync(d => d.UserId == id, Ct));
        Assert.False(await db.SessionReminders.IgnoreQueryFilters().AnyAsync(r => r.StudentId == id || r.RungByUserId == id, Ct));
        Assert.False(await db.Classes.IgnoreQueryFilters().AnyAsync(c => c.HelperStudentId == id || c.CallerStudentId == id, Ct));
        Assert.False(await db.TeacherCalls.IgnoreQueryFilters().AnyAsync(t => t.StudentId == id, Ct));
        Assert.False(await db.RefreshTokens.IgnoreQueryFilters().AnyAsync(t => t.UserId == id, Ct));
        Assert.False(await db.WebhookEvents.AnyAsync(w => w.ParticipantIdentity == id.ToString(), Ct));
        var remaining = await db.AuditLogs.Where(a => a.ActorUserId == id || a.EntityId == id).Select(a => a.Action).ToListAsync(Ct);
        Assert.Equal(["student.deleted"], remaining);

        // The class and its session history stay for the teacher.
        var attendance = await teacher.GetFromJsonAsync<JsonElement>($"/api/sessions/{sessionId}/attendance", Ct);
        Assert.Equal(0, attendance.GetProperty("records").GetArrayLength());
    }
}
