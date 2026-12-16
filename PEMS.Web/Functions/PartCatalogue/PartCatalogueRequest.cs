using System.Globalization;
using Microsoft.Extensions.Localization;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Web.Areas.Warehouse.Models;
using PEMS.Web.Helpers;
using PEMS.Web.Resources;

namespace PEMS.Web.Functions.PartCatalogue;

public sealed record PcRequestRow(int Id, string RequestNumber, string RequestType, string Status, string CurrentStep, bool Urgent, string Section, string TechnicalClassCode, string TechnicalClassDescription, string Requester, string AssignedPartNumber, DateTime CreatedDate, DateTime? SubmittedDate);

public sealed record PcRequestSummaryRow(int Total, int Draft, int InApproval, int Returned, int Completed, int Cancelled, int Urgent, int AwaitingMe);

/// <summary>The head and the part information of one request (reference fields as their labels) with what the user may do now.</summary>
public sealed record PcRequestHeadRow(int Id, string RequestNumber, string RequestType, string Status, bool Urgent, string Requester, string AssignedPartNumber, bool IsCritical, bool IsCapital, DateTime CreatedDate, DateTime? SubmittedDate, DateTime? CompletedDate,
    string Section, string TechnicalClass, string TechnicalClassDefinition, string AssetType, string CommodityGroup1, string CommodityGroup2, string ProductFamily, string Unit, string Manufacturer, bool IsNewManufacturer, string ManufacturerPartNumber,
    string Supplier, string SupplierPartNumber, string Price, string TypeDesignation, string SparePartSerialNo, string EquipmentSerialNo, string ManufacturerDrawingNo, string DocumentNo,
    string PlanningMethod, string MinimumStock, string MaxConsumptionRate, string FirstPurchaseQuantity, bool PrimaryIssuedRequired, string IssuedQty, string StockGrade, DateTime? WantedReceiptDate, string StorageVolume,
    bool IsRd, string ExistingPartNumber, string ChangesMatchInventory, string FreeFormatText, string ActiveStep, bool CanEdit, bool CanApprove, bool CanReturn, bool CanCancel, bool RequiresPartNumber, bool IsAdminOverride, bool IsOrganizationBlocked,
    string OrganizationBlockReason, bool CanRetryRouting)
{
    /// <summary>SCRUM-947: the baseline "Your action" panel showed when the user could approve, return, or cancel a request in approval.</summary>
    public bool CanAct => CanApprove || CanReturn || (CanCancel && Status == "InApproval");
    /// <summary>SCRUM-947: the baseline note box showed while the request was a draft, returned or in approval.</summary>
    public bool CanAddNote => Status is "InApproval" or "Draft" or "Returned";
}

public sealed record PcRequestAttributeRow(string Name, string Value);
public sealed record PcRequestStepRow(int Order, string StepKey, string Kind, string Status, string SkipReason, string AssignedTo, DateTime? DecidedDate);
public sealed record PcRequestApprovalRow(DateTime ActionDate, string StepKey, string Action, string Actor, string Comment, string ToStatus);
public sealed record PcRequestNoteRow(DateTime CreatedDate, string Author, string StepKey, string Text);
public sealed record PcRequestEquipmentRow(int Id, string Text, decimal InstalledQuantity);
public sealed record PcRequestAttachmentRow(int Id, string FileName, string Kind, long FileSize, string UploadedBy, DateTime UploadedDate);

public sealed record PcPrintRow(int Id, string RequestNumber, string AddBox, string ChangeBox, string PartNumber, string TechnicalClass, string Material, string Attributes, string EquipmentSerial, string SparePartSerial, string EquipmentDocNo, string ManufacturerName, string ManufacturerPartNo, string ManufacturerDwgNo, string SupplierName, string SupplierPartNo, string RelatedTags, string Unit, string CommodityGroup1, string ProductFamily, string MinStock, string MaxConsumption, string InstalledQuantity, string WantedReceiptDate, string StorageVolume, string StockGrade, string Critical, string OriginatorName, string OriginatorDate, string OriginatorTel, string SpareSpecialistName, string SpareSpecialistDate, string SpareSpecialistTel, string MaintPlanningName, string MaintPlanningDate, string MaintPlanningTel, string PartCataloguerName, string PartCataloguerDate, string PartCataloguerTel, string InventoryControllerName, string InventoryControllerDate, string InventoryControllerTel);

