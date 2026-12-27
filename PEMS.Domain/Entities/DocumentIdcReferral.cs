namespace PEMS.Domain.Entities;

/// <summary>One discipline asked to review a document. Found by its name: a changed copy of the model vdr.item may still keep its disciplines in this class
/// instead of in its table.</summary>
public class DocumentIdcReferral
{
    public int DocumentIdcReferralId { get; set; }
    public int DocumentId { get; set; }
    public int DisciplineId { get; set; }
    public Discipline? Discipline { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.Now;
    public int? CreatedById { get; set; }
    public string Status { get; set; } = "Pending";
    public string? Comment { get; set; }
    public int? RespondedById { get; set; }
    public DateTime? RespondedDate { get; set; }
}
