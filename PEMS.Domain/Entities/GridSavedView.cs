using System.ComponentModel.DataAnnotations;

namespace PEMS.Domain.Entities;

public class GridSavedView
{
    public int GridSavedViewId { get; set; }

    [MaxLength(100)]
    public string ViewsKey { get; set; } = string.Empty;

    [MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(10)]
    public string ScopeKind { get; set; } = "user";

    [MaxLength(256)]
    public string ScopeKey { get; set; } = string.Empty;

    public string StateJson { get; set; } = "{}";

    [MaxLength(200)]
    public string? CreatedBy { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
}