/// <summary>
/// SCRUM-1336 (W4-S): in the named-function home of the module part-catalogue: the operations of the area PartCatalogueRequest, moved without change (same model, action, permission, parameters and texts).
/// Was: SCRUM-662: the list, the details, the workflow commands and the files of PartCatalogueRequestController, as operations over IPartCatalogueService (the same calls; the service keeps every rule).
/// Contract: The Part Catalogue requests (SCRUM-662) as operations: the list with its counts, the details (head, attributes, route, history, notes, equipment, attachments), the workflow commands of the details page (a new draft, approve, return, cancel, register the part number, retry the routing, add a note) and the files (an attachment, the INWH-PLA-FO-001 workbook and PDF). The same IPartCatalogueService calls as the old controller; the service checks the rule of every step again. The users need an employee record, as before. The edit page (the long form) stays on the controller until a form can be loaded from an operation.
/// </summary>
public sealed class PartCatalogueRequestFunctions(IPartCatalogueService service, IRoleModuleActionService actions, IStringLocalizer<SharedResource> localizer)
{
    private static readonly string[] AnyAction = ["View", "Create", "Review", "Approve", "Admin"];
    private const string FftName = "FREE FORMAT TEXT";

    private async Task<PcActor> ActorAsync(List<string> roles, int? employeeId, int? userId, string[]? allowed = null)
    {
        if (employeeId is not int emp) throw new InvalidOperationException(localizer["Pc_Err_NoEmployee"].Value);
        foreach (var a in allowed ?? AnyAction) if (await actions.HasActionAsync(roles, "PartCatalogue", a)) return new PcActor(emp, userId, roles);
        throw new UnauthorizedAccessException();
    }

    private (bool Success, string? Error) Back(PcResult r) => r.Success ? (true, null) : (false, string.Join(" | ", PcMessages.FormatAll(localizer, r.Errors)));

    private async Task<PartCatalogueDetailsDto?> DetailsAsync(List<string> roles, int? employeeId, int? userId, int id) => await service.GetDetailsAsync(id, await ActorAsync(roles, employeeId, userId));

    [PEMS.Application.Common.PemsOperation("PartCatalogueRequest", "List")]
    public async Task<List<PcRequestRow>> ListAsync(List<string> userRoles, int? employeeId, int? userId, string? search = null, string? status = null, string? requestType = null, bool? urgent = null, int? sectionId = null, DateTime? fromDate = null, DateTime? toDate = null, string? view = null)
    {
        var actor = await ActorAsync(userRoles, employeeId, userId);
        var filter = new PartCatalogueListFilter { Search = search, Status = status, RequestType = requestType, Urgent = urgent, SectionId = sectionId, FromDate = fromDate, ToDate = toDate, View = view is "mine" or "awaiting" ? view : "all", Page = 1, PageSize = 500 };
        var page = await service.ListAsync(filter, actor);
        return page.Items.Select(i => new PcRequestRow(i.Id, i.RequestNumber ?? "", i.RequestType, i.Status, i.CurrentStepKey ?? "", i.Urgent, i.SectionCode ?? "", i.TechnicalClassCode ?? "", i.TechnicalClassDescription ?? "", i.RequesterName ?? "", i.AssignedPartNumber ?? "", i.CreatedDate, i.SubmittedDate)).ToList();
    }

    [PEMS.Application.Common.PemsOperation("PartCatalogueRequest", "Summary")]
    public async Task<List<PcRequestSummaryRow>> SummaryAsync(List<string> userRoles, int? employeeId, int? userId)
    {
        var s = await service.GetSummaryAsync(await ActorAsync(userRoles, employeeId, userId));
        return [new PcRequestSummaryRow(s.Total, s.Draft, s.InApproval, s.Returned, s.Completed, s.Cancelled, s.Urgent, s.AwaitingMe)];
    }

