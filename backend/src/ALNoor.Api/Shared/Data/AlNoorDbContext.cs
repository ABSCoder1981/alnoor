using ALNoor.Api.Shared.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace ALNoor.Api.Shared.Data;

/// <summary>
/// Application database context. Users and Classes are filtered to the current tenant (PRD 15.4);
/// child tables get their tenant through the parent class.
/// </summary>
public sealed class AlNoorDbContext(DbContextOptions<AlNoorDbContext> options, TenantContext tenant) : DbContext(options)
{
    private Guid CurrentTenantId => tenant.TenantId;

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<User> Users => Set<User>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<PushDevice> PushDevices => Set<PushDevice>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<Class> Classes => Set<Class>();
    public DbSet<ClassSchedule> ClassSchedules => Set<ClassSchedule>();
    public DbSet<ClassStudent> ClassStudents => Set<ClassStudent>();
    public DbSet<ClassSession> ClassSessions => Set<ClassSession>();
    public DbSet<SessionParticipantBlock> SessionParticipantBlocks => Set<SessionParticipantBlock>();
    public DbSet<SessionReminder> SessionReminders => Set<SessionReminder>();
    public DbSet<TeacherCall> TeacherCalls => Set<TeacherCall>();
    public DbSet<AttendanceRecord> AttendanceRecords => Set<AttendanceRecord>();
    public DbSet<AttendanceSegment> AttendanceSegments => Set<AttendanceSegment>();
    public DbSet<WebhookEvent> WebhookEvents => Set<WebhookEvent>();
    public DbSet<UsageAlert> UsageAlerts => Set<UsageAlert>();
    public DbSet<LessonNote> LessonNotes => Set<LessonNote>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<Tenant>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100);
            e.HasData(new Tenant
            {
                Id = Tenant.DefaultId,
                Name = "ALNoor",
                IsActive = true,
                CreatedAt = new DateTimeOffset(2026, 11, 25, 0, 0, 0, TimeSpan.Zero),
            });
        });

        modelBuilder.Entity<User>(e =>
        {
            e.Property(x => x.FullName).HasMaxLength(100);
            e.Property(x => x.PhoneNumber).HasMaxLength(20);
            e.Property(x => x.PasswordHash).HasMaxLength(200);
            e.Property(x => x.Role).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Version).IsRowVersion();
            e.HasIndex(x => new { x.TenantId, x.PhoneNumber }).IsUnique();
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("CK_Users_Role", "\"Role\" IN ('Teacher','Student','Admin')"));
            e.HasQueryFilter(x => x.TenantId == CurrentTenantId);
        });

        modelBuilder.Entity<RefreshToken>(e =>
        {
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.Property(x => x.DeviceInfo).HasMaxLength(100);
            e.Property(x => x.Version).IsRowVersion();
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => x.UserId);
            e.HasIndex(x => x.FamilyId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            // Tokens belong to a user; filter through the user so tenant isolation also applies here.
            e.HasQueryFilter(x => Users.Any(u => u.Id == x.UserId));
        });

        modelBuilder.Entity<PushDevice>(e =>
        {
            e.Property(x => x.Token).HasMaxLength(PushDevice.MaxTokenLength);
            e.HasIndex(x => x.UserId).IsUnique();
            e.HasIndex(x => x.Token).IsUnique();
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => Users.Any(u => u.Id == x.UserId));
        });

        modelBuilder.Entity<AuditLog>(e =>
        {
            e.Property(x => x.Action).HasMaxLength(50);
            e.Property(x => x.EntityType).HasMaxLength(50);
            e.Property(x => x.Details).HasColumnType("jsonb");
            e.Property(x => x.IpAddress).HasMaxLength(45);
            e.HasIndex(x => new { x.TenantId, x.CreatedAt }).IsDescending(false, true);
            e.HasIndex(x => new { x.EntityType, x.EntityId });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ActorUserId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Class>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(100);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.NextLesson).HasMaxLength(300);
            e.Property(x => x.TimeZoneId).HasMaxLength(64);
            e.Property(x => x.Version).IsRowVersion();
            e.HasIndex(x => new { x.TeacherId, x.IsActive });
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Teacher).WithMany().HasForeignKey(x => x.TeacherId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CallerStudentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.HelperStudentId).OnDelete(DeleteBehavior.Restrict);
            // All FKs RESTRICT (PRD 15.3, no hard deletes); schedule rows are replaced explicitly on edit.
            e.HasMany(x => x.Schedule).WithOne().HasForeignKey(x => x.ClassId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Enrollments).WithOne(x => x.Class).HasForeignKey(x => x.ClassId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("CK_Classes_DefaultDuration", "\"DefaultDurationMinutes\" BETWEEN 10 AND 180"));
            e.HasQueryFilter(x => x.TenantId == CurrentTenantId);
        });

        modelBuilder.Entity<LessonNote>(e =>
        {
            e.Property(x => x.Remarks).HasMaxLength(500);
            // A student's notes, newest first.
            e.HasIndex(x => new { x.StudentId, x.CreatedAt }).IsDescending(false, true);
            e.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.TeacherId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("CK_LessonNotes_Surah", "\"Surah\" BETWEEN 1 AND 114");
                t.HasCheckConstraint("CK_LessonNotes_Ayah", "(\"AyahFrom\" IS NULL AND \"AyahTo\" IS NULL) OR (\"AyahFrom\" BETWEEN 1 AND 286 AND (\"AyahTo\" IS NULL OR \"AyahTo\" BETWEEN \"AyahFrom\" AND 286))");
            });
            e.HasQueryFilter(x => x.TenantId == CurrentTenantId);
        });

        modelBuilder.Entity<ClassSchedule>(e =>
        {
            e.HasIndex(x => x.ClassId);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("CK_ClassSchedules_DayOfWeek", "\"DayOfWeek\" BETWEEN 0 AND 6");
                t.HasCheckConstraint("CK_ClassSchedules_Duration", "\"DurationMinutes\" BETWEEN 10 AND 180");
            });
            e.HasQueryFilter(x => Classes.Any(c => c.Id == x.ClassId));
        });

        modelBuilder.Entity<ClassStudent>(e =>
        {
            e.Property(x => x.EnrollmentStatus).HasConversion<string>().HasMaxLength(10);
            e.HasIndex(x => new { x.ClassId, x.StudentId }).IsUnique();
            e.HasIndex(x => new { x.StudentId, x.EnrollmentStatus });
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("CK_ClassStudents_Status", "\"EnrollmentStatus\" IN ('Active','Removed')"));
            e.HasQueryFilter(x => Classes.Any(c => c.Id == x.ClassId));
        });

        modelBuilder.Entity<ClassSession>(e =>
        {
            e.Property(x => x.RoomName).HasMaxLength(64);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.EndReason).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Version).IsRowVersion();
            e.HasIndex(x => x.RoomName).IsUnique();
            // One live session per class (PRD 15.3, FR-SES-02), enforced by the database.
            e.HasIndex(x => x.ClassId).IsUnique().HasFilter("\"Status\" = 'Live'").HasDatabaseName("IX_ClassSessions_ClassId_Live");
            e.HasIndex(x => new { x.ClassId, x.StartedAt }).IsDescending(false, true);
            e.HasOne(x => x.Class).WithMany().HasForeignKey(x => x.ClassId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.StartedByUserId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("CK_ClassSessions_Status", "\"Status\" IN ('Live','Ended')");
                t.HasCheckConstraint("CK_ClassSessions_EndReason", "\"EndReason\" IS NULL OR \"EndReason\" IN ('Teacher','Timeout','System')");
            });
            e.HasQueryFilter(x => Classes.Any(c => c.Id == x.ClassId));
        });

        modelBuilder.Entity<SessionParticipantBlock>(e =>
        {
            e.Property(x => x.Reason).HasMaxLength(200);
            e.HasIndex(x => new { x.SessionId, x.UserId }).IsUnique();
            e.HasOne<ClassSession>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.BlockedByUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => ClassSessions.Any(s => s.Id == x.SessionId));
        });

        modelBuilder.Entity<SessionReminder>(e =>
        {
            e.HasIndex(x => new { x.SessionId, x.StudentId });
            e.HasOne<ClassSession>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.RungBy).WithMany().HasForeignKey(x => x.RungByUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => ClassSessions.Any(s => s.Id == x.SessionId));
        });

        modelBuilder.Entity<TeacherCall>(e =>
        {
            e.HasIndex(x => new { x.ClassId, x.CreatedAt });
            e.HasOne<Class>().WithMany().HasForeignKey(x => x.ClassId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => Classes.Any(c => c.Id == x.ClassId));
        });

        modelBuilder.Entity<AttendanceRecord>(e =>
        {
            e.ToTable("Attendance", t => t.HasCheckConstraint("CK_Attendance_Status", "\"Status\" IN ('Present','Absent')"));
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(10);
            // One record per student per session (FR-ATT-03); history lookups by student.
            e.HasIndex(x => new { x.SessionId, x.StudentId }).IsUnique();
            e.HasIndex(x => new { x.StudentId, x.SessionId });
            e.HasOne(x => x.Session).WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Segments).WithOne().HasForeignKey(x => x.AttendanceId).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(x => ClassSessions.Any(s => s.Id == x.SessionId));
        });

        modelBuilder.Entity<AttendanceSegment>(e =>
        {
            e.Property(x => x.ParticipantSid).HasMaxLength(64);
            e.Property(x => x.CloseReason).HasMaxLength(20);
            e.HasIndex(x => new { x.AttendanceId, x.ParticipantSid }).IsUnique();
            // Find open segments fast (PRD 15.3).
            e.HasIndex(x => x.AttendanceId).HasFilter("\"LeftAt\" IS NULL").HasDatabaseName("IX_AttendanceSegments_Open");
            e.HasQueryFilter(x => AttendanceRecords.Any(a => a.Id == x.AttendanceId));
        });

        // System tables (no tenant): webhooks arrive without a user, usage is per LiveKit project.
        modelBuilder.Entity<WebhookEvent>(e =>
        {
            e.Property(x => x.EventId).HasMaxLength(64);
            e.Property(x => x.EventType).HasMaxLength(40);
            e.Property(x => x.RoomName).HasMaxLength(64);
            e.Property(x => x.ParticipantIdentity).HasMaxLength(64);
            e.Property(x => x.Payload).HasColumnType("jsonb");
            e.HasIndex(x => x.EventId).IsUnique();
            e.HasIndex(x => new { x.RoomName, x.EventCreatedAt });
        });

        modelBuilder.Entity<UsageAlert>(e =>
        {
            e.HasIndex(x => new { x.Month, x.ThresholdPercent }).IsUnique();
            e.ToTable(t => t.HasCheckConstraint("CK_UsageAlerts_Threshold", "\"ThresholdPercent\" BETWEEN 1 AND 100"));
        });
    }
}
