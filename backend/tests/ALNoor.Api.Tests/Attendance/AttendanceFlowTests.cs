using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ALNoor.Api.Features.Sessions;
using ALNoor.Api.Shared.Data;
using ALNoor.Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ALNoor.Api.Tests.Attendance;

public sealed class AttendanceFlowTests(DatabaseApiFixture fx) : IClassFixture<DatabaseApiFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<JsonElement> BodyAsync(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>(Ct);

    private sealed record Live(HttpClient Teacher, Guid TeacherId, Guid ClassId, List<(Guid Id, string Phone)> Students, Guid SessionId, string Room, DateTimeOffset StartedAt)
        : IDisposable
    {
        public void Dispose() => Teacher.Dispose();
    }

    /// <summary>A teacher, a class with enrolled students, and a live session that started <paramref name="minutesAgo"/> minutes ago.</summary>
    private async Task<Live> LiveSessionAsync(int students, int minutesAgo = 10)
    {
        var teacherPhone = await fx.CreateTeacherAsync();
        var teacher = await fx.ClientForAsync(teacherPhone);
        var me = await teacher.GetFromJsonAsync<JsonElement>("/api/auth/me", Ct);
        using var create = await teacher.PostAsJsonAsync("/api/classes", new { title = "Tajweed", timeZoneId = "Asia/Kolkata", defaultDurationMinutes = 60, schedule = Array.Empty<object>() }, Ct);
        var classId = (await BodyAsync(create)).GetProperty("id").GetGuid();
        var list = new List<(Guid, string)>();
        for (var i = 0; i < students; i++)
        {
            list.Add(await fx.CreateActiveStudentAsync(teacher, $"Student{i} Family"));
        }

        if (students > 0)
        {
            (await teacher.PostAsJsonAsync($"/api/classes/{classId}/students", new { studentIds = list.Select(s => s.Item1) }, Ct)).Dispose();
        }

        using var start = await teacher.PostAsync($"/api/classes/{classId}/sessions", null, Ct);
        var sessionId = (await BodyAsync(start)).GetProperty("id").GetGuid();
        await using var scope = fx.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AlNoorDbContext>();
        var startedAt = DateTimeOffset.UtcNow.AddMinutes(-minutesAgo);
        await db.ClassSessions.IgnoreQueryFilters().Where(s => s.Id == sessionId)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.StartedAt, startedAt), Ct);
        var session = await db.ClassSessions.IgnoreQueryFilters().AsNoTracking().SingleAsync(s => s.Id == sessionId, Ct);
        return new Live(teacher, me.GetProperty("id").GetGuid(), classId, list, sessionId, session.RoomName, session.StartedAt);
    }

    private async Task SendAsync(string type, Live s, Guid user, string sid, TimeSpan after, string? id = null)
    {
        using var client = fx.Client();
        using var r = await LiveKitWebhooks.PostAsync(client, LiveKitWebhooks.Body(type, s.Room, user.ToString(), sid, s.StartedAt + after, id));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    private static JsonElement RecordOf(JsonElement attendance, Guid studentId) =>
        attendance.GetProperty("records").EnumerateArray().Single(r => r.GetProperty("studentId").GetGuid() == studentId);

    private static void AssertSeconds(int expected, JsonElement record) =>
        Assert.InRange(record.GetProperty("durationSeconds").GetInt32(), expected - 2, expected + 2); // Webhook times are whole seconds.

    [Fact]
    public async Task Webhooks_need_a_valid_signature_and_a_readable_body()
    {
        using var client = fx.Client();
        var body = LiveKitWebhooks.Body("room_started", "s_unknown");

        using var missing = await LiveKitWebhooks.PostAsync(client, body, authorization: null);
        using var forged = await LiveKitWebhooks.PostAsync(client, body, LiveKitWebhooks.Sign(body, secret: "attacker-secret-0123456789-abcdefgh"));
        using var tampered = await LiveKitWebhooks.PostAsync(client, body.Replace("s_unknown", "s_other", StringComparison.Ordinal), LiveKitWebhooks.Sign(body));
        using var expired = await LiveKitWebhooks.PostAsync(client, body, LiveKitWebhooks.Sign(body, DateTimeOffset.UtcNow.AddMinutes(-10)));
        Assert.All(new[] { missing, forged, tampered, expired }, r => Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode));
        Assert.Equal("INVALID_SIGNATURE", (await BodyAsync(forged)).GetProperty("code").GetString());

        using var garbage = await LiveKitWebhooks.PostAsync(client, """{"hello":"world"}""");
        Assert.Equal(HttpStatusCode.BadRequest, garbage.StatusCode);
        using var huge = await LiveKitWebhooks.PostAsync(client, new string('x', 70 * 1024));
        Assert.Equal(HttpStatusCode.BadRequest, huge.StatusCode);

        using var ok = await LiveKitWebhooks.PostAsync(client, body); // Unknown room: stored, ignored.
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
    }

    [Fact]
    public async Task Join_and_leave_events_build_attendance_in_any_order_and_only_once()
    {
        using var s = await LiveSessionAsync(students: 2);
        var (a, b) = (s.Students[0].Id, s.Students[1].Id);

        // Student A: 1:00–4:00, reconnects 30 s later (merged), 4:30–6:00 → 5 min, 2 connections.
        await SendAsync("participant_joined", s, a, "PA_a1", TimeSpan.FromMinutes(1), id: "EV_a1_join");
        await SendAsync("participant_joined", s, a, "PA_a1", TimeSpan.FromMinutes(1), id: "EV_a1_join"); // Same event twice.
        await SendAsync("participant_left", s, a, "PA_a1", TimeSpan.FromMinutes(4));
        await SendAsync("participant_left", s, a, "PA_a2", TimeSpan.FromMinutes(6)); // Leave arrives before its join.
        await SendAsync("participant_joined", s, a, "PA_a2", TimeSpan.FromSeconds(270));

        // Student B: 30 s, then back after 2.5 min for 20 s → 50 s in total: absent.
        await SendAsync("participant_joined", s, b, "PA_b1", TimeSpan.FromMinutes(2));
        await SendAsync("participant_connection_aborted", s, b, "PA_b1", TimeSpan.FromSeconds(150));
        await SendAsync("participant_joined", s, b, "PA_b2", TimeSpan.FromMinutes(5));
        await SendAsync("participant_left", s, b, "PA_b2", TimeSpan.FromSeconds(320));

        // Teacher and strangers are not tracked.
        await SendAsync("participant_joined", s, s.TeacherId, "PA_t", TimeSpan.Zero);
        await SendAsync("participant_joined", s, Guid.CreateVersion7(), "PA_x", TimeSpan.Zero);

        var attendance = await s.Teacher.GetFromJsonAsync<JsonElement>($"/api/sessions/{s.SessionId}/attendance", Ct);
        Assert.Equal(2, attendance.GetProperty("records").GetArrayLength());
        var ra = RecordOf(attendance, a);
        AssertSeconds(300, ra);
        Assert.Equal(2, ra.GetProperty("connectionCount").GetInt32());
        Assert.Equal("Present", ra.GetProperty("status").GetString());
        Assert.False(ra.GetProperty("isConnected").GetBoolean());
        var rb = RecordOf(attendance, b);
        AssertSeconds(50, rb);
        Assert.Equal("Absent", rb.GetProperty("status").GetString());

        await using var scope = fx.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AlNoorDbContext>();
        Assert.Equal(1, await db.WebhookEvents.CountAsync(e => e.EventId == "EV_a1_join", Ct));
        var payloads = await db.WebhookEvents.Where(e => e.RoomName == s.Room).Select(e => e.Payload).ToListAsync(Ct);
        Assert.DoesNotContain(payloads, p => p.Contains("turn", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Ending_closes_open_connections_adds_missed_joins_and_marks_absentees()
    {
        using var s = await LiveSessionAsync(students: 3);
        var (a, b, c) = (s.Students[0].Id, s.Students[1].Id, s.Students[2].Id);

        await SendAsync("participant_joined", s, a, "PA_a", TimeSpan.FromMinutes(1)); // Still in class at the end.
        fx.Api.Rooms.AddParticipant(s.Room, a, "Student0", sid: "PA_a", joinedAt: s.StartedAt.AddMinutes(1));
        // B's join webhook was lost; the room list at the end still shows B.
        fx.Api.Rooms.AddParticipant(s.Room, b, "Student1", sid: "PA_b", joinedAt: s.StartedAt.AddMinutes(2));

        var live = await s.Teacher.GetFromJsonAsync<JsonElement>($"/api/sessions/{s.SessionId}/attendance", Ct);
        Assert.True(RecordOf(live, a).GetProperty("isConnected").GetBoolean());
        Assert.Equal("Absent", RecordOf(live, c).GetProperty("status").GetString()); // Not joined yet, listed anyway.

        using var end = await s.Teacher.PostAsync($"/api/sessions/{s.SessionId}/end", null, Ct);
        Assert.Equal(HttpStatusCode.OK, end.StatusCode);
        var endedAt = (await BodyAsync(end)).GetProperty("endedAt").GetDateTimeOffset();

        var final = await s.Teacher.GetFromJsonAsync<JsonElement>($"/api/sessions/{s.SessionId}/attendance", Ct);
        Assert.Equal(3, final.GetProperty("records").GetArrayLength());
        var ra = RecordOf(final, a);
        AssertSeconds((int)(endedAt - s.StartedAt.AddMinutes(1)).TotalSeconds, ra);
        Assert.Equal(endedAt, ra.GetProperty("lastLeftAt").GetDateTimeOffset(), TimeSpan.FromSeconds(1));
        Assert.Equal("Present", ra.GetProperty("status").GetString());
        AssertSeconds((int)(endedAt - s.StartedAt.AddMinutes(2)).TotalSeconds, RecordOf(final, b));
        var rc = RecordOf(final, c);
        Assert.Equal(("Absent", 0, 0), (rc.GetProperty("status").GetString(), rc.GetProperty("durationSeconds").GetInt32(), rc.GetProperty("connectionCount").GetInt32()));

        // A's real leave arrives late: the earlier time wins.
        await SendAsync("participant_left", s, a, "PA_a", TimeSpan.FromMinutes(3));
        var corrected = await s.Teacher.GetFromJsonAsync<JsonElement>($"/api/sessions/{s.SessionId}/attendance", Ct);
        AssertSeconds(120, RecordOf(corrected, a));
    }

    [Fact]
    public async Task Attendance_is_visible_only_to_the_class_teacher_and_the_student_themself()
    {
        using var s = await LiveSessionAsync(students: 2);
        using var other = await LiveSessionAsync(students: 1);
        await SendAsync("participant_joined", s, s.Students[0].Id, "PA_1", TimeSpan.FromMinutes(1));
        (await s.Teacher.PostAsync($"/api/sessions/{s.SessionId}/end", null, Ct)).Dispose();

        // Session attendance: class teacher only.
        using var otherTeacher = await other.Teacher.GetAsync($"/api/sessions/{s.SessionId}/attendance", Ct);
        Assert.Equal(HttpStatusCode.NotFound, otherTeacher.StatusCode);
        using var student0 = await fx.ClientForAsync(s.Students[0].Phone);
        using var asStudent = await student0.GetAsync($"/api/sessions/{s.SessionId}/attendance", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, asStudent.StatusCode);

        // Class history with counts.
        var history = await s.Teacher.GetFromJsonAsync<JsonElement>($"/api/classes/{s.ClassId}/attendance?page=1&pageSize=10", Ct);
        Assert.Equal(1, history.GetProperty("totalCount").GetInt32());
        var item = history.GetProperty("items")[0];
        Assert.Equal((1, 1), (item.GetProperty("presentCount").GetInt32(), item.GetProperty("absentCount").GetInt32()));
        using var notMine = await other.Teacher.GetAsync($"/api/classes/{s.ClassId}/attendance", Ct);
        Assert.Equal(HttpStatusCode.NotFound, notMine.StatusCode);
        using var badPage = await s.Teacher.GetAsync($"/api/classes/{s.ClassId}/attendance?pageSize=1000", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, badPage.StatusCode);

        // Student history: own, or their teacher's view; nobody else.
        var own = await student0.GetFromJsonAsync<JsonElement>($"/api/students/{s.Students[0].Id}/attendance", Ct);
        Assert.Equal("Present", own.GetProperty("items")[0].GetProperty("status").GetString());
        Assert.Equal("Tajweed", own.GetProperty("items")[0].GetProperty("classTitle").GetString());
        using var classmate = await student0.GetAsync($"/api/students/{s.Students[1].Id}/attendance", Ct);
        Assert.Equal(HttpStatusCode.NotFound, classmate.StatusCode);
        var teacherView = await s.Teacher.GetFromJsonAsync<JsonElement>($"/api/students/{s.Students[1].Id}/attendance", Ct);
        Assert.Equal("Absent", teacherView.GetProperty("items")[0].GetProperty("status").GetString());
        using var strangerTeacher = await other.Teacher.GetAsync($"/api/students/{s.Students[1].Id}/attendance", Ct);
        Assert.Equal(HttpStatusCode.NotFound, strangerTeacher.StatusCode);
    }

    [Fact]
    public async Task Monitor_ends_a_session_once_the_teacher_has_been_away_for_the_timeout()
    {
        using var abandoned = await LiveSessionAsync(students: 1, minutesAgo: 11);
        using var teaching = await LiveSessionAsync(students: 1, minutesAgo: 11);
        using var recent = await LiveSessionAsync(students: 1, minutesAgo: 5);
        fx.Api.Rooms.AddParticipant(teaching.Room, teaching.TeacherId, "Ustadh");
        fx.Api.Rooms.AddParticipant(abandoned.Room, abandoned.Students[0].Id, "Student0"); // A student alone does not keep it open.

        await fx.Api.Services.GetRequiredService<SessionMonitor>().RunOnceAsync(Ct);

        var ended = await abandoned.Teacher.GetFromJsonAsync<JsonElement>($"/api/sessions/{abandoned.SessionId}", Ct);
        Assert.Equal(("Ended", "Timeout"), (ended.GetProperty("status").GetString(), ended.GetProperty("endReason").GetString()));
        Assert.False(fx.Api.Rooms.RoomExists(abandoned.Room));
        var attendance = await abandoned.Teacher.GetFromJsonAsync<JsonElement>($"/api/sessions/{abandoned.SessionId}/attendance", Ct);
        Assert.Equal(1, attendance.GetProperty("records").GetArrayLength()); // Finalized like a normal end.

        Assert.Equal("Live", (await teaching.Teacher.GetFromJsonAsync<JsonElement>($"/api/sessions/{teaching.SessionId}", Ct)).GetProperty("status").GetString());
        Assert.Equal("Live", (await recent.Teacher.GetFromJsonAsync<JsonElement>($"/api/sessions/{recent.SessionId}", Ct)).GetProperty("status").GetString());

        // The teacher seen now resets the clock; when they leave, the timeout starts from that moment.
        await using var scope = fx.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AlNoorDbContext>();
        var seen = await db.ClassSessions.IgnoreQueryFilters().Where(x => x.Id == teaching.SessionId).Select(x => x.TeacherLastSeenAt).SingleAsync(Ct);
        Assert.NotNull(seen);
        await fx.Api.Rooms.DeleteRoomAsync(teaching.Room, Ct); // Teacher gone (room closed).
        await fx.Api.Services.GetRequiredService<SessionMonitor>().RunOnceAsync(Ct);
        Assert.Equal("Live", (await teaching.Teacher.GetFromJsonAsync<JsonElement>($"/api/sessions/{teaching.SessionId}", Ct)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Monitor_does_not_end_sessions_when_livekit_cannot_be_reached()
    {
        using var s = await LiveSessionAsync(students: 0, minutesAgo: 30);
        fx.Api.Rooms.Unavailable = true;
        try
        {
            await fx.Api.Services.GetRequiredService<SessionMonitor>().RunOnceAsync(Ct);
        }
        finally
        {
            fx.Api.Rooms.Unavailable = false;
        }

        Assert.Equal("Live", (await s.Teacher.GetFromJsonAsync<JsonElement>($"/api/sessions/{s.SessionId}", Ct)).GetProperty("status").GetString());
    }
}
