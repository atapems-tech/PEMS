namespace PEMS.Domain.Entities;

public class AuditLog
{
    public int AuditLogId { get; set; }

    public string EntityName { get; set; } = string.Empty;

    public string EntityKeyValue { get; set; } = string.Empty;

    // Insert, Update, Delete
    public string Action { get; set; } = string.Empty;

    public string? ChangedFieldsSummary { get; set; }

    public int? UserId { get; set; }

    public string? UserName { get; set; }

    public DateTime Timestamp { get; set; } = DateTime.Now;

    public bool IsAIAssisted { get; set; } = false;
}
