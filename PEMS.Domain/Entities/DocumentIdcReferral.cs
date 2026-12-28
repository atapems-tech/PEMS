namespace PEMS.Domain.Entities;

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
