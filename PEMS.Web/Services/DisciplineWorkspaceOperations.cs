using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;

namespace PEMS.Web.Services;

/// <summary>SCRUM-682: the workspace DisciplineController showed, as read operations over IDisciplineWorkspaceService (the workspace is read per call; an unknown discipline gives no rows). B5 (SCRUM-1105): the tasks and their two writes are entity definitions over DisciplineTask now.</summary>
public sealed class DisciplineWorkspaceOperations(IDisciplineWorkspaceService service) : IDisciplineWorkspaceOperations
{
    public async Task<List<DisciplineWorkspaceSummaryRow>> SummaryAsync(int id, int? projectId = null)
        => await service.GetWorkspaceAsync(id, projectId) is { } w
            ? [new DisciplineWorkspaceSummaryRow($"{w.Summary.Code} - {w.Summary.Name}", w.Summary.DocumentsCount, w.Summary.PendingDocumentsCount, w.Summary.EquipmentCount, w.Summary.VDRItemsCount, w.Summary.OpenTasksCount, w.Summary.OverdueTasksCount)]
            : [];

    public async Task<List<DisciplineDocumentRow>> DocumentsAsync(int id, int? projectId = null)
        => (await service.GetWorkspaceAsync(id, projectId))?.Documents.Select(d => new DisciplineDocumentRow(d.DocumentId, d.DocumentNo, d.Title, d.Status)).ToList() ?? [];

    public async Task<List<DisciplineEquipmentRow>> EquipmentAsync(int id, int? projectId = null)
        => (await service.GetWorkspaceAsync(id, projectId))?.Equipment.Select(e => new DisciplineEquipmentRow(e.EquipmentId, e.TagNumber, e.Name)).ToList() ?? [];

    public async Task<List<DisciplineVdrRow>> VdrItemsAsync(int id, int? projectId = null)
        => (await service.GetWorkspaceAsync(id, projectId))?.VDRItems.Select(v => new DisciplineVdrRow(v.VDRItemId, v.DocumentNumber, v.VendorName, v.WorkflowStatus)).ToList() ?? [];

    public async Task<List<DisciplineMrRow>> MrsAsync(int id, int? projectId = null)
        => (await service.GetWorkspaceAsync(id, projectId))?.MRs.Select(m => new DisciplineMrRow(m.MRNumber, m.Status)).ToList() ?? [];
}
