using System.Collections.Concurrent;
using ALNoor.Api.Features.LiveKit;
using ALNoor.Api.Shared.Data;
using ALNoor.Api.Shared.Security;
using ALNoor.Api.Shared.Web;
using Microsoft.EntityFrameworkCore;

namespace ALNoor.Api.Features.Sessions;

public sealed record CommentDto(Guid Id, Guid UserId, string Name, UserRole Role, string Text, DateTimeOffset SentAt);

public sealed record PostCommentRequest(string? Text);

public sealed record HandRequest(bool Raised);

public sealed record SpotlightRequest(bool On);

/// <summary>
/// Comments of live classes, kept in memory only while the class is live (owner decision 2026-12-11: not saved).
/// Cleared when the class ends; a server restart also clears them. At most <see cref="MaxPerSession"/> per class.
/// </summary>
public sealed class ClassroomComments
{
    public const int MaxPerSession = 100;

    private readonly ConcurrentDictionary<Guid, List<CommentDto>> _bySession = new();

    public IReadOnlyList<CommentDto> List(Guid sessionId)
    {
        if (!_bySession.TryGetValue(sessionId, out var list))
        {
            return [];
        }

        lock (list)
        {
            return [.. list];
        }
    }

    public void Add(Guid sessionId, CommentDto comment)
    {
        var list = _bySession.GetOrAdd(sessionId, _ => []);
        lock (list)
        {
            list.Add(comment);
            if (list.Count > MaxPerSession)
            {
                list.RemoveRange(0, list.Count - MaxPerSession);
            }
        }
    }

    public void Clear(Guid sessionId) => _bySession.TryRemove(sessionId, out _);
}

/// <summary>
/// Raise hand and comments in a live class (owner request 2026-12-11). Clients still cannot send data themselves
/// (tokens keep canPublishData and canUpdateOwnMetadata off): they ask the API, which checks the request and then
/// tells the room. A raised hand is a participant attribute ("hand"), so people who join later see it too.
/// </summary>
internal static class ClassroomInteractionEndpoints
{
    public const string CommentRateLimitPolicy = "session-comment";
    public const int MaxCommentLength = 300;
    public const string HandAttribute = "hand";
    public const string SpotlightAttribute = "spotlight";

    public static IEndpointRouteBuilder MapClassroomInteractionEndpoints(this IEndpointRouteBuilder app)
    {
        var sessions = app.MapGroup("/api/sessions/{id:guid}").WithTags("Sessions");
        sessions.MapGet("/comments", ListCommentsAsync).RequireAppUser(UserRole.Teacher, UserRole.Student);
        sessions.MapPost("/comments", PostCommentAsync).RequireAppUser(UserRole.Teacher, UserRole.Student).RequireRateLimiting(CommentRateLimitPolicy);
        sessions.MapPost("/hand", HandAsync).RequireAppUser(UserRole.Student);
        sessions.MapPost("/participants/{userId:guid}/lower-hand", LowerHandAsync).RequireAppUser(UserRole.Teacher);
        sessions.MapPost("/participants/{userId:guid}/spotlight", SpotlightAsync).RequireAppUser(UserRole.Teacher);
        return app;
    }

    private static async Task<IResult> ListCommentsAsync(Guid id, AlNoorDbContext db, CurrentUser current, ClassroomComments comments, CancellationToken ct)
    {
        var access = await LiveMemberAsync(db, current.User, id, ct);
        return access.Problem ?? TypedResults.Ok(comments.List(id));
    }

    private static async Task<IResult> PostCommentAsync(
        Guid id, PostCommentRequest request, AlNoorDbContext db, CurrentUser current, ClassroomComments comments,
        ILiveKitRoomService rooms, TimeProvider time, CancellationToken ct)
    {
        var text = Clean(request.Text);
        if (text.Length == 0)
        {
            return Problems.Validation("text", "Write a comment first.");
        }

        if (text.Length > MaxCommentLength)
        {
            return Problems.Validation("text", $"A comment can be at most {MaxCommentLength} characters.");
        }

        var access = await LiveMemberAsync(db, current.User, id, ct);
        if (access.Problem is not null)
        {
            return access.Problem;
        }

        var user = current.User;
        var comment = new CommentDto(Guid.NewGuid(), user.Id, SessionEndpoints.FirstName(user.FullName), user.Role, text, time.GetUtcNow());
        comments.Add(id, comment);
        try
        {
            await rooms.SendDataAsync(access.RoomName!, LiveKitRoomService.CommentTopic, comment, ct);
        }
        catch (LiveKitUnavailableException)
        {
            // Saved: the others see it when they next load the comments (the apps reload them on reconnect).
        }

        return TypedResults.Created($"/api/sessions/{id}/comments/{comment.Id}", comment);
    }

    private static async Task<IResult> HandAsync(Guid id, HandRequest request, AlNoorDbContext db, CurrentUser current, ILiveKitRoomService rooms, TimeProvider time, CancellationToken ct)
    {
        var access = await LiveMemberAsync(db, current.User, id, ct);
        if (access.Problem is not null)
        {
            return access.Problem;
        }

        return await SetHandAsync(rooms, access.RoomName!, current.Id, request.Raised ? time.GetUtcNow().ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty, ct);
    }

