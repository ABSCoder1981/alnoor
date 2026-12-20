namespace ALNoor.Api.Shared.Data;

// Entities for PRD section 15 (Phase 3 subset). Conventions (15.1): UUIDv7 keys generated in the app,
// UTC timestamptz ending in "At", enums stored as varchar with check constraints, soft delete via IsActive,
// optimistic concurrency (PostgreSQL xmin) on editable rows.

public enum UserRole
{
    Teacher,
    Student,
    Admin,
}

public enum EnrollmentStatus
{
    Active,
    Removed,
}

/// <summary>A school/organisation. V1 has exactly one row (PRD 15.4).</summary>
public sealed class Tenant
{
    /// <summary>The single V1 tenant, created by the initial migration.</summary>
    public static readonly Guid DefaultId = new("0193a3f0-0000-7000-8000-000000000001");

    public Guid Id { get; set; }
    public required string Name { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class User
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid TenantId { get; set; }
    public required string FullName { get; set; }

    /// <summary>E.164, unique per tenant (PRD M1).</summary>
    public required string PhoneNumber { get; set; }

    public required string PasswordHash { get; set; }
    public UserRole Role { get; set; }
    public bool IsActive { get; set; } = true;
    public bool MustChangePassword { get; set; }
    public int FailedLoginCount { get; set; }
    /// <summary>After repeated wrong passwords, no sign-in attempt is checked before this time (a short wait, not a lock).</summary>
    public DateTimeOffset? LockoutEndAt { get; set; }
    public DateTimeOffset? LastLoginAt { get; set; }

    /// <summary>
    /// Students only (PRD FR-AUTH-13): the refresh-token family of their newest sign-in. Access tokens carry it as
    /// "sfid"; a token from any other family is rejected with SIGNED_IN_ELSEWHERE. Null for teachers (many devices).
    /// </summary>
    public Guid? ActiveSessionFamilyId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedByUserId { get; set; }

    /// <summary>Optimistic concurrency token (PostgreSQL xmin).</summary>
    public uint Version { get; set; }
}

public sealed class RefreshToken
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid UserId { get; set; }

    /// <summary>SHA-256 of the raw token (base64url). The raw token is never stored (PRD 15.5).</summary>
    public required string TokenHash { get; set; }

