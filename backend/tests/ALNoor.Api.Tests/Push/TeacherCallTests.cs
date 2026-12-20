using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ALNoor.Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace ALNoor.Api.Tests.Push;

/// <summary>PRD FR-NTF-04: the one student the teacher allowed rings the teacher to start the class, around the class time only.</summary>
public sealed class TeacherCallTests(DatabaseApiFixture fx) : IClassFixture<DatabaseApiFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<JsonElement> BodyAsync(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>(Ct);

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, (await BodyAsync(response)).GetProperty("code").GetString());
    }

    private sealed record Scene(HttpClient Teacher, string TeacherToken, Guid ClassId, Guid AmmarId, HttpClient Ammar, Guid BilalId, HttpClient Bilal);

    /// <summary>A weekly hour that starts this many minutes from now.</summary>
    private static object[] HourStartingIn(double minutes)
    {
        var start = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow.AddMinutes(minutes), "Asia/Kolkata");
        return [new { dayOfWeek = (int)start.DayOfWeek, startTimeLocal = start.ToString("HH:mm", CultureInfo.InvariantCulture), durationMinutes = 60 }];
    }

    private static async Task<Guid> CreateClassAsync(HttpClient teacher, object[] schedule, params Guid[] students)
    {
        using var create = await teacher.PostAsJsonAsync("/api/classes", new { title = "Hifz Group", timeZoneId = "Asia/Kolkata", defaultDurationMinutes = 60, schedule }, Ct);
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var id = (await BodyAsync(create)).GetProperty("id").GetGuid();
        (await teacher.PostAsJsonAsync($"/api/classes/{id}/students", new { studentIds = students }, Ct)).Dispose();
        return id;
    }

    /// <summary>Class time is now, the class has not started, the teacher's phone can ring, and Ammar is allowed to call.</summary>
    private async Task<Scene> SceneAsync(double startsInMinutes = -5)
    {
        var teacher = await fx.ClientForAsync(await fx.CreateTeacherAsync());
        var token = $"fcm-token-{Guid.NewGuid():N}";
        using var register = await teacher.PutAsJsonAsync("/api/push/device", new { token }, Ct);
        Assert.Equal(HttpStatusCode.NoContent, register.StatusCode);
        var ammar = await fx.CreateActiveStudentAsync(teacher, "Ammar Ali");
        var bilal = await fx.CreateActiveStudentAsync(teacher, "Bilal Khan");
        var classId = await CreateClassAsync(teacher, HourStartingIn(startsInMinutes), ammar.Id, bilal.Id);
        using var allow = await AllowAsync(teacher, classId, ammar.Id);
        Assert.Equal(ammar.Id, (await BodyAsync(allow)).GetProperty("callerStudentId").GetGuid());
        return new Scene(teacher, token, classId, ammar.Id, await fx.ClientForAsync(ammar.Phone), bilal.Id, await fx.ClientForAsync(bilal.Phone));
    }

    private static Task<HttpResponseMessage> AllowAsync(HttpClient teacher, Guid classId, Guid? studentId) =>
        teacher.PutAsJsonAsync($"/api/classes/{classId}/caller", new { studentId }, Ct);

    private static Task<HttpResponseMessage> CallAsync(HttpClient student, Guid classId) => student.PostAsync($"/api/classes/{classId}/call-teacher", null, Ct);

    private static async Task<JsonElement> StatusAsync(HttpClient student, Guid classId)
    {
        var one = (await student.GetFromJsonAsync<JsonElement>($"/api/classes/{classId}", Ct)).GetProperty("teacherCall");
        var list = await student.GetFromJsonAsync<JsonElement>("/api/classes", Ct);
        var same = list.EnumerateArray().Single(c => c.GetProperty("id").GetGuid() == classId).GetProperty("teacherCall");
        Assert.Equal(one.ValueKind, same.ValueKind); // The home screen and the class page agree.
        if (one.ValueKind == JsonValueKind.Object)
        {
            Assert.Equal(one.GetProperty("state").GetString(), same.GetProperty("state").GetString());
        }

        return one;
    }

    private static async Task AssertStateAsync(HttpClient student, Guid classId, string state) =>
        Assert.Equal(state, (await StatusAsync(student, classId)).GetProperty("state").GetString());

    private Task AgeRingsAsync(Guid classId, TimeSpan by) => fx.WithDbAsync(db =>
        db.TeacherCalls.IgnoreQueryFilters().Where(t => t.ClassId == classId).ExecuteUpdateAsync(u => u.SetProperty(t => t.CreatedAt, t => t.CreatedAt - by), Ct));

    private int Rung(Guid classId) => fx.Api.Push.StartClassSent.Count(s => s.Call.ClassId == classId);

    private static async Task<Guid> StartAsync(HttpClient teacher, Guid classId)
    {
        using var start = await teacher.PostAsync($"/api/classes/{classId}/sessions", null, Ct);
        Assert.Equal(HttpStatusCode.Created, start.StatusCode);
        return (await BodyAsync(start)).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task The_allowed_student_rings_only_the_teacher_with_only_the_class_title()
    {
        var s = await SceneAsync();
        await AssertStateAsync(s.Ammar, s.ClassId, "Ready");

        using var call = await CallAsync(s.Ammar, s.ClassId);
        Assert.Equal(HttpStatusCode.OK, call.StatusCode);
        var status = await BodyAsync(call);
        Assert.Equal("Wait", status.GetProperty("state").GetString());
        Assert.Equal(1, status.GetProperty("timesRung").GetInt32());
        Assert.InRange(status.GetProperty("waitSeconds").GetInt32(), 170, 180);

        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (Rung(s.ClassId) == 0)
        {
            Assert.True(DateTime.UtcNow < deadline, "The teacher was not rung.");
            await Task.Delay(20, Ct);
        }

        var (token, sent) = Assert.Single(fx.Api.Push.StartClassSent, p => p.Call.ClassId == s.ClassId);
        Assert.Equal(s.TeacherToken, token);
        Assert.Equal("Hifz Group", sent.ClassTitle);
        Assert.DoesNotContain(fx.Api.Push.Sent, p => p.Token == s.TeacherToken);

        // The teacher starts: the student sees Join instead.
        await StartAsync(s.Teacher, s.ClassId);
        Assert.Equal(JsonValueKind.Null, (await StatusAsync(s.Ammar, s.ClassId)).ValueKind);
        using var live = await CallAsync(s.Ammar, s.ClassId);
        await AssertProblemAsync(live, HttpStatusCode.Conflict, "SESSION_LIVE");
    }

    [Fact]
    public async Task Nobody_else_can_call_or_choose_who_may()
    {
        var s = await SceneAsync();
        using var otherTeacher = await fx.ClientForAsync(await fx.CreateTeacherAsync());
        var outsider = await fx.CreateActiveStudentAsync(s.Teacher);
        using var outsiderClient = await fx.ClientForAsync(outsider.Phone);
        using var anonymous = fx.Client();

        Assert.Equal(JsonValueKind.Null, (await StatusAsync(s.Bilal, s.ClassId)).ValueKind);
        using var classmate = await CallAsync(s.Bilal, s.ClassId);
        await AssertProblemAsync(classmate, HttpStatusCode.Forbidden, "NOT_ALLOWED_TO_CALL");
        using var byOutsider = await CallAsync(outsiderClient, s.ClassId);
        Assert.Equal(HttpStatusCode.NotFound, byOutsider.StatusCode);
        using var byTeacher = await CallAsync(s.Teacher, s.ClassId);
        Assert.Equal(HttpStatusCode.Forbidden, byTeacher.StatusCode);
        using var byNobody = await CallAsync(anonymous, s.ClassId);
        Assert.Equal(HttpStatusCode.Unauthorized, byNobody.StatusCode);

        using var self = await AllowAsync(s.Bilal, s.ClassId, s.BilalId);
        Assert.Equal(HttpStatusCode.Forbidden, self.StatusCode);
        using var foreign = await AllowAsync(otherTeacher, s.ClassId, s.BilalId);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        using var notInClass = await AllowAsync(s.Teacher, s.ClassId, outsider.Id);
        Assert.Equal(HttpStatusCode.BadRequest, notInClass.StatusCode);

        // Students are not told who is allowed.
        var asStudent = await s.Bilal.GetFromJsonAsync<JsonElement>($"/api/classes/{s.ClassId}", Ct);
        Assert.Equal(JsonValueKind.Null, asStudent.GetProperty("callerStudentId").ValueKind);
        Assert.Equal(0, Rung(s.ClassId));
    }

    [Fact]
    public async Task Choosing_another_student_or_removing_them_ends_the_permission()
    {
        var s = await SceneAsync();
        using var change = await AllowAsync(s.Teacher, s.ClassId, s.BilalId);
        using var former = await CallAsync(s.Ammar, s.ClassId);
        await AssertProblemAsync(former, HttpStatusCode.Forbidden, "NOT_ALLOWED_TO_CALL");
        await AssertStateAsync(s.Bilal, s.ClassId, "Ready");

        (await s.Teacher.DeleteAsync($"/api/classes/{s.ClassId}/students/{s.BilalId}", Ct)).Dispose();
        var after = await s.Teacher.GetFromJsonAsync<JsonElement>($"/api/classes/{s.ClassId}", Ct);
        Assert.Equal(JsonValueKind.Null, after.GetProperty("callerStudentId").ValueKind);
        using var removed = await CallAsync(s.Bilal, s.ClassId);
        Assert.Equal(HttpStatusCode.NotFound, removed.StatusCode);

        (await AllowAsync(s.Teacher, s.ClassId, s.AmmarId)).Dispose();
        (await AllowAsync(s.Teacher, s.ClassId, null)).Dispose();
        using var off = await CallAsync(s.Ammar, s.ClassId);
        await AssertProblemAsync(off, HttpStatusCode.Forbidden, "NOT_ALLOWED_TO_CALL");
    }

    [Theory]
    [InlineData(12, false)]
    [InlineData(8, true)]
    [InlineData(-63, true)]
    [InlineData(-67, false)]
    public async Task Only_from_ten_minutes_before_until_five_minutes_after(double startsInMinutes, bool allowed)
    {
        var s = await SceneAsync(startsInMinutes);
        await AssertStateAsync(s.Ammar, s.ClassId, allowed ? "Ready" : "NotNow");
        using var call = await CallAsync(s.Ammar, s.ClassId);
        if (allowed)
        {
            Assert.Equal(HttpStatusCode.OK, call.StatusCode);
        }
        else
        {
            await AssertProblemAsync(call, HttpStatusCode.Conflict, "NOT_CLASS_TIME");
        }
    }

    [Fact]
    public async Task At_most_every_three_minutes_and_three_times_per_class_time()
    {
        var s = await SceneAsync(-30);
        for (var i = 0; i < 3; i++)
        {
            using var call = await CallAsync(s.Ammar, s.ClassId);
            Assert.Equal(HttpStatusCode.OK, call.StatusCode);
            if (i < 2)
            {
                using var soon = await CallAsync(s.Ammar, s.ClassId);
                await AssertProblemAsync(soon, HttpStatusCode.Conflict, "REMINDER_TOO_SOON");
            }

            await AgeRingsAsync(s.ClassId, TimeSpan.FromMinutes(3));
        }

        using var fourth = await CallAsync(s.Ammar, s.ClassId);
        await AssertProblemAsync(fourth, HttpStatusCode.Conflict, "REMINDER_LIMIT");
        await AgeRingsAsync(s.ClassId, TimeSpan.FromHours(2)); // The next class time starts at zero again.
        await AssertStateAsync(s.Ammar, s.ClassId, "Ready");
    }

    [Fact]
    public async Task Taps_at_the_same_moment_ring_once()
    {
        var s = await SceneAsync();
        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => CallAsync(s.Ammar, s.ClassId)));
        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Array.ForEach(responses, r => r.Dispose());
    }

    [Fact]
    public async Task A_teacher_who_is_teaching_has_finished_or_has_no_phone_is_not_rung()
    {
        var s = await SceneAsync();
        var other = await CreateClassAsync(s.Teacher, []);
        var session = await StartAsync(s.Teacher, other);
        using var busy = await CallAsync(s.Ammar, s.ClassId);
        await AssertProblemAsync(busy, HttpStatusCode.Conflict, "TEACHER_BUSY");
        (await s.Teacher.PostAsync($"/api/sessions/{session}/end", null, Ct)).Dispose();
        await AssertStateAsync(s.Ammar, s.ClassId, "Ready"); // Another class ended, not this one.

        await fx.WithDbAsync(db => db.PushDevices.IgnoreQueryFilters().Where(d => d.Token == s.TeacherToken).ExecuteDeleteAsync(Ct));
        using var noPhone = await CallAsync(s.Ammar, s.ClassId);
        await AssertProblemAsync(noPhone, HttpStatusCode.Conflict, "PHONE_NOT_REACHABLE");

        var held = await StartAsync(s.Teacher, s.ClassId);
        (await s.Teacher.PostAsync($"/api/sessions/{held}/end", null, Ct)).Dispose();
        using var finished = await CallAsync(s.Ammar, s.ClassId);
        await AssertProblemAsync(finished, HttpStatusCode.Conflict, "CLASS_ALREADY_HELD");
        Assert.Equal(0, Rung(s.ClassId));
    }
}