    private static async Task<IResult> LowerHandAsync(Guid id, Guid userId, AlNoorDbContext db, CurrentUser current, ILiveKitRoomService rooms, CancellationToken ct)
    {
        var session = await db.ClassSessions.SingleOrDefaultAsync(s => s.Id == id && s.Class!.TeacherId == current.Id, ct);
        if (session is null)
        {
            return Problems.NotFound();
        }

        if (session.Status != SessionStatus.Live)
        {
            return Problems.Conflict("SESSION_NOT_LIVE", "This class is not live right now.");
        }

        return await SetHandAsync(rooms, session.RoomName, userId, string.Empty, ct);
    }

    /// <summary>
    /// The teacher shows one student large for everyone (owner request 2026-12-14). Only one at a time: the attribute is
    /// removed from anyone else, so people who join later see the same.
    /// </summary>
    private static async Task<IResult> SpotlightAsync(
        Guid id, Guid userId, SpotlightRequest request, AlNoorDbContext db, CurrentUser current, ILiveKitRoomService rooms, CancellationToken ct)
    {
        var session = await db.ClassSessions.SingleOrDefaultAsync(s => s.Id == id && s.Class!.TeacherId == current.Id, ct);
        if (session is null)
        {
            return Problems.NotFound();
        }

        if (session.Status != SessionStatus.Live)
        {
            return Problems.Conflict("SESSION_NOT_LIVE", "This class is not live right now.");
        }

        try
        {
            var identity = userId.ToString();
            var inRoom = await rooms.ListParticipantsAsync(session.RoomName, ct);
            if (request.On && !inRoom.Any(p => p.Identity == identity))
            {
                return Problems.Create(StatusCodes.Status404NotFound, "PARTICIPANT_NOT_IN_ROOM", "This person is not in the class.");
            }

            foreach (var other in inRoom.Where(p => p.Identity != identity && p.Attributes.ContainsKey(SpotlightAttribute)))
            {
                await rooms.UpdateAttributesAsync(session.RoomName, other.Identity, new Dictionary<string, string> { [SpotlightAttribute] = string.Empty }, ct);
            }

            await rooms.UpdateAttributesAsync(session.RoomName, identity, new Dictionary<string, string> { [SpotlightAttribute] = request.On ? "1" : string.Empty }, ct);
        }
        catch (LiveKitUnavailableException)
        {
            return Problems.Create(StatusCodes.Status502BadGateway, "RTC_UNAVAILABLE", "The live classroom service is not available. Try again in a moment.");
        }

        return TypedResults.NoContent();
    }

    private static async Task<IResult> SetHandAsync(ILiveKitRoomService rooms, string room, Guid userId, string value, CancellationToken ct)
    {
        try
        {
            var identity = userId.ToString();
            if (!(await rooms.ListParticipantsAsync(room, ct)).Any(p => p.Identity == identity))
            {
                return Problems.Create(StatusCodes.Status404NotFound, "PARTICIPANT_NOT_IN_ROOM", "This person is not in the class.");
            }

            // An empty value removes the attribute (LiveKit UpdateParticipant).
            await rooms.UpdateAttributesAsync(room, identity, new Dictionary<string, string> { [HandAttribute] = value }, ct);
        }
        catch (LiveKitUnavailableException)
        {
            return Problems.Create(StatusCodes.Status502BadGateway, "RTC_UNAVAILABLE", "The live classroom service is not available. Try again in a moment.");
        }

        return TypedResults.NoContent();
    }

    /// <summary>Same rules as joining: the class's teacher, or an enrolled student not removed from this live session.</summary>
    private static async Task<(IResult? Problem, string? RoomName)> LiveMemberAsync(AlNoorDbContext db, User user, Guid id, CancellationToken ct)
    {
        var row = await db.ClassSessions.Where(s => s.Id == id).Select(s => new { s.ClassId, s.Status, s.RoomName, s.Class!.TeacherId }).SingleOrDefaultAsync(ct);
        if (row is null)
        {
            return (Problems.NotFound(), null);
        }

        if (row.TeacherId != user.Id)
        {
            var enrolled = user.Role == UserRole.Student && await db.ClassStudents.AnyAsync(
                e => e.ClassId == row.ClassId && e.StudentId == user.Id && e.EnrollmentStatus == EnrollmentStatus.Active, ct);
            if (!enrolled)
            {
                return (Problems.NotFound(), null);
            }

            if (await db.SessionParticipantBlocks.AnyAsync(b => b.SessionId == id && b.UserId == user.Id, ct))
            {
                return (Problems.Forbidden("REMOVED_FROM_SESSION", "The teacher removed you from this class. You can join the next one."), null);
            }
        }

        return row.Status == SessionStatus.Live
            ? (null, row.RoomName)
            : (Problems.Conflict("SESSION_NOT_LIVE", "This class is not live right now."), null);
    }

    /// <summary>Trimmed, control characters (other than new lines) removed, at most 5 lines.</summary>
    internal static string Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var chars = text.Where(c => c == '\n' || !char.IsControl(c)).ToArray();
        var lines = new string(chars).Split('\n').Select(l => l.TrimEnd()).ToList();
        while (lines.Count > 0 && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return string.Join('\n', lines.Take(5)).Trim();
    }
}
