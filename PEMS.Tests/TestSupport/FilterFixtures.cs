namespace PEMS.Tests.TestSupport;

/// <summary>
/// SCRUM-1250 (wave 2g): a parent with a list navigation, for the tests of the entity filters ("has no related rows"). They were a vendor document and its submissions of the platform; those
/// entities left the EF model (the models vdr.item and vdr.submission adopt their tables), the filter engine and its tests stay. Only the names and members the tests read.
/// </summary>
public class ParentRow
{
    public int DocumentId { get; set; }
    public string WorkflowStatus { get; set; } = "";
    public DateTime? PlannedFirstIssueDate { get; set; }
    public int VendorId { get; set; }
    public ICollection<ChildRow> Submissions { get; set; } = new List<ChildRow>();
}

public class ChildRow
{
    public int ChildRowId { get; set; }
    public int ParentRowId { get; set; }
    public string? ReviewCategory { get; set; }
    public string? VendorTransmittalNo { get; set; }
}
