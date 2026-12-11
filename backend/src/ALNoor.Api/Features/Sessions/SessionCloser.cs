using ALNoor.Api.Features.Attendance;
using ALNoor.Api.Features.LiveKit;
using ALNoor.Api.Shared.Audit;
using ALNoor.Api.Shared.Data;
using Microsoft.EntityFrameworkCore;

namespace ALNoor.Api.Features.Sessions;

/// <summary>
/// Ends a session: by the teacher (FR-SES-03) or automatically (FR-SES-04). Lists the room first so attendance can
/// add connections whose webhooks were missed, then marks the session ended, finalizes attendance in the same
/// transaction, and finally closes the LiveKit room (which disconnects everyone).
/// </summary>
public sealed class SessionCloser(
    AlNoorDbContext db, ILiveKitRoomService rooms, AttendanceRecorder attendance, AuditLogger audit, TimeProvider time, ClassroomComments comments,
    ILogger<SessionCloser> log)
{
    /// <returns>The session as stored afterwards (already ended by someone else is fine: ending is idempotent).</returns>
    public async Task<ClassSession> EndAsync(Guid sessionId, SessionEndReason reason, Guid? actorUserId, CancellationToken ct)
    {
        // Retry when the row changed underneath us (e.g. the monitor noted the teacher's presence at that moment).
        for (var attempt = 1; ; attempt++)
        {
            db.ChangeTracker.Clear();
            var row = await db.ClassSessions.IgnoreQueryFilters()
                .Where(s => s.Id == sessionId)
                .Select(s => new { Session = s, s.Class!.TeacherId })
                .SingleAsync(ct);
            var session = row.Session;
            if (session.Status == SessionStatus.Ended)
            {
                return session;
            }

            IReadOnlyList<LiveKitParticipant>? inRoom = null;
            try
            {
                inRoom = await rooms.ListParticipantsAsync(session.RoomName, ct);
            }
            catch (LiveKitUnavailableException ex)
            {
                SessionLog.ListBeforeEndFailed(log, ex, sessionId); // Attendance then relies on webhooks only.
            }

            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            session.Status = SessionStatus.Ended;
            session.EndedAt = time.GetUtcNow();
            session.EndReason = reason;
            audit.Add(AuditActions.SessionEnded, actorUserId, nameof(ClassSession), session.Id, new { reason = reason.ToString() });
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException) when (attempt < 3)
            {
                await transaction.RollbackAsync(ct);
                continue;
            }

            await attendance.FinalizeAsync(session, row.TeacherId, inRoom, ct);
            await transaction.CommitAsync(ct);
            comments.Clear(session.Id); // Comments are not kept after the class (owner decision 2026-12-11).

            try
            {
                await rooms.DeleteRoomAsync(session.RoomName, ct);
            }
            catch (LiveKitUnavailableException ex)
            {
                // Nobody can get a new token for an ended session; LiveKit closes the empty room on its own.
                SessionLog.RoomDeleteFailed(log, ex, sessionId);
            }

            return session;
        }
    }
}