    [PEMS.Application.Common.PemsOperation("PartCatalogueRequest", "Head")]
    public async Task<List<PcRequestHeadRow>> HeadAsync(List<string> userRoles, int? employeeId, int? userId, int id)
    {
        var d = await DetailsAsync(userRoles, employeeId, userId, id);
        if (d is null) return [];
        var f = d.Form; var a = d.Actions;
        string Label(string key) => d.Labels.TryGetValue(key, out var v) ? v : "";
        string N(decimal? v) => v?.ToString("0.####", CultureInfo.InvariantCulture) ?? "";
        var fft = f.Attributes.FirstOrDefault(x => string.Equals(x.Name, FftName, StringComparison.OrdinalIgnoreCase))?.Value?.Trim() ?? "";
        // the long definition of the technical class only helps while the draft is filled in
        var definition = d.Status == "Draft" ? d.TechnicalClassLongDescription ?? "" : "";
        var price = f.PartPrice.HasValue ? f.PartPrice.Value.ToString("N2", CultureInfo.InvariantCulture) + " " + Label("CurrencyId") : "";
        return [new PcRequestHeadRow(d.Id, d.RequestNumber ?? "", d.RequestType, d.Status, f.Urgent, d.RequesterName ?? "", d.AssignedPartNumber ?? "", d.IsCritical, d.IsCapital, d.CreatedDate, d.SubmittedDate, d.CompletedDate,
            Label("SectionId"), Label("TechnicalClassId"), definition, f.AssetType, Label("CommodityGroup1Id"), Label("CommodityGroup2Id"), Label("ProductFamilyId"), Label("UnitOfMeasureId"), Label("ManufacturerId"), f.IsNewManufacturer, f.ManufacturerPartNumber ?? "",
            Label("SupplierId"), f.SupplierPartNumber ?? "", price, Label("TypeDesignationId"), f.SparePartSerialNo ?? "", f.EquipmentSerialNo ?? "", f.ManufacturerDrawingNo ?? "", f.DocumentNo ?? "",
            Label("PlanningMethodId"), N(f.MinimumStock), N(f.MaxConsumptionRate), N(f.FirstPurchaseQuantity), f.PrimaryIssuedRequired, N(f.IssuedQty), Label("StockGradeId"), f.WantedReceiptDate, f.StorageVolume ?? "",
            f.IsRd, f.ExistingPartNumber ?? "", f.ChangesMatchInventory?.ToString() ?? "", fft, a.ActiveStepKey ?? "", a.CanEdit, a.CanApprove, a.CanReturn, a.CanCancel, a.RequiresPartNumber, a.IsAdminOverride, a.IsOrganizationBlocked, a.OrganizationBlockReason ?? "", a.CanRetryRouting)];
    }

    [PEMS.Application.Common.PemsOperation("PartCatalogueRequest", "Attributes")]
    public async Task<List<PcRequestAttributeRow>> AttributesAsync(List<string> userRoles, int? employeeId, int? userId, int id)
        => (await DetailsAsync(userRoles, employeeId, userId, id))?.Form.Attributes.Select(x => new PcRequestAttributeRow(x.Name, x.Value ?? "")).ToList() ?? [];

    [PEMS.Application.Common.PemsOperation("PartCatalogueRequest", "Steps")]
    public async Task<List<PcRequestStepRow>> StepsAsync(List<string> userRoles, int? employeeId, int? userId, int id)
        => (await DetailsAsync(userRoles, employeeId, userId, id))?.Steps.Select(s => new PcRequestStepRow(s.Order, s.StepKey, s.Kind, s.Status, s.SkipReason ?? "", s.AssignedName ?? "", s.DecidedDate)).ToList() ?? [];

