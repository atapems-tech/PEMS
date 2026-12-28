using System.ComponentModel.DataAnnotations;

namespace PEMS.Domain.Entities;

/// <summary>A signed package (feed, install or update) that was run on this installation, with its hash. A feed whose hash is already recorded as succeeded
/// is not applied again (a refeed changes nothing); the rows are also the history of the migrator center. Every change is in the audit log through the
/// context's SaveChanges.</summary>
public class AppliedPackage
{
    public int AppliedPackageId { get; set; }

    [MaxLength(64)]
    public string PackageHash { get; set; } = string.Empty;

    [MaxLength(20)]
    public string Kind { get; set; } = string.Empty;

    [MaxLength(40)]
    public string? Version { get; set; }

    public bool Succeeded { get; set; }

    [MaxLength(1000)]
    public string? Summary { get; set; }

    [MaxLength(260)]
    public string? BackupPoint { get; set; }

    [MaxLength(200)]
    public string? AppliedBy { get; set; }

    public DateTime AppliedAtUtc { get; set; } = DateTime.UtcNow;
}
