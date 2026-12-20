using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ALNoor.Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace ALNoor.Api.Tests.Push;

/// <summary>PRD FR-NTF-02: starting a class calls the phones of its students, and nobody else's.</summary>
public sealed class ClassCallTests(DatabaseApiFixture fx) : IClassFixture<DatabaseApiFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string NewToken() => $"fcm-token-{Guid.NewGuid():N}";

    private static async Task<JsonElement> BodyAsync(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>(Ct);

    private static async Task<Guid> CreateClassAsync(HttpClient teacher, params Guid[] students)
    {
        using var create = await teacher.PostAsJsonAsync("/api/classes", new { title = "Hifz Group", timeZoneId = "Asia/Kolkata", defaultDurationMinutes = 60, schedule = Array.Empty<object>() }, Ct);
        var id = (await BodyAsync(create)).GetProperty("id").GetGuid();
        if (students.Length > 0)
        {
            using var enroll = await teacher.PostAsJsonAsync($"/api/classes/{id}/students", new { studentIds = students }, Ct);
            Assert.Equal(HttpStatusCode.OK, enroll.StatusCode);
        }

        return id;
    }

    private static async Task RegisterAsync(HttpClient student, string token)
    {
        using var response = await student.PutAsJsonAsync("/api/push/device", new { token }, Ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static async Task<Guid> StartAsync(HttpClient teacher, Guid classId)
    {
        using var start = await teacher.PostAsync($"/api/classes/{classId}/sessions", null, Ct);
        Assert.Equal(HttpStatusCode.Created, start.StatusCode);
        return (await BodyAsync(start)).GetProperty("id").GetGuid();
    }

    private List<string> TokensCalled(Guid sessionId) => [.. fx.Api.Push.Sent.Where(s => s.Call.SessionId == sessionId).Select(s => s.Token)];

    /// <summary>
    /// Calls go out in the background, in order. A later class with one reachable student therefore proves that the
    /// earlier class's calls have all been made, without waiting for a fixed time.
    /// </summary>
    private async Task<List<string>> CalledAsync(Guid sessionId)
    {
        using var teacher = await fx.ClientForAsync(await fx.CreateTeacherAsync());
        var marker = await fx.CreateActiveStudentAsync(teacher);
        using var phone = await fx.ClientForAsync(marker.Phone);
        await RegisterAsync(phone, NewToken());
        var markerSession = await StartAsync(teacher, await CreateClassAsync(teacher, marker.Id));
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (TokensCalled(markerSession).Count == 0)
        {
            Assert.True(DateTime.UtcNow < deadline, "The class call was not sent.");
            await Task.Delay(20, Ct);
        }

        return TokensCalled(sessionId);
    }

    [Fact]
    public async Task Start_calls_enrolled_students_once_with_only_the_class_title()
    {
        using var teacher = await fx.ClientForAsync(await fx.CreateTeacherAsync());
        var a = await fx.CreateActiveStudentAsync(teacher);
        var b = await fx.CreateActiveStudentAsync(teacher);
        var notEnrolled = await fx.CreateActiveStudentAsync(teacher);
        var removed = await fx.CreateActiveStudentAsync(teacher);
        var classId = await CreateClassAsync(teacher, a.Id, b.Id, removed.Id);
        (await teacher.DeleteAsync($"/api/classes/{classId}/students/{removed.Id}", Ct)).Dispose();
        var (tokenA, tokenB) = (NewToken(), NewToken());
        using var phoneA = await fx.ClientForAsync(a.Phone);
        using var phoneB = await fx.ClientForAsync(b.Phone);
        using var phoneC = await fx.ClientForAsync(notEnrolled.Phone);
        using var phoneD = await fx.ClientForAsync(removed.Phone);
        await RegisterAsync(phoneA, NewToken()); // An older token of the same phone is replaced.
        await RegisterAsync(phoneA, tokenA);
        await RegisterAsync(phoneB, tokenB);
        await RegisterAsync(phoneC, NewToken());
        await RegisterAsync(phoneD, NewToken());

        var session = await StartAsync(teacher, classId);
        using var again = await teacher.PostAsync($"/api/classes/{classId}/sessions", null, Ct); // Returns to the live class: no second call.
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);

        Assert.Equal(new[] { tokenA, tokenB }.Order(), (await CalledAsync(session)).Order());
        Assert.All(fx.Api.Push.Sent.Where(s => s.Call.SessionId == session), s => Assert.Equal("Hifz Group", s.Call.ClassTitle));

        using var join = await phoneA.PostAsync($"/api/sessions/{session}/join", null, Ct); // What "Join" on the call does.
        Assert.Equal(HttpStatusCode.OK, join.StatusCode);
    }

    [Fact]
    public async Task Phones_that_are_no_longer_signed_in_are_not_called()
    {
        using var teacher = await fx.ClientForAsync(await fx.CreateTeacherAsync());
        var signedOut = await fx.CreateActiveStudentAsync(teacher);
        var reset = await fx.CreateActiveStudentAsync(teacher);
        var deactivated = await fx.CreateActiveStudentAsync(teacher);
        var movedOn = await fx.CreateActiveStudentAsync(teacher);
        var classId = await CreateClassAsync(teacher, signedOut.Id, reset.Id, deactivated.Id, movedOn.Id);
        foreach (var s in new[] { signedOut, reset, deactivated, movedOn })
        {
            var login = await fx.LoginAsync(s.Phone);
            using var phone = fx.Client();
            phone.DefaultRequestHeaders.Authorization = new("Bearer", login.GetProperty("accessToken").GetString());
            await RegisterAsync(phone, NewToken());
            if (s == signedOut)
            {
                using var logout = await phone.PostAsJsonAsync("/api/auth/logout", new { refreshToken = login.GetProperty("refreshToken").GetString() }, Ct);
                Assert.True(logout.IsSuccessStatusCode);
            }
        }

        (await teacher.PostAsJsonAsync($"/api/students/{reset.Id}/reset-password", new { temporaryPassword = "fresh-temporary-77" }, Ct)).Dispose();
        (await teacher.PutAsJsonAsync($"/api/students/{deactivated.Id}/status", new { isActive = false }, Ct)).Dispose();
        await fx.LoginAsync(movedOn.Phone); // Another phone, which has not registered yet.

        Assert.Empty(await CalledAsync(await StartAsync(teacher, classId)));
    }

    [Fact]
    public async Task A_phone_used_by_another_student_is_called_only_for_them()
    {
        using var teacher = await fx.ClientForAsync(await fx.CreateTeacherAsync());
        var first = await fx.CreateActiveStudentAsync(teacher);
        var second = await fx.CreateActiveStudentAsync(teacher);
        var classOfFirst = await CreateClassAsync(teacher, first.Id);
        var token = NewToken();
        using var asFirst = await fx.ClientForAsync(first.Phone);
        await RegisterAsync(asFirst, token);
        using var asSecond = await fx.ClientForAsync(second.Phone);
        await RegisterAsync(asSecond, token);

        Assert.Empty(await CalledAsync(await StartAsync(teacher, classOfFirst)));
    }

    [Fact]
    public async Task A_token_firebase_no_longer_knows_is_forgotten()
    {
        using var teacher = await fx.ClientForAsync(await fx.CreateTeacherAsync());
        var student = await fx.CreateActiveStudentAsync(teacher);
        var token = NewToken();
        fx.Api.Push.Gone[token] = true;
        using var phone = await fx.ClientForAsync(student.Phone);
        await RegisterAsync(phone, token);

        Assert.Equal([token], await CalledAsync(await StartAsync(teacher, await CreateClassAsync(teacher, student.Id))));
        await fx.WithDbAsync(async db => Assert.False(await db.PushDevices.IgnoreQueryFilters().AnyAsync(d => d.Token == token, Ct)));
    }

    [Fact]
    public async Task Only_signed_in_people_can_register_a_phone_with_a_sensible_token()
    {
        using var teacher = await fx.ClientForAsync(await fx.CreateTeacherAsync());
        using var asTeacher = await teacher.PutAsJsonAsync("/api/push/device", new { token = NewToken() }, Ct);
        Assert.Equal(HttpStatusCode.NoContent, asTeacher.StatusCode); // For "please start the class" (FR-NTF-04).

        using var anonymous = fx.Client();
        using var asNobody = await anonymous.PutAsJsonAsync("/api/push/device", new { token = NewToken() }, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, asNobody.StatusCode);

        using var student = await fx.ClientForAsync((await fx.CreateActiveStudentAsync(teacher)).Phone);
        foreach (var bad in new[] { "", "short", new string('x', 1001) })
        {
            using var response = await student.PutAsJsonAsync("/api/push/device", new { token = bad }, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }
}
