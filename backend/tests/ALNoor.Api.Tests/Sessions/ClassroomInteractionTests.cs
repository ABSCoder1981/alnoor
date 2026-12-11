using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ALNoor.Api.Features.Sessions;
using ALNoor.Api.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace ALNoor.Api.Tests.Sessions;

/// <summary>Raise hand and comments in a live class (owner request 2026-12-11).</summary>
public sealed class ClassroomInteractionTests(DatabaseApiFixture fx) : IClassFixture<DatabaseApiFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<JsonElement> BodyAsync(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>(Ct);

    private sealed record Live(HttpClient Teacher, Guid TeacherId, Guid SessionId, string Room, HttpClient Student, Guid StudentId, HttpClient Outsider) : IDisposable
    {
        public void Dispose()
        {
            Teacher.Dispose();
            Student.Dispose();
            Outsider.Dispose();
        }
    }

    /// <summary>A live class with its teacher and one enrolled student in the room, plus a student of another class.</summary>
    private async Task<Live> LiveClassAsync()
    {
        var teacher = await fx.ClientForAsync(await fx.CreateTeacherAsync(name: "Ustadh Yusuf"));
        var teacherId = (await teacher.GetFromJsonAsync<JsonElement>("/api/auth/me", Ct)).GetProperty("id").GetGuid();
        using var create = await teacher.PostAsJsonAsync("/api/classes", new { title = "Tajweed", timeZoneId = "Asia/Kolkata", defaultDurationMinutes = 60, schedule = Array.Empty<object>() }, Ct);
        var classId = (await BodyAsync(create)).GetProperty("id").GetGuid();
        var (studentId, studentPhone) = await fx.CreateActiveStudentAsync(teacher, "Maryam Siddiqui");
        var (_, outsiderPhone) = await fx.CreateActiveStudentAsync(teacher, "Not Enrolled");
        (await teacher.PostAsJsonAsync($"/api/classes/{classId}/students", new { studentIds = new[] { studentId } }, Ct)).Dispose();

        using var start = await teacher.PostAsync($"/api/classes/{classId}/sessions", null, Ct);
        var sessionId = (await BodyAsync(start)).GetProperty("id").GetGuid();
        using var join = await teacher.PostAsync($"/api/sessions/{sessionId}/join", null, Ct);
        var room = (await BodyAsync(join)).GetProperty("roomName").GetString()!;
        fx.Api.Rooms.AddParticipant(room, teacherId, "Yusuf");
        fx.Api.Rooms.AddParticipant(room, studentId, "Maryam");
        return new Live(teacher, teacherId, sessionId, room, await fx.ClientForAsync(studentPhone), studentId, await fx.ClientForAsync(outsiderPhone));
    }

    [Fact]
    public async Task Members_post_and_read_comments_and_the_room_is_told()
    {
        using var l = await LiveClassAsync();

        using var posted = await l.Student.PostAsJsonAsync($"/api/sessions/{l.SessionId}/comments", new { text = "  Assalamu alaikum!  " }, Ct);
        Assert.Equal(HttpStatusCode.Created, posted.StatusCode);
        var comment = await BodyAsync(posted);
        Assert.Equal("Assalamu alaikum!", comment.GetProperty("text").GetString());
        Assert.Equal("Maryam", comment.GetProperty("name").GetString());
        Assert.Equal("Student", comment.GetProperty("role").GetString());
        Assert.Contains($"Data {l.Room} alnoor.comments", fx.Api.Rooms.Calls);

        using var reply = await l.Teacher.PostAsJsonAsync($"/api/sessions/{l.SessionId}/comments", new { text = "Wa alaikum assalam" }, Ct);
        Assert.Equal(HttpStatusCode.Created, reply.StatusCode);

        var list = await l.Student.GetFromJsonAsync<JsonElement>($"/api/sessions/{l.SessionId}/comments", Ct);
        Assert.Equal(["Assalamu alaikum!", "Wa alaikum assalam"], list.EnumerateArray().Select(c => c.GetProperty("text").GetString()));
    }

    [Fact]
    public async Task Comments_are_validated_and_only_for_members_of_a_live_class()
    {
        using var l = await LiveClassAsync();

        using var empty = await l.Student.PostAsJsonAsync($"/api/sessions/{l.SessionId}/comments", new { text = "   " }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        using var tooLong = await l.Student.PostAsJsonAsync($"/api/sessions/{l.SessionId}/comments", new { text = new string('a', 301) }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);

        // A student of another class: the session does not exist for them.
        using var outsider = await l.Outsider.PostAsJsonAsync($"/api/sessions/{l.SessionId}/comments", new { text = "hello" }, Ct);
        Assert.Equal(HttpStatusCode.NotFound, outsider.StatusCode);
        using var outsiderRead = await l.Outsider.GetAsync($"/api/sessions/{l.SessionId}/comments", Ct);
        Assert.Equal(HttpStatusCode.NotFound, outsiderRead.StatusCode);

        // Removed from the session: no more comments.
        (await l.Teacher.PostAsJsonAsync($"/api/sessions/{l.SessionId}/participants/{l.StudentId}/remove", new { }, Ct)).Dispose();
        using var removed = await l.Student.PostAsJsonAsync($"/api/sessions/{l.SessionId}/comments", new { text = "still here?" }, Ct);
        Assert.Equal("REMOVED_FROM_SESSION", (await BodyAsync(removed)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Comments_are_cleared_when_the_class_ends()
    {
        using var l = await LiveClassAsync();
        (await l.Student.PostAsJsonAsync($"/api/sessions/{l.SessionId}/comments", new { text = "one" }, Ct)).Dispose();

        (await l.Teacher.PostAsync($"/api/sessions/{l.SessionId}/end", null, Ct)).Dispose();

        using var read = await l.Teacher.GetAsync($"/api/sessions/{l.SessionId}/comments", Ct);
        Assert.Equal("SESSION_NOT_LIVE", (await BodyAsync(read)).GetProperty("code").GetString());
        using var post = await l.Student.PostAsJsonAsync($"/api/sessions/{l.SessionId}/comments", new { text = "two" }, Ct);
        Assert.Equal("SESSION_NOT_LIVE", (await BodyAsync(post)).GetProperty("code").GetString());
        Assert.Empty(fx.Api.Services.GetRequiredService<ClassroomComments>().List(l.SessionId));
    }

    [Fact]
    public async Task Student_raises_and_lowers_a_hand_and_the_teacher_can_lower_it()
    {
        using var l = await LiveClassAsync();
        string? Hand() => fx.Api.Rooms.Participants(l.Room).Single(p => p.Identity == l.StudentId.ToString()).Attributes.GetValueOrDefault("hand");

        using var raise = await l.Student.PostAsJsonAsync($"/api/sessions/{l.SessionId}/hand", new { raised = true }, Ct);
        Assert.Equal(HttpStatusCode.NoContent, raise.StatusCode);
        Assert.False(string.IsNullOrEmpty(Hand()));

        using var lower = await l.Student.PostAsJsonAsync($"/api/sessions/{l.SessionId}/hand", new { raised = false }, Ct);
        Assert.Equal(HttpStatusCode.NoContent, lower.StatusCode);
        Assert.Null(Hand());

        (await l.Student.PostAsJsonAsync($"/api/sessions/{l.SessionId}/hand", new { raised = true }, Ct)).Dispose();
        using var teacherLowers = await l.Teacher.PostAsync($"/api/sessions/{l.SessionId}/participants/{l.StudentId}/lower-hand", null, Ct);
        Assert.Equal(HttpStatusCode.NoContent, teacherLowers.StatusCode);
        Assert.Null(Hand());

        // Only the teacher lowers others' hands; teachers do not raise hands; outsiders cannot.
        using var studentLowers = await l.Student.PostAsync($"/api/sessions/{l.SessionId}/participants/{l.StudentId}/lower-hand", null, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, studentLowers.StatusCode);
        using var teacherRaises = await l.Teacher.PostAsJsonAsync($"/api/sessions/{l.SessionId}/hand", new { raised = true }, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, teacherRaises.StatusCode);
        using var outsider = await l.Outsider.PostAsJsonAsync($"/api/sessions/{l.SessionId}/hand", new { raised = true }, Ct);
        Assert.Equal(HttpStatusCode.NotFound, outsider.StatusCode);
    }

    [Fact]
    public async Task Raising_a_hand_needs_to_be_in_the_room()
    {
        using var l = await LiveClassAsync();
        await fx.Api.Rooms.RemoveParticipantAsync(l.Room, l.StudentId.ToString(), Ct);

        using var raise = await l.Student.PostAsJsonAsync($"/api/sessions/{l.SessionId}/hand", new { raised = true }, Ct);
        Assert.Equal("PARTICIPANT_NOT_IN_ROOM", (await BodyAsync(raise)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Comments_are_rate_limited_per_user()
    {
        using var l = await LiveClassAsync();
        await using var limited = new ApiFactory(fx.ConnectionString, overrides: new Dictionary<string, string?> { ["Sessions:CommentsPerMinute"] = "2" });
        using var client = limited.CreateClient();
        client.DefaultRequestHeaders.Authorization = l.Student.DefaultRequestHeaders.Authorization;

        (await client.PostAsJsonAsync($"/api/sessions/{l.SessionId}/comments", new { text = "1" }, Ct)).Dispose();
        (await client.PostAsJsonAsync($"/api/sessions/{l.SessionId}/comments", new { text = "2" }, Ct)).Dispose();
        using var third = await client.PostAsJsonAsync($"/api/sessions/{l.SessionId}/comments", new { text = "3" }, Ct);

        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
    }

    [Theory]
    [InlineData("  hi  ", "hi")]
    [InlineData("a\u0007b", "ab")]
    [InlineData("1\n2\n3\n4\n5\n6\n7", "1\n2\n3\n4\n5")]
    [InlineData("line\n\n\n", "line")]
    [InlineData(null, "")]
    public void Comment_text_is_cleaned(string? input, string expected) =>
        Assert.Equal(expected, ClassroomInteractionEndpoints.Clean(input));
}