    [PEMS.Application.Common.PemsOperation("PartCatalogueRequest", "Approvals")]
    public async Task<List<PcRequestApprovalRow>> ApprovalsAsync(List<string> userRoles, int? employeeId, int? userId, int id)
        => (await DetailsAsync(userRoles, employeeId, userId, id))?.Approvals.Select(a => new PcRequestApprovalRow(a.ActionDate, a.StepKey ?? "", a.Action, a.ActorName ?? "", a.Comment ?? "", a.ToStatus ?? "")).ToList() ?? [];

    [PEMS.Application.Common.PemsOperation("PartCatalogueRequest", "Notes")]
    public async Task<List<PcRequestNoteRow>> NotesAsync(List<string> userRoles, int? employeeId, int? userId, int id)
        => (await DetailsAsync(userRoles, employeeId, userId, id))?.Notes.Select(n => new PcRequestNoteRow(n.CreatedDate, n.AuthorName ?? "", n.StepKey ?? "", n.Text)).ToList() ?? [];

    [PEMS.Application.Common.PemsOperation("PartCatalogueRequest", "Equipment")]
    public async Task<List<PcRequestEquipmentRow>> EquipmentAsync(List<string> userRoles, int? employeeId, int? userId, int id)
        => (await DetailsAsync(userRoles, employeeId, userId, id))?.Equipment.Select(e => new PcRequestEquipmentRow(e.Id, e.Text, e.InstalledQuantity)).ToList() ?? [];

    [PEMS.Application.Common.PemsOperation("PartCatalogueRequest", "Attachments")]
    public async Task<List<PcRequestAttachmentRow>> AttachmentsAsync(List<string> userRoles, int? employeeId, int? userId, int id)
        => (await DetailsAsync(userRoles, employeeId, userId, id))?.Attachments.Select(a => new PcRequestAttachmentRow(a.Id, a.FileName, a.Kind, a.FileSize, a.UploadedBy ?? "", a.UploadedDate)).ToList() ?? [];

    /// <summary>A new draft of type Add or Change.</summary>
    [PEMS.Application.Common.PemsOperation("PartCatalogueRequest", "NewDraft")]
    public async Task<(bool Success, string? Error)> NewDraftAsync(List<string> userRoles, int? employeeId, int? userId, string requestType)
    {
        var actor = await ActorAsync(userRoles, employeeId, userId, ["Create"]);
        await service.CreateDraftAsync(requestType, actor);
        return (true, null);
    }

    // the version is read now (the page does not carry it): a stale page is not refused, the same gap as the other operation pages
    private async Task<byte[]?> VersionAsync(int id, PcActor actor) => (await service.GetDetailsAsync(id, actor))?.RowVersion;

    /// <summary>action: Approve, Return or Cancel (Approve on the registration step takes the part number).</summary>
    [PEMS.Application.Common.PemsOperation("PartCatalogueRequest", "Execute")]
    public async Task<(bool Success, string? Error)> ExecuteAsync(List<string> userRoles, int? employeeId, int? userId, int id, string action, string? comment = null, string? partNumber = null)
    {
        var actor = await ActorAsync(userRoles, employeeId, userId, AnyAction);
        return Back(await service.ExecuteAsync(id, action, comment, partNumber, await VersionAsync(id, actor), actor));
    }

    [PEMS.Application.Common.PemsOperation("PartCatalogueRequest", "RetryRouting")]
    public async Task<(bool Success, string? Error)> RetryRoutingAsync(List<string> userRoles, int? employeeId, int? userId, int id)
    {
        var actor = await ActorAsync(userRoles, employeeId, userId);
        return Back(await service.RetryRoutingAsync(id, await VersionAsync(id, actor), actor));
    }

    [PEMS.Application.Common.PemsOperation("PartCatalogueRequest", "AddNote")]
    public async Task<(bool Success, string? Error)> AddNoteAsync(List<string> userRoles, int? employeeId, int? userId, int id, string text)
        => Back(await service.AddNoteAsync(id, text, await ActorAsync(userRoles, employeeId, userId)));

    private static PcFileResult Missing() => new(false, "NotFound", [], "", "application/octet-stream");

