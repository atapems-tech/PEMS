using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Web.Functions.Supply;

/// <summary>One material requisition (MR) of the list.</summary>
public sealed record MaterialRequisitionRow(int MRId, string MRNumber, string Project, string Discipline, string Description, DateTime? RequiredDate, string Status, DateTime CreatedDate, int Quotations);

/// <summary>The head of one MR (one row).</summary>
/// <summary>CanCreatePo (SCRUM-940, baseline Details): the MR may feed a purchase order and the user may create one, so the page shows "Create PO".</summary>
public sealed record MaterialRequisitionDetailRow(int MRId, string MRNumber, string Project, string Discipline, string EquipmentTag, DateTime? RequiredDate, string Responsible, string Status, string Description, bool CanCreatePo = false);

/// <summary>One item line of an MR; InCatalogue tells whether the part number is registered.</summary>
public sealed record MaterialRequisitionItemRow(int MRItemId, string Description, string PartNumber, double Quantity, string Unit, bool InCatalogue);

/// <summary>One quotation (MRQ); the list of all quotations and the quotations of one MR share the row.</summary>
public sealed record MaterialRequisitionQuotationRow(int MRQId, string MRQNumber, int MRId, string MRNumber, string Vendor, DateTime? InquiryDate, decimal? QuotedAmount, string Currency, string Status, string Technical, string Commercial, string Approval, string Notes);

/// <summary>SCRUM-940: one letter related to an MR (the baseline "Related correspondence" table).</summary>
public sealed record MaterialRequisitionLetterRow(int Id, string Type, string Number, string Subject, DateTime Date, string Status);

/// <summary>A registered part found by the part-number lookup.</summary>
public sealed record MaterialRequisitionPartRow(string PartNumber, string Text, string Description, string Unit);

/// <summary>
/// SCRUM-1331 (W3-S): in the named-function home of the module supply: the operations of the area MaterialRequisition, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-726: what MaterialRequisitionController showed and did, as operations over IMaterialRequisitionService.
/// Contract: The material requisition (MR) and its quotations (MRQ) as operations (SCRUM-726): reads over IMaterialRequisitionService, the part lookup over the data source of the registered parts, the lookups of the form, and
/// the commands. The item lines are typed one per line as "description | part number | quantity | unit" (a row with only a registered part number keeps; the service takes the description from the part).
/// </summary>
public sealed class MaterialRequisitionFunctions(IMaterialRequisitionService service, PEMS.Web.Definitions.IDefinedReads reads, IPreProcurementService preProcurement, IPermissionService permissions, PEMSDbContext context, IPurchaseOrderApprovalService purchaseOrders, ILetterService letters)
{
    private const int ListLimit = 2000;

    [PEMS.Application.Common.PemsOperation("MaterialRequisition", "List", "MaterialRequisition.View")]
    public async Task<List<MaterialRequisitionRow>> ListAsync()
        => (await service.GetAllAsync(1, ListLimit)).Items.Select(m => new MaterialRequisitionRow(m.MRId, m.MRNumber, m.ProjectName, m.DisciplineName, m.Description, m.RequiredDate, m.Status, m.CreatedDate, m.QuotationsCount)).ToList();

    [PEMS.Application.Common.PemsOperation("MaterialRequisition", "Detail", "MaterialRequisition.View")]
    public async Task<List<MaterialRequisitionDetailRow>> DetailAsync(int id, List<string>? userRoles = null)
    {
        var m = await service.GetByIdAsync(id);
        if (m is null) return [];
        // SCRUM-940: as the baseline controller did, "Create PO" shows when this MR may feed a purchase order and the user may create one
        var canCreatePo = userRoles is not null && await permissions.HasPermissionAsync(userRoles, "PurchaseOrder", "Create")
            && (await purchaseOrders.GetRequisitionsForPoAsync()).Any(r => r.Id == id);
        return [new MaterialRequisitionDetailRow(m.MRId, m.MRNumber, m.ProjectName, m.DisciplineName, m.EquipmentTagNumber ?? "", m.RequiredDate, m.ResponsibleEngineerName ?? "", m.Status, m.Description, canCreatePo)];
    }

    [PEMS.Application.Common.PemsOperation("MaterialRequisition", "Items", "MaterialRequisition.View")]
    public async Task<List<MaterialRequisitionItemRow>> ItemsAsync(int id)
        => (await service.GetByIdAsync(id))?.Items.Select(i => new MaterialRequisitionItemRow(i.MRItemId, i.ItemDescription, i.PartNumber ?? "", i.Quantity, i.Unit ?? "", i.IsCatalogued)).ToList() ?? [];

    private static MaterialRequisitionQuotationRow Row(PEMS.Application.DTOs.MRQDto q)
        => new(q.MRQId, q.MRQNumber, q.MRId, q.MRNumber, q.VendorName, q.InquiryDate, q.QuotedAmount, q.Currency ?? "", q.QuotationStatus, q.TechnicalEvaluation, q.CommercialEvaluation, q.ApprovalStatus, q.Notes ?? "");

