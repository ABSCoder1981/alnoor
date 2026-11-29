namespace ALNoor.Api.Features.Sessions;

/// <summary>Structured, source-generated log messages for sessions (ids only; no personal data).</summary>
internal static partial class SessionLog
{
    [LoggerMessage(EventId = 4001, Level = LogLevel.Warning, Message = "Could not create LiveKit room for class {ClassId}")]
    public static partial void RoomCreateFailed(ILogger logger, Exception exception, Guid classId);

    [LoggerMessage(EventId = 4002, Level = LogLevel.Warning, Message = "Session {SessionId} ended but the LiveKit room could not be deleted")]
    public static partial void RoomDeleteFailed(ILogger logger, Exception exception, Guid sessionId);

    [LoggerMessage(EventId = 4003, Level = LogLevel.Warning, Message = "Could not remove user {UserId} from live room {Room}")]
    public static partial void RemoveFromRoomFailed(ILogger logger, Exception exception, Guid userId, string room);

    [LoggerMessage(EventId = 4004, Level = LogLevel.Warning, Message = "Could not list the room of session {SessionId} before ending it; attendance uses webhooks only")]
    public static partial void ListBeforeEndFailed(ILogger logger, Exception exception, Guid sessionId);

    [LoggerMessage(EventId = 4005, Level = LogLevel.Information, Message = "Session {SessionId} ended automatically: teacher absent for {Minutes} minutes")]
    public static partial void AutoEnded(ILogger logger, Guid sessionId, int minutes);

    [LoggerMessage(EventId = 4006, Level = LogLevel.Warning, Message = "Session monitor could not check session {SessionId}")]
    public static partial void MonitorCheckFailed(ILogger logger, Exception exception, Guid sessionId);

    [LoggerMessage(EventId = 4007, Level = LogLevel.Error, Message = "Session monitor run failed")]
    public static partial void MonitorRunFailed(ILogger logger, Exception exception);
}
