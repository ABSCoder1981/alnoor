using Microsoft.EntityFrameworkCore;

namespace ALNoor.Api.Shared.Data;

/// <summary>
/// Data retention (PRD M13): audit logs 12 months, received webhook records 30 days. Attendance is kept while the
/// account exists (deleting a student on request: the delete-student command). Run daily by the session monitor.
/// </summary>
public sealed partial class RetentionService(AlNoorDbContext db, TimeProvider time, ILogger<RetentionService> log)
{
    public static readonly TimeSpan AuditLogRetention = TimeSpan.FromDays(365);
    public static readonly TimeSpan WebhookEventRetention = TimeSpan.FromDays(30);

    public async Task<(int AuditLogs, int WebhookEvents)> CleanAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var auditCutoff = now - AuditLogRetention;
        var webhookCutoff = now - WebhookEventRetention;
        var audit = await db.AuditLogs.Where(a => a.CreatedAt < auditCutoff).ExecuteDeleteAsync(ct);
        var webhooks = await db.WebhookEvents.Where(w => w.ReceivedAt < webhookCutoff).ExecuteDeleteAsync(ct);
        if (audit + webhooks > 0)
        {
            Cleaned(log, audit, webhooks);
        }

        return (audit, webhooks);
    }

    [LoggerMessage(EventId = 6001, Level = LogLevel.Information, Message = "Retention: deleted {AuditLogs} old audit log entries and {WebhookEvents} old webhook records")]
    private static partial void Cleaned(ILogger logger, int auditLogs, int webhookEvents);
}