    [PEMS.Application.Common.PemsOperation("MaterialRequisition", "Quotations", "MaterialRequisition.View")]
    public async Task<List<MaterialRequisitionQuotationRow>> QuotationsAsync(int id) => (await service.GetByIdAsync(id))?.Quotations.Select(Row).ToList() ?? [];

    [PEMS.Application.Common.PemsOperation("MaterialRequisition", "Letters", "MaterialRequisition.View")]
    public async Task<List<MaterialRequisitionLetterRow>> LettersAsync(int id)
        => (await letters.GetRelatedToMRAsync(id)).Select(l => new MaterialRequisitionLetterRow(l.LetterId, l.LetterType, l.LetterNumber, l.Subject, l.LetterDate, l.Status)).ToList();

    [PEMS.Application.Common.PemsOperation("MaterialRequisition", "AllQuotations", "MaterialRequisition.View")]
    public async Task<List<MaterialRequisitionQuotationRow>> AllQuotationsAsync()
        => (await context.MaterialRequisitionQuotations.AsNoTracking().OrderByDescending(x => x.CreatedDate).ThenByDescending(x => x.MRQId).Take(ListLimit)
            .Select(q => new MaterialRequisitionQuotationRow(q.MRQId, q.MRQNumber, q.MRId, q.MR!.MRNumber, q.VendorName, q.InquiryDate, q.QuotedAmount, q.Currency ?? "", q.QuotationStatus, q.TechnicalEvaluation, q.CommercialEvaluation, q.ApprovalStatus, q.Notes ?? "")).ToListAsync());

    [PEMS.Application.Common.PemsOperation("MaterialRequisition", "PartLookup", "MaterialRequisition.Create")]
    public async Task<List<MaterialRequisitionPartRow>> PartLookupAsync(string? q = null)
        => (await reads.RowsAsync<RegisteredPart>(RegisteredPart.SearchSource, new { q }, 20)).Select(h => new MaterialRequisitionPartRow(h.PartNumber, string.IsNullOrWhiteSpace(h.Description) ? h.PartNumber : $"{h.PartNumber} — {h.Description}", h.Description ?? "", h.Unit ?? "")).ToList();

    [PEMS.Application.Common.PemsOperation("MaterialRequisition", "Create", "MaterialRequisition.Create")]
    public async Task<(bool Success, string? Error)> CreateAsync(string mrNumber, int projectId, int disciplineId, string? equipmentTagNumber, string description, DateTime? requiredDate, int? responsibleEngineerId, string? items)
    {
        var list = new List<(string desc, string? part, double qty, string? unit)>();
        foreach (var line in (items ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var cells = line.Split('|').Select(c => c.Trim()).ToArray();
            var desc = cells.Length > 0 ? cells[0] : "";
            var part = cells.Length > 1 && cells[1].Length > 0 ? cells[1] : null;
            if (desc.Length == 0 && part is null) continue;
            var qty = cells.Length > 2 && double.TryParse(cells[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : 1;
            list.Add((desc, part, qty, cells.Length > 3 && cells[3].Length > 0 ? cells[3] : null));
        }
        var (success, error, _) = await service.CreateAsync(mrNumber, projectId, disciplineId, equipmentTagNumber, description, requiredDate, responsibleEngineerId, null, list);
        return (success, error);
    }

    /// <summary>Changes the status; reaching Approved also needs the Approve permission, and an MR issued to procurement enters the procurement queue (SCRUM-471).</summary>
    [PEMS.Application.Common.PemsOperation("MaterialRequisition", "ChangeStatus", "MaterialRequisition.Edit")]
    public async Task<(bool Success, string? Error)> ChangeStatusAsync(List<string> userRoles, int mrId, string status, PreProcurementActor actor)
    {
        if (status == "Approved" && !await permissions.HasPermissionAsync(userRoles, "MaterialRequisition", "Approve")) return (false, "You do not have permission for this action.");
        var (success, error) = await service.ChangeStatusAsync(mrId, status);
        if (success && status == "Issued to Procurement") await preProcurement.RaiseMaterialRequisitionAsync(mrId, actor);
        return (success, error);
    }

    [PEMS.Application.Common.PemsOperation("MaterialRequisition", "AddQuotation", "MaterialRequisition.Edit")]
    public async Task<(bool Success, string? Error)> AddQuotationAsync(int mrId, string mrqNumber, string vendorName, DateTime? inquiryDate, decimal? quotedAmount, string? currency, string? notes)
    {
        var (success, error, _) = await service.AddQuotationAsync(mrId, mrqNumber, vendorName, inquiryDate, quotedAmount, currency, notes);
        return (success, error);
    }

    [PEMS.Application.Common.PemsOperation("MaterialRequisition", "UpdateQuotationEvaluation", "MaterialRequisition.Edit")]
    public async Task<(bool Success, string? Error)> UpdateQuotationEvaluationAsync(int mrqId, string technical, string commercial, string approval)
    {
        await service.UpdateQuotationEvaluationAsync(mrqId, technical, commercial, approval);
        return (true, null);
    }
}
