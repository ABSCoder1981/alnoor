using System.ComponentModel.DataAnnotations;
using ALNoor.Api.Features.Students;
using ALNoor.Api.Shared.Audit;
using ALNoor.Api.Shared.Data;
using ALNoor.Api.Shared.Security;
using ALNoor.Api.Shared.Web;
using Microsoft.EntityFrameworkCore;

namespace ALNoor.Api.Features.Lessons;

public sealed record SaveLessonNoteRequest(
    [property: Range(1, 114)] int Surah,
    [property: Range(1, 286)] int? AyahFrom,
    [property: Range(1, 286)] int? AyahTo,
    [property: StringLength(500)] string? Remarks);

public sealed record LessonNoteDto(Guid Id, int Surah, int? AyahFrom, int? AyahTo, string? Remarks, string TeacherName, DateTimeOffset CreatedAt);

/// <summary>
/// Lesson progress (owner request 2026-12-14): the teacher notes surah, ayah and remarks for a student; the student
/// reads their own notes. A teacher sees and adds notes only for their own students.
/// </summary>
internal static class LessonEndpoints
{
    public const int MaxListed = 100;

    public static IEndpointRouteBuilder MapLessonEndpoints(this IEndpointRouteBuilder app)
    {
        var lessons = app.MapGroup("/api/students/{studentId:guid}/lessons").WithTags("Lessons");
        lessons.MapGet("/", ListAsync).RequireAppUser(UserRole.Teacher, UserRole.Student);
        lessons.MapPost("/", AddAsync).RequireAppUser(UserRole.Teacher);
        lessons.MapDelete("/{noteId:guid}", DeleteAsync).RequireAppUser(UserRole.Teacher);
        return app;
    }

    private static async Task<bool> MayAccessAsync(AlNoorDbContext db, User user, Guid studentId, CancellationToken ct) =>
        user.Role == UserRole.Student
            ? user.Id == studentId
            : await StudentEndpoints.VisibleStudents(db, user.Id).AnyAsync(s => s.Id == studentId, ct);

    private static async Task<IResult> ListAsync(Guid studentId, AlNoorDbContext db, CurrentUser current, CancellationToken ct)
    {
        if (!await MayAccessAsync(db, current.User, studentId, ct))
        {
            return Problems.NotFound();
        }

        var notes = await db.LessonNotes
            .Where(n => n.StudentId == studentId)
            .OrderByDescending(n => n.CreatedAt)
            .Take(MaxListed)
            .Join(db.Users, n => n.TeacherId, u => u.Id, (n, u) => new LessonNoteDto(n.Id, n.Surah, n.AyahFrom, n.AyahTo, n.Remarks, u.FullName, n.CreatedAt))
            .ToListAsync(ct);
        return TypedResults.Ok(notes.OrderByDescending(n => n.CreatedAt).ToList());
    }

    private static async Task<IResult> AddAsync(
        Guid studentId, SaveLessonNoteRequest request, AlNoorDbContext db, CurrentUser current, AuditLogger audit, TimeProvider time, CancellationToken ct)
    {
        if (!await MayAccessAsync(db, current.User, studentId, ct))
        {
            return Problems.NotFound();
        }

        if (request.AyahTo is not null && (request.AyahFrom is null || request.AyahTo < request.AyahFrom))
        {
            return Problems.Validation("ayahTo", "The last ayah must be the same as or after the first ayah.");
        }

        var remarks = request.Remarks?.Trim();
        var note = new LessonNote
        {
            TenantId = current.User.TenantId,
            StudentId = studentId,
            TeacherId = current.Id,
            Surah = (short)request.Surah,
            AyahFrom = (short?)request.AyahFrom,
            AyahTo = (short?)request.AyahTo,
            Remarks = string.IsNullOrEmpty(remarks) ? null : remarks,
            CreatedAt = time.GetUtcNow(),
        };
        db.LessonNotes.Add(note);
        audit.Add(AuditActions.LessonNoteAdded, current.Id, nameof(LessonNote), note.Id, new { studentId });
        await db.SaveChangesAsync(ct);

        return TypedResults.Created(
            $"/api/students/{studentId}/lessons/{note.Id}",
            new LessonNoteDto(note.Id, note.Surah, note.AyahFrom, note.AyahTo, note.Remarks, current.User.FullName, note.CreatedAt));
    }

    private static async Task<IResult> DeleteAsync(
        Guid studentId, Guid noteId, AlNoorDbContext db, CurrentUser current, AuditLogger audit, CancellationToken ct)
    {
        // Only the teacher who wrote a note can delete it.
        var note = await db.LessonNotes.SingleOrDefaultAsync(n => n.Id == noteId && n.StudentId == studentId && n.TeacherId == current.Id, ct);
        if (note is null)
        {
            return Problems.NotFound();
        }

        db.LessonNotes.Remove(note);
        audit.Add(AuditActions.LessonNoteDeleted, current.Id, nameof(LessonNote), note.Id, new { studentId });
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }
}
