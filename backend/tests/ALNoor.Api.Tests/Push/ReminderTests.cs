using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ALNoor.Api.Features.Push;
using ALNoor.Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace ALNoor.Api.Tests.Push;

/// <summary>PRD FR-NTF-03: the teacher rings students who are missing from a live class; students never ring each other.</summary>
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

    private sealed record Scene(HttpClient Teacher, Guid ClassId, Guid SessionId, string Room, Pupil Missing, Pupil Present);

    private async Task<Pupil> PupilAsync(HttpClient teacher, string name)
    {
        var (id, phone) = await fx.CreateActiveStudentAsync(teacher, name);
        var client = await fx.ClientForAsync(phone);
        var token = $"fcm-token-{Guid.NewGuid():N}";
        using var response = await client.PutAsJsonAsync("/api/push/device", new { token }, Ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        return new Pupil(id, token, client);
    }

    /// <summary>A live class that started 10 minutes ago: one student is in it, one is missing.</summary>
    private async Task<Scene> LiveClassAsync()
    {
        var teacher = await fx.ClientForAsync(await fx.CreateTeacherAsync());
        var missing = await PupilAsync(teacher, "Bilal Missing");
        var present = await PupilAsync(teacher, "Dawud Present");
        using var create = await teacher.PostAsJsonAsync("/api/classes", new { title = "Hifz Group", timeZoneId = "Asia/Kolkata", defaultDurationMinutes = 60, schedule = Array.Empty<object>() }, Ct);
        var classId = (await BodyAsync(create)).GetProperty("id").GetGuid();
        (await teacher.PostAsJsonAsync($"/api/classes/{classId}/students", new { studentIds = new[] { missing.Id, present.Id } }, Ct)).Dispose();
        using var start = await teacher.PostAsync($"/api/classes/{classId}/sessions", null, Ct);
        var sessionId = (await BodyAsync(start)).GetProperty("id").GetGuid();
        var room = "";
        await fx.WithDbAsync(async db => room = await db.ClassSessions.IgnoreQueryFilters().Where(s => s.Id == sessionId).Select(s => s.RoomName).SingleAsync(Ct));
        fx.Api.Rooms.AddParticipant(room, present.Id, "Dawud");
        await AgeAsync(sessionId, TimeSpan.FromMinutes(10));
        return new Scene(teacher, classId, sessionId, room, missing, present);
    }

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
    public async Task The_teacher_rings_only_missing_students()
    {
        var s = await LiveClassAsync();

        var list = await s.Teacher.GetFromJsonAsync<JsonElement>($"/api/sessions/{s.SessionId}/reminders", Ct);
        var row = Assert.Single(list.GetProperty("missing").EnumerateArray());
        Assert.Equal(s.Missing.Id, row.GetProperty("id").GetGuid());
        Assert.Equal("Bilal Missing", row.GetProperty("name").GetString());
        Assert.Equal("Ready", row.GetProperty("state").GetString());
        Assert.DoesNotContain("+91", list.GetRawText(), StringComparison.Ordinal);

        using var ring = await RingAsync(s.Teacher, s.SessionId);
        var body = await BodyAsync(ring);
        Assert.Equal(1, body.GetProperty("rung").GetInt32());
        Assert.Equal("Bilal Missing", Assert.Single(body.GetProperty("reminders").GetProperty("history").EnumerateArray()).GetProperty("studentName").GetString());
        Assert.Equal([(s.Missing.Token, CallReason.Teacher)], await RemindersSentAsync(s.SessionId, 1));

        using var inClass = await RingAsync(s.Teacher, s.SessionId, s.Present.Id);
        await AssertProblemAsync(inClass, HttpStatusCode.Conflict, "ALREADY_IN_CLASS");
        using var join = await s.Teacher.PostAsync($"/api/sessions/{s.SessionId}/join", null, Ct);
        Assert.True((await BodyAsync(join)).GetProperty("canRemind").GetBoolean());
        using var joinStudent = await s.Present.Client.PostAsync($"/api/sessions/{s.SessionId}/join", null, Ct);
        Assert.False((await BodyAsync(joinStudent)).GetProperty("canRemind").GetBoolean());
    }

    [Fact]
    public async Task Nobody_else_can_ring()
    {
        var s = await LiveClassAsync();
        using var outsider = await fx.ClientForAsync((await fx.CreateActiveStudentAsync(s.Teacher)).Phone);
        using var otherTeacher = await fx.ClientForAsync(await fx.CreateTeacherAsync());
        using var anonymous = fx.Client();

        using var classmate = await RingAsync(s.Present.Client, s.SessionId, s.Missing.Id);
        Assert.Equal(HttpStatusCode.Forbidden, classmate.StatusCode);
        using var classmateList = await s.Present.Client.GetAsync($"/api/sessions/{s.SessionId}/reminders", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, classmateList.StatusCode);
        using var byOutsider = await RingAsync(outsider, s.SessionId);
        Assert.Equal(HttpStatusCode.Forbidden, byOutsider.StatusCode);
        using var byOtherTeacher = await RingAsync(otherTeacher, s.SessionId);
        Assert.Equal(HttpStatusCode.NotFound, byOtherTeacher.StatusCode);
        using var byNobody = await RingAsync(anonymous, s.SessionId);
        Assert.Equal(HttpStatusCode.Unauthorized, byNobody.StatusCode);

        // Someone who is not in this class cannot be rung.
        using var stranger = await RingAsync(s.Teacher, s.SessionId, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, stranger.StatusCode);
        Assert.DoesNotContain(fx.Api.Push.Sent, p => p.Call.SessionId == s.SessionId && p.Call.Reason != CallReason.ClassStarted);
    }

    [Fact]
    public async Task A_student_is_rung_at_most_every_three_minutes_and_three_times()
    {
        var s = await LiveClassAsync();
        for (var i = 0; i < 3; i++)
        {
            using var ring = await RingAsync(s.Teacher, s.SessionId, s.Missing.Id);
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
        Assert.Equal([CallReason.Teacher, CallReason.Teacher, CallReason.Teacher], (await RemindersSentAsync(s.SessionId, 3)).Select(r => r.Reason));
    }

    [Fact]
    public async Task Two_taps_at_the_same_moment_ring_once()
    {
        var s = await LiveClassAsync();
        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => RingAsync(s.Teacher, s.SessionId)));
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
        using var early = await RingAsync(s.Teacher, s.SessionId, s.Missing.Id);
        await AssertProblemAsync(early, HttpStatusCode.Conflict, "REMINDER_TOO_SOON");

        (await s.Teacher.PostAsync($"/api/sessions/{s.SessionId}/end", null, Ct)).Dispose();
        using var late = await RingAsync(s.Teacher, s.SessionId, s.Missing.Id);
        await AssertProblemAsync(late, HttpStatusCode.Conflict, "SESSION_NOT_LIVE");
    }

    [Fact]
    public async Task Students_without_a_signed_in_phone_or_removed_by_the_teacher_are_not_rung()
    {
        var s = await LiveClassAsync();
        await fx.WithDbAsync(db => db.PushDevices.IgnoreQueryFilters().Where(d => d.UserId == s.Missing.Id).ExecuteDeleteAsync(Ct));
        using var noPhone = await RingAsync(s.Teacher, s.SessionId, s.Missing.Id);
        await AssertProblemAsync(noPhone, HttpStatusCode.Conflict, "PHONE_NOT_REACHABLE");

        (await s.Teacher.PostAsync($"/api/sessions/{s.SessionId}/participants/{s.Present.Id}/remove", null, Ct)).Dispose();
        using var removed = await RingAsync(s.Teacher, s.SessionId, s.Present.Id);
        Assert.Equal(HttpStatusCode.NotFound, removed.StatusCode);
    }
}