    /// <summary>All tokens produced by rotating one login share a family; reuse revokes the family.</summary>
    public Guid FamilyId { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>
    /// False when a web user signed in with "Keep me signed in" unticked: a browser-session cookie and a short
    /// lifetime. Rotation keeps the choice of the original sign-in.
    /// </summary>
    public bool IsPersistent { get; set; } = true;

    public DateTimeOffset? RevokedAt { get; set; }
    public Guid? ReplacedByTokenId { get; set; }
    public string? DeviceInfo { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public uint Version { get; set; }
}

/// <summary>
/// Where a student's phone can be called when a class starts (PRD FR-NTF-02): its Firebase token and the sign-in
/// (refresh-token family) it was registered with. Only used while that sign-in is valid.
/// </summary>
public sealed class PushDevice
{
    public const int MaxTokenLength = 1000;

    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid UserId { get; set; }
    public required string Token { get; set; }
    public Guid SessionFamilyId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class AuditLog
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid TenantId { get; set; }
    public Guid? ActorUserId { get; set; }
    public required string Action { get; set; }
    public string? EntityType { get; set; }
    public Guid? EntityId { get; set; }

    /// <summary>JSON details. Never passwords, tokens or full phone numbers of unknown callers.</summary>
    public string? Details { get; set; }

    public string? IpAddress { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class Class
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid TenantId { get; set; }
    public Guid TeacherId { get; set; }
    public User? Teacher { get; set; }
    public required string Title { get; set; }
    public string? Description { get; set; }

    /// <summary>Homework note shown on the class card, e.g. "Next lesson: …" (owner request 2026-12-14).</summary>
    public string? NextLesson { get; set; }

    /// <summary>The one student who may ring the teacher to start the class (PRD FR-NTF-04).</summary>
    public Guid? CallerStudentId { get; set; }

    /// <summary>Not used any more (class helper, removed 2026-12-20). Kept so the previous server version can be put back; drop it in a later release.</summary>
    public Guid? HelperStudentId { get; set; }

    /// <summary>IANA time zone id, e.g. Asia/Kolkata (PRD M5).</summary>
    public required string TimeZoneId { get; set; }

    public int DefaultDurationMinutes { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public uint Version { get; set; }

    public List<ClassSchedule> Schedule { get; set; } = [];
    public List<ClassStudent> Enrollments { get; set; } = [];
}

/// <summary>
/// A teacher's note on a student's Quran lesson (owner request 2026-12-14): surah, optional ayah range and remarks.
/// The student sees their own notes.
/// </summary>
public sealed class LessonNote
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid TenantId { get; set; }
    public Guid StudentId { get; set; }
    public Guid TeacherId { get; set; }

    /// <summary>1–114.</summary>
    public short Surah { get; set; }

    public short? AyahFrom { get; set; }
    public short? AyahTo { get; set; }
    public string? Remarks { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>One weekly slot, in the class's time zone. Used only to show upcoming times (PRD C2).</summary>
public sealed class ClassSchedule
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid ClassId { get; set; }

    /// <summary>0 = Sunday … 6 = Saturday (System.DayOfWeek numbering).</summary>
    public short DayOfWeek { get; set; }

    public TimeOnly StartTimeLocal { get; set; }
    public int DurationMinutes { get; set; }
}

public sealed class ClassStudent
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid ClassId { get; set; }
    public Class? Class { get; set; }
    public Guid StudentId { get; set; }
    public User? Student { get; set; }
    public EnrollmentStatus EnrollmentStatus { get; set; } = EnrollmentStatus.Active;
    public DateTimeOffset EnrolledAt { get; set; }
    public DateTimeOffset? RemovedAt { get; set; }
}

public enum SessionStatus
{
    Live,
    Ended,
}

public enum SessionEndReason
{
    Teacher,
    Timeout,
    System,
}

/// <summary>One live occurrence of a class (PRD C2: created when the teacher taps Start).</summary>
public sealed class ClassSession
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid ClassId { get; set; }
    public Class? Class { get; set; }

    /// <summary>Random LiveKit room name, e.g. s_9f2c…; never contains personal data (PRD 21.1).</summary>
    public required string RoomName { get; set; }

    public SessionStatus Status { get; set; } = SessionStatus.Live;
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public Guid StartedByUserId { get; set; }
    public SessionEndReason? EndReason { get; set; }

    /// <summary>Last time the session monitor saw the teacher in the room; used for automatic end (FR-SES-04).</summary>
    public DateTimeOffset? TeacherLastSeenAt { get; set; }
    public uint Version { get; set; }
}

/// <summary>One reminder call to a student's phone in a live class (PRD FR-NTF-03): limits how often, and shows the teacher who rang.</summary>
public sealed class SessionReminder
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid SessionId { get; set; }
    public Guid StudentId { get; set; }
    public User? Student { get; set; }
    public Guid RungByUserId { get; set; }
    public User? RungBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>One ring of the teacher's phone, "please start the class" (PRD FR-NTF-04): limits how often.</summary>
public sealed class TeacherCall
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid ClassId { get; set; }
    public Guid StudentId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>A participant removed by the teacher cannot rejoin that session (PRD M9 / Q7).</summary>
public sealed class SessionParticipantBlock
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid SessionId { get; set; }
    public Guid UserId { get; set; }
    public Guid BlockedByUserId { get; set; }
    public string? Reason { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public enum AttendanceStatus
{
    Present,
    Absent,
}

/// <summary>
/// One record per (session, enrolled student) (PRD 19.1, FR-ATT-03): created on the first join, or for absentees when
/// the session ends. Totals are recalculated from the segments whenever they change.
/// </summary>
public sealed class AttendanceRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid SessionId { get; set; }
    public ClassSession? Session { get; set; }
    public Guid StudentId { get; set; }
    public User? Student { get; set; }
    public DateTimeOffset? FirstJoinedAt { get; set; }
    public DateTimeOffset? LastLeftAt { get; set; }
    public int DurationSeconds { get; set; }
    public int ConnectionCount { get; set; }
    public AttendanceStatus Status { get; set; } = AttendanceStatus.Absent;
    public List<AttendanceSegment> Segments { get; set; } = [];
}

/// <summary>
/// One LiveKit connection (join → leave) of a student, keyed by LiveKit's participant SID so that events arriving
/// twice or out of order update the same row (PRD 19.2). JoinedAt is null while only the leave event has arrived.
/// </summary>
public sealed class AttendanceSegment
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AttendanceId { get; set; }
    public required string ParticipantSid { get; set; }
    public DateTimeOffset? JoinedAt { get; set; }
    public DateTimeOffset? LeftAt { get; set; }

    /// <summary>Left, Aborted or SessionEnded.</summary>
    public string? CloseReason { get; set; }
}

/// <summary>
/// A received LiveKit webhook (PRD 14.6). The unique EventId makes processing idempotent. Payload keeps only the
/// fields we use: the raw body also carries room secrets (e.g. the TURN password) and is never stored.
/// </summary>
public sealed class WebhookEvent
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string EventId { get; set; }
    public required string EventType { get; set; }
    public string? RoomName { get; set; }
    public string? ParticipantIdentity { get; set; }
    public DateTimeOffset EventCreatedAt { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public DateTimeOffset? ProcessedAt { get; set; }
    public required string Payload { get; set; }
}

/// <summary>A LiveKit usage alert that was raised for a month (PRD 14.8: 60/80/95 %), so each is raised once.</summary>
public sealed class UsageAlert
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>First day of the (UTC) month; LiveKit allowances reset on the 1st.</summary>
    public DateOnly Month { get; set; }

    public int ThresholdPercent { get; set; }
    public int UsedMinutes { get; set; }
    public int AllowanceMinutes { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
