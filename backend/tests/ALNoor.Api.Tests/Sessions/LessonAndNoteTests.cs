using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ALNoor.Api.Tests.Infrastructure;

namespace ALNoor.Api.Tests.Sessions;

/// <summary>Lesson progress, homework note and reciter highlight (owner request 2026-12-14).</summary>
public sealed class LessonAndNoteTests(DatabaseApiFixture fx) : IClassFixture<DatabaseApiFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<JsonElement> BodyAsync(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>(Ct);

    private sealed record Setup(HttpClient Teacher, Guid TeacherId, Guid ClassId, HttpClient Student, Guid StudentId, HttpClient Other, Guid OtherId) : IDisposable
    {
        public void Dispose()
        {
            Teacher.Dispose();
            Student.Dispose();
            Other.Dispose();
        }
    }

    /// <summary>A teacher with one class, an enrolled student and a second student (not enrolled).</summary>
    private async Task<Setup> SetupAsync()
    {
        var teacher = await fx.ClientForAsync(await fx.CreateTeacherAsync(name: "Ustadh Idris"));
        var teacherId = (await teacher.GetFromJsonAsync<JsonElement>("/api/auth/me", Ct)).GetProperty("id").GetGuid();
        using var create = await teacher.PostAsJsonAsync("/api/classes", new { title = "Hifz", timeZoneId = "Asia/Kolkata", defaultDurationMinutes = 60, schedule = Array.Empty<object>() }, Ct);
        var classId = (await BodyAsync(create)).GetProperty("id").GetGuid();
        var (studentId, studentPhone) = await fx.CreateActiveStudentAsync(teacher, "Zainab Ali");
        var (otherId, otherPhone) = await fx.CreateActiveStudentAsync(teacher, "Other Student");
        (await teacher.PostAsJsonAsync($"/api/classes/{classId}/students", new { studentIds = new[] { studentId } }, Ct)).Dispose();
        return new Setup(teacher, teacherId, classId, await fx.ClientForAsync(studentPhone), studentId, await fx.ClientForAsync(otherPhone), otherId);
    }

    [Fact]
    public async Task Teacher_sets_and_clears_the_next_lesson_and_students_see_it()
    {
        using var s = await SetupAsync();

        using var set = await s.Teacher.PutAsJsonAsync($"/api/classes/{s.ClassId}/next-lesson", new { text = "  Surah Al-Mulk, ayah 1-5  " }, Ct);
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        var seen = await s.Student.GetFromJsonAsync<JsonElement>("/api/classes", Ct);
        Assert.Equal("Surah Al-Mulk, ayah 1-5", seen[0].GetProperty("nextLesson").GetString());

        using var clear = await s.Teacher.PutAsJsonAsync($"/api/classes/{s.ClassId}/next-lesson", new { text = "" }, Ct);
        Assert.Equal(JsonValueKind.Null, (await BodyAsync(clear)).GetProperty("nextLesson").ValueKind);

        using var byStudent = await s.Student.PutAsJsonAsync($"/api/classes/{s.ClassId}/next-lesson", new { text = "x" }, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, byStudent.StatusCode);
        using var tooLong = await s.Teacher.PutAsJsonAsync($"/api/classes/{s.ClassId}/next-lesson", new { text = new string('a', 301) }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
    }

    [Fact]
    public async Task Lesson_notes_are_added_by_the_teacher_and_read_only_by_that_student()
    {
        using var s = await SetupAsync();
        var url = $"/api/students/{s.StudentId}/lessons";

        using var add = await s.Teacher.PostAsJsonAsync(url, new { surah = 67, ayahFrom = 1, ayahTo = 5, remarks = " Good tajweed " }, Ct);
        Assert.Equal(HttpStatusCode.Created, add.StatusCode);
        var note = await BodyAsync(add);
        Assert.Equal("Good tajweed", note.GetProperty("remarks").GetString());
        Assert.Equal("Ustadh Idris", note.GetProperty("teacherName").GetString());

        var mine = await s.Student.GetFromJsonAsync<JsonElement>(url, Ct);
        Assert.Equal(67, mine[0].GetProperty("surah").GetInt32());

        using var otherReads = await s.Other.GetAsync(url, Ct);
        Assert.Equal(HttpStatusCode.NotFound, otherReads.StatusCode);
        using var studentAdds = await s.Student.PostAsJsonAsync(url, new { surah = 1 }, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, studentAdds.StatusCode);
        using var studentDeletes = await s.Student.DeleteAsync($"{url}/{note.GetProperty("id").GetGuid()}", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, studentDeletes.StatusCode);

        using var delete = await s.Teacher.DeleteAsync($"{url}/{note.GetProperty("id").GetGuid()}", Ct);
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Equal(0, (await s.Student.GetFromJsonAsync<JsonElement>(url, Ct)).GetArrayLength());
    }

    [Fact]
    public async Task Lesson_notes_are_validated_and_other_teachers_cannot_reach_them()
    {
        using var s = await SetupAsync();
        var url = $"/api/students/{s.StudentId}/lessons";

        foreach (var bad in new object[]
        {
            new { surah = 0 }, new { surah = 115 }, new { surah = 2, ayahFrom = 10, ayahTo = 9 },
            new { surah = 2, ayahTo = 9 }, new { surah = 2, ayahFrom = 287 }, new { surah = 2, remarks = new string('a', 501) },
        })
        {
            using var response = await s.Teacher.PostAsJsonAsync(url, bad, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using var stranger = await fx.ClientForAsync(await fx.CreateTeacherAsync(name: "Another Teacher"));
        using var read = await stranger.GetAsync(url, Ct);
        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
        using var write = await stranger.PostAsJsonAsync(url, new { surah = 1 }, Ct);
        Assert.Equal(HttpStatusCode.NotFound, write.StatusCode);
    }

    [Fact]
    public async Task Teacher_highlights_one_student_at_a_time()
    {
        using var s = await SetupAsync();
        using var start = await s.Teacher.PostAsync($"/api/classes/{s.ClassId}/sessions", null, Ct);
        var sessionId = (await BodyAsync(start)).GetProperty("id").GetGuid();
        using var join = await s.Teacher.PostAsync($"/api/sessions/{sessionId}/join", null, Ct);
        var room = (await BodyAsync(join)).GetProperty("roomName").GetString()!;
        fx.Api.Rooms.AddParticipant(room, s.StudentId, "Zainab");
        fx.Api.Rooms.AddParticipant(room, s.OtherId, "Other");
        string? Spot(Guid id) => fx.Api.Rooms.Participants(room).Single(p => p.Identity == id.ToString()).Attributes.GetValueOrDefault("spotlight");
        string Url(Guid id) => $"/api/sessions/{sessionId}/participants/{id}/spotlight";

        using var first = await s.Teacher.PostAsJsonAsync(Url(s.StudentId), new { on = true }, Ct);
        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal("1", Spot(s.StudentId));

        (await s.Teacher.PostAsJsonAsync(Url(s.OtherId), new { on = true }, Ct)).Dispose();
        Assert.Null(Spot(s.StudentId));
        Assert.Equal("1", Spot(s.OtherId));

        (await s.Teacher.PostAsJsonAsync(Url(s.OtherId), new { on = false }, Ct)).Dispose();
        Assert.Null(Spot(s.OtherId));

        using var byStudent = await s.Student.PostAsJsonAsync(Url(s.StudentId), new { on = true }, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, byStudent.StatusCode);
        using var absent = await s.Teacher.PostAsJsonAsync(Url(Guid.NewGuid()), new { on = true }, Ct);
        Assert.Equal(HttpStatusCode.NotFound, absent.StatusCode);
    }
}
