using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ALNoor.Api.Features.Push;
using ALNoor.Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace ALNoor.Api.Tests.Push;

/// <summary>PRD FR-NTF-03: the teacher or the one chosen class helper rings students who are missing from a live class.</summary>
public sealed class ReminderTests(DatabaseApiFixture fx) : IClassFixture<DatabaseApiFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<JsonElement> BodyAsync(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>(Ct);

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, (await BodyAsync(response)).GetProperty("code").GetString());
    }

    private sealed record Pupil(Guid Id, string Token, HttpClient Client);

    private sealed record Scene(HttpClient Teacher, Guid ClassId, Guid SessionId, string Room, Pupil Helper, Pupil Missing, Pupil Present);

    private async Task<Pupil> PupilAsync(HttpClient teacher, string name)
    {
        var (id, phone) = await fx.CreateActiveStudentAsync(teacher, name);
        var client = await fx.ClientForAsync(phone);
        var token = $"fcm-token-{Guid.NewGuid():N}";
        using var response = await client.PutAsJsonAsync("/api/push/device", new { token }, Ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        return new Pupil(id, token, client);
    }

    /// <summary>A live class that started 10 minutes ago: the helper and one student are in it, one student is missing.</summary>
    private async Task<Scene> LiveClassAsync()
    {
        var teacher = await fx.ClientForAsync(await fx.CreateTeacherAsync());
        var helper = await PupilAsync(teacher, "Ammar Helper");
        var missing = await PupilAsync(teacher, "Bilal Missing");
        var present = await PupilAsync(teacher, "Dawud Present");
        using var create = await teacher.PostAsJsonAsync("/api/classes", new { title = "Hifz Group", timeZoneId = "Asia/Kolkata", defaultDurationMinutes = 60, schedule = Array.Empty<object>() }, Ct);
        var classId = (await BodyAsync(create)).GetProperty("id").GetGuid();
        (await teacher.PostAsJsonAsync($"/api/classes/{classId}/students", new { studentIds = new[] { helper.Id, missing.Id, present.Id } }, Ct)).Dispose();
        using var chosen = await SetHelperAsync(teacher, classId, helper.Id);
        Assert.Equal(helper.Id, (await BodyAsync(chosen)).GetProperty("helperStudentId").GetGuid());
        using var start = await teacher.PostAsync($"/api/classes/{classId}/sessions", null, Ct);
        var sessionId = (await BodyAsync(start)).GetProperty("id").GetGuid();
        var room = "";
        await fx.WithDbAsync(async db => room = await db.ClassSessions.IgnoreQueryFilters().Where(s => s.Id == sessionId).Select(s => s.RoomName).SingleAsync(Ct));
        fx.Api.Rooms.AddParticipant(room, helper.Id, "Ammar");
        fx.Api.Rooms.AddParticipant(room, present.Id, "Dawud");
        await AgeAsync(sessionId, TimeSpan.FromMinutes(10));
        return new Scene(teacher, classId, sessionId, room, helper, missing, present);
    }

    private static Task<HttpResponseMessage> SetHelperAsync(HttpClient teacher, Guid classId, Guid? studentId) =>
        teacher.PutAsJsonAsync($"/api/classes/{classId}/helper", new { studentId }, Ct);

    private static Task<HttpResponseMessage> RingAsync(HttpClient client, Guid session, Guid? studentId = null) =>
        client.PostAsJsonAsync($"/api/sessions/{session}/reminders", new { studentId }, Ct);

    /// <summary>As if the class and all rings so far had happened this much earlier.</summary>
    private Task AgeAsync(Guid session, TimeSpan by) => fx.WithDbAsync(async db =>
    {
        await db.ClassSessions.IgnoreQueryFilters().Where(s => s.Id == session).ExecuteUpdateAsync(u => u.SetProperty(s => s.StartedAt, s => s.StartedAt - by), Ct);
        await db.SessionReminders.IgnoreQueryFilters().Where(r => r.SessionId == session).ExecuteUpdateAsync(u => u.SetProperty(r => r.CreatedAt, r => r.CreatedAt - by), Ct);
    });

    private async Task<List<(string Token, CallReason Reason)>> RemindersSentAsync(Guid session, int expected)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (true)
        {
            var sent = fx.Api.Push.Sent.Where(s => s.Call.SessionId == session && s.Call.Reason != CallReason.ClassStarted).Select(s => (s.Token, s.Call.Reason)).ToList();
            if (sent.Count >= expected)
            {
                return sent;
            }

            Assert.True(DateTime.UtcNow < deadline, $"Only {sent.Count} of {expected} reminder calls were sent.");
            await Task.Delay(20, Ct);
        }
    }

    [Fact]
    public async Task The_helper_rings_only_missing_students_and_sees_first_names_only()
    {
        var s = await LiveClassAsync();

        var list = await s.Helper.Client.GetFromJsonAsync<JsonElement>($"/api/sessions/{s.SessionId}/reminders", Ct);
        var row = Assert.Single(list.GetProperty("missing").EnumerateArray());
        Assert.Equal(s.Missing.Id, row.GetProperty("id").GetGuid());
        Assert.Equal("Bilal", row.GetProperty("name").GetString());
        Assert.Equal("Ready", row.GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, list.GetProperty("history").ValueKind);
        Assert.DoesNotContain("+91", list.GetRawText(), StringComparison.Ordinal);

        using var ring = await RingAsync(s.Helper.Client, s.SessionId);
        Assert.Equal(1, (await BodyAsync(ring)).GetProperty("rung").GetInt32());
        Assert.Equal([(s.Missing.Token, CallReason.Helper)], await RemindersSentAsync(s.SessionId, 1));

        var forTeacher = await s.Teacher.GetFromJsonAsync<JsonElement>($"/api/sessions/{s.SessionId}/reminders", Ct);
        Assert.Equal("Bilal Missing", forTeacher.GetProperty("missing")[0].GetProperty("name").GetString());
        var entry = Assert.Single(forTeacher.GetProperty("history").EnumerateArray());
        Assert.Equal("Ammar Helper", entry.GetProperty("rungBy").GetString());
        Assert.Equal("Bilal Missing", entry.GetProperty("studentName").GetString());

        using var inClass = await RingAsync(s.Helper.Client, s.SessionId, s.Present.Id);
        await AssertProblemAsync(inClass, HttpStatusCode.Conflict, "ALREADY_IN_CLASS");
        using var join = await s.Helper.Client.PostAsync($"/api/sessions/{s.SessionId}/join", null, Ct);
        Assert.True((await BodyAsync(join)).GetProperty("canRemind").GetBoolean());
        using var joinOther = await s.Present.Client.PostAsync($"/api/sessions/{s.SessionId}/join", null, Ct);
        Assert.False((await BodyAsync(joinOther)).GetProperty("canRemind").GetBoolean());
    }

    [Fact]
    public async Task Nobody_else_can_ring()
    {
        var s = await LiveClassAsync();
        using var outsider = await fx.ClientForAsync((await fx.CreateActiveStudentAsync(s.Teacher)).Phone);
        using var otherTeacher = await fx.ClientForAsync(await fx.CreateTeacherAsync());
        using var anonymous = fx.Client();

        using var classmate = await RingAsync(s.Present.Client, s.SessionId, s.Missing.Id);
        await AssertProblemAsync(classmate, HttpStatusCode.Forbidden, "NOT_CLASS_HELPER");
        using var classmateList = await s.Present.Client.GetAsync($"/api/sessions/{s.SessionId}/reminders", Ct);
        await AssertProblemAsync(classmateList, HttpStatusCode.Forbidden, "NOT_CLASS_HELPER");
        using var byOutsider = await RingAsync(outsider, s.SessionId);
        Assert.Equal(HttpStatusCode.NotFound, byOutsider.StatusCode);
        using var byOtherTeacher = await RingAsync(otherTeacher, s.SessionId);
        Assert.Equal(HttpStatusCode.NotFound, byOtherTeacher.StatusCode);
        using var byNobody = await RingAsync(anonymous, s.SessionId);
        Assert.Equal(HttpStatusCode.Unauthorized, byNobody.StatusCode);

        // A student cannot make themselves the helper, and another teacher cannot choose one.
        using var self = await SetHelperAsync(s.Present.Client, s.ClassId, s.Present.Id);
        Assert.Equal(HttpStatusCode.Forbidden, self.StatusCode);
        using var foreign = await SetHelperAsync(otherTeacher, s.ClassId, s.Present.Id);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);

        // Someone who is not in this class cannot be rung.
        using var stranger = await RingAsync(s.Teacher, s.SessionId, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, stranger.StatusCode);
        Assert.DoesNotContain(fx.Api.Push.Sent, p => p.Call.SessionId == s.SessionId && p.Call.Reason != CallReason.ClassStarted);
    }

    [Fact]
    public async Task A_student_is_rung_at_most_every_three_minutes_and_three_times_by_anyone()
    {
        var s = await LiveClassAsync();
        for (var i = 0; i < 3; i++)
        {
            using var ring = await RingAsync(i == 1 ? s.Teacher : s.Helper.Client, s.SessionId, s.Missing.Id);
            Assert.Equal(1, (await BodyAsync(ring)).GetProperty("rung").GetInt32());
            if (i < 2)
            {
                using var soon = await RingAsync(s.Teacher, s.SessionId, s.Missing.Id);
                await AssertProblemAsync(soon, HttpStatusCode.Conflict, "REMINDER_TOO_SOON");
                using var all = await RingAsync(s.Teacher, s.SessionId);
                var body = await BodyAsync(all);
                Assert.Equal(0, body.GetProperty("rung").GetInt32());
                Assert.InRange(body.GetProperty("reminders").GetProperty("missing")[0].GetProperty("waitSeconds").GetInt32(), 150, 180);
            }

            await AgeAsync(s.SessionId, TimeSpan.FromMinutes(3));
        }

        using var fourth = await RingAsync(s.Teacher, s.SessionId, s.Missing.Id);
        await AssertProblemAsync(fourth, HttpStatusCode.Conflict, "REMINDER_LIMIT");
        Assert.Equal([CallReason.Helper, CallReason.Teacher, CallReason.Helper], (await RemindersSentAsync(s.SessionId, 3)).Select(r => r.Reason));
    }

    [Fact]
    public async Task Two_taps_at_the_same_moment_ring_once()
    {
        var s = await LiveClassAsync();
        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => RingAsync(i % 2 == 0 ? s.Teacher : s.Helper.Client, s.SessionId)));
        var rung = 0;
        foreach (var r in responses)
        {
            rung += (await BodyAsync(r)).GetProperty("rung").GetInt32();
            r.Dispose();
        }

        Assert.Equal(1, rung);
    }

    [Fact]
    public async Task A_class_that_just_started_waits_and_an_ended_class_never_rings()
    {
        var s = await LiveClassAsync();
        await AgeAsync(s.SessionId, TimeSpan.FromMinutes(-9));
        using var early = await RingAsync(s.Helper.Client, s.SessionId, s.Missing.Id);
        await AssertProblemAsync(early, HttpStatusCode.Conflict, "REMINDER_TOO_SOON");

        (await s.Teacher.PostAsync($"/api/sessions/{s.SessionId}/end", null, Ct)).Dispose();
        using var late = await RingAsync(s.Helper.Client, s.SessionId, s.Missing.Id);
        await AssertProblemAsync(late, HttpStatusCode.Conflict, "SESSION_NOT_LIVE");
    }

    [Fact]
    public async Task Students_without_a_signed_in_phone_or_removed_by_the_teacher_are_not_rung()
    {
        var s = await LiveClassAsync();
        await fx.WithDbAsync(db => db.PushDevices.IgnoreQueryFilters().Where(d => d.UserId == s.Missing.Id).ExecuteDeleteAsync(Ct));
        using var noPhone = await RingAsync(s.Helper.Client, s.SessionId, s.Missing.Id);
        await AssertProblemAsync(noPhone, HttpStatusCode.Conflict, "PHONE_NOT_REACHABLE");

        (await s.Teacher.PostAsync($"/api/sessions/{s.SessionId}/participants/{s.Present.Id}/remove", null, Ct)).Dispose();
        using var removed = await RingAsync(s.Teacher, s.SessionId, s.Present.Id);
        Assert.Equal(HttpStatusCode.NotFound, removed.StatusCode);

        // A helper whom the teacher removed from this class cannot ring either.
        (await s.Teacher.PostAsync($"/api/sessions/{s.SessionId}/participants/{s.Helper.Id}/remove", null, Ct)).Dispose();
        using var byRemoved = await RingAsync(s.Helper.Client, s.SessionId);
        await AssertProblemAsync(byRemoved, HttpStatusCode.Forbidden, "REMOVED_FROM_SESSION");
    }

    [Fact]
    public async Task The_teacher_changes_the_helper_during_the_class()
    {
        var s = await LiveClassAsync();
        using var change = await SetHelperAsync(s.Teacher, s.ClassId, s.Present.Id);
        Assert.Equal(HttpStatusCode.OK, change.StatusCode);
        Assert.Contains($"Notice {s.Room} helper_off [{s.Helper.Id}]", fx.Api.Rooms.Calls);
        Assert.Contains($"Notice {s.Room} helper_on [{s.Present.Id}]", fx.Api.Rooms.Calls);
        using var former = await RingAsync(s.Helper.Client, s.SessionId);
        await AssertProblemAsync(former, HttpStatusCode.Forbidden, "NOT_CLASS_HELPER");
        using var now = await RingAsync(s.Present.Client, s.SessionId);
        Assert.Equal(1, (await BodyAsync(now)).GetProperty("rung").GetInt32());

        // Only a student of the class; students are not told who the helper is; leaving the class ends the role.
        var other = await fx.CreateActiveStudentAsync(s.Teacher);
        using var notEnrolled = await SetHelperAsync(s.Teacher, s.ClassId, other.Id);
        Assert.Equal(HttpStatusCode.BadRequest, notEnrolled.StatusCode);
        var asStudent = await s.Helper.Client.GetFromJsonAsync<JsonElement>($"/api/classes/{s.ClassId}", Ct);
        Assert.Equal(JsonValueKind.Null, asStudent.GetProperty("helperStudentId").ValueKind);
        (await s.Teacher.DeleteAsync($"/api/classes/{s.ClassId}/students/{s.Present.Id}", Ct)).Dispose();
        var after = await s.Teacher.GetFromJsonAsync<JsonElement>($"/api/classes/{s.ClassId}", Ct);
        Assert.Equal(JsonValueKind.Null, after.GetProperty("helperStudentId").ValueKind);
        using var gone = await RingAsync(s.Present.Client, s.SessionId);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);

        using var off = await SetHelperAsync(s.Teacher, s.ClassId, null);
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
    }
}
