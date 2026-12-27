using System.ComponentModel.DataAnnotations;

namespace PEMS.Domain.Entities;

public class DatabaseUpdateRun
{
    public int DatabaseUpdateRunId { get; set; }

    public DateTime StartedAtUtc { get; set; }

    public DateTime CompletedAtUtc { get; set; }

    [MaxLength(20)]
    public string Trigger { get; set; } = string.Empty;

    [MaxLength(20)]
    public string Mode { get; set; } = string.Empty;

    [MaxLength(150)]
    public string? FromMigration { get; set; }

    [MaxLength(150)]
    public string? ToMigration { get; set; }

    public int MigrationsApplied { get; set; }

    public bool Succeeded { get; set; }

    [MaxLength(2000)]
    public string? Error { get; set; }

    [MaxLength(256)]
    public string? PerformedBy { get; set; }

    [MaxLength(500)]
    public string? BackupFile { get; set; }
}
