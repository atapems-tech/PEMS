namespace PEMS.Application.Interfaces;

public sealed record VdrLetterRow(int Id, string Type, string Number, string Subject, DateTime Date, string Status);

/// <summary>One discipline line of a review (used by the work-order review as well).</summary>
public class VdrReviewStatusItemDto
{
    public int DisciplineId { get; set; }
    public string DisciplineName { get; set; } = "";
    public string Status { get; set; } = "";
}