    [PEMS.Application.Common.PemsOperation("PartCatalogueRequest", "Attachment")]
    public async Task<PcFileResult> AttachmentAsync(List<string> userRoles, int? employeeId, int? userId, int id, int attachmentId)
    {
        var file = await service.OpenAttachmentAsync(id, attachmentId, await ActorAsync(userRoles, employeeId, userId));
        if (file is null) return Missing();
        await using var stream = file.Value.Stream;
        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory);
        return new PcFileResult(true, null, memory.ToArray(), file.Value.FileName, file.Value.ContentType);
    }

    [PEMS.Application.Common.PemsOperation("PartCatalogueRequest", "ExportXlsx")]
    public async Task<PcFileResult> ExportXlsxAsync(List<string> userRoles, int? employeeId, int? userId, int id)
    {
        var model = await service.GetPrintModelAsync(id, await ActorAsync(userRoles, employeeId, userId));
        if (model is null) return Missing();
        var name = string.IsNullOrWhiteSpace(model.RequestNumber) ? $"PCR-{id}" : model.RequestNumber;
        return new PcFileResult(true, null, PartCataloguePrintExport.BuildXlsx(model), name + ".xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
    }


    private static string Or(string? s, string fallback) => string.IsNullOrWhiteSpace(s) ? fallback : s.Trim();

    /// <summary>SCRUM-839: the data of the print of a request (the model of the printed form, every value already its final text with N/A where empty); the layout of the PDF is the definition pc-request-pdf.</summary>
    [PEMS.Application.Common.PemsOperation("PartCatalogueRequest", "PrintRecord")]
    public async Task<List<PcPrintRow>> PrintRecordAsync(List<string> userRoles, int? employeeId, int? userId, int id)
    {
        var m = await service.GetPrintModelAsync(id, await ActorAsync(userRoles, employeeId, userId));
        if (m is null) return [];
        PrintSignature? Sig(string role) => m.Signatures.FirstOrDefault(x => x.Role == role);
        return [new PcPrintRow(id, m.RequestNumber ?? "", m.IsChange ? "\u2610 ADD" : "\u2612 ADD", m.IsChange ? "\u2612 CHANGE" : "\u2610 CHANGE", m.PartNumber, m.TechnicalClassName, Or(m.Material, "N/A"), Or(m.Attributes, "N/A"), Or(m.EquipmentSerial, "N/A"), Or(m.SparePartSerial, "N/A"), Or(m.EquipmentDocNo, "N/A"), Or(m.ManufacturerName, "N/A"), Or(m.ManufacturerPartNo, "N/A"), Or(m.ManufacturerDwgNo, "N/A"), Or(m.SupplierName, "N/A"), Or(m.SupplierPartNo, "N/A"), Or(m.RelatedEquipmentTags, "N/A"), m.Unit, m.CommodityGroup1, m.ProductFamily, m.MinStock, m.MaxConsumptionRate, m.InstalledQuantity, m.WantedReceiptDate?.ToString("yyyy-MM-dd") ?? "UnPlaned", m.StorageVolume, m.StockGrade, m.IsCritical ? "YES" : "NO", Sig("Originator")?.Name ?? "", Sig("Originator")?.Date?.ToString("yyyy-MM-dd") ?? "", Sig("Originator")?.Tel ?? "", Sig("SpareSpecialist")?.Name ?? "", Sig("SpareSpecialist")?.Date?.ToString("yyyy-MM-dd") ?? "", Sig("SpareSpecialist")?.Tel ?? "", Sig("MaintPlanning")?.Name ?? "", Sig("MaintPlanning")?.Date?.ToString("yyyy-MM-dd") ?? "", Sig("MaintPlanning")?.Tel ?? "", Sig("PartCataloguer")?.Name ?? "", Sig("PartCataloguer")?.Date?.ToString("yyyy-MM-dd") ?? "", Sig("PartCataloguer")?.Tel ?? "", Sig("InventoryController")?.Name ?? "", Sig("InventoryController")?.Date?.ToString("yyyy-MM-dd") ?? "", Sig("InventoryController")?.Tel ?? "")];
    }
}
