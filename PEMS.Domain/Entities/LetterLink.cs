using System.ComponentModel.DataAnnotations;

namespace PEMS.Domain.Entities;

public class LetterLink
{
    public int LetterLinkId { get; set; }

    public int LetterId { get; set; }
    public Letter? Letter { get; set; }

    // EngineeringDocument, VdrItem, MaterialRequisition, Transmittal
    [Required, MaxLength(30)]
    public string LinkType { get; set; } = string.Empty;

    public int TargetId { get; set; }

    [MaxLength(100)]
    public string? TargetNumber { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.Now;
}
