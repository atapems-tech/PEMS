namespace PEMS.Application.DTOs;

public class DisciplineSummaryDto
{
    public int DisciplineId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public int DocumentsCount { get; set; }
    public int PendingDocumentsCount { get; set; }
    public int EquipmentCount { get; set; }
    public int VDRItemsCount { get; set; }
    public int OpenTasksCount { get; set; }
    public int OverdueTasksCount { get; set; }
}
