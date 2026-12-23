using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Web.Functions.Supply;

/// <summary>One requisition of a package (the row shape of this file's read, moved here when the requisition pages left C#).</summary>
public sealed record MaterialRequisitionRow(int MRId, string MRNumber, string Project, string Discipline, string Description, DateTime? RequiredDate, string Status, DateTime CreatedDate, int Quotations);

/// <summary>One quotation of a package's requisitions.</summary>
public sealed record MaterialRequisitionQuotationRow(int MRQId, string MRQNumber, int MRId, string MRNumber, string Vendor, DateTime? InquiryDate, decimal? QuotedAmount, string Currency, string Status, string Technical, string Commercial, string Approval, string Notes);

/// <summary>
/// SCRUM-736: what ProcurementPackageController showed and did on create. SCRUM-1321 (W1-S): moved unchanged from ProcurementPackageOperations into the home of the supply functions
/// (the package lifecycle is ProcurementPackageLifecycle, the old ProcurementPackageService); the named queries and functions of SupplyFunctions.cs call it.
/// </summary>
public sealed class ProcurementPackageReads(ProcurementPackageLifecycle service, IAccessControlService access, PEMSDbContext context)
{
    private const int ListLimit = 2000;

    private static ProcurementPackageRow Row(ProcurementPackageDto p) => new(p.ProcurementPackageId, p.PackageNumber, p.ProjectName, p.DisciplineName ?? "", p.Title, p.Stage, p.Status, p.MRCount, p.MRQCount, p.OpenCommunicationsCount, p.CreatedDate);

    public async Task<List<ProcurementPackageRow>> ListAsync() => (await service.GetPagedAsync(1, ListLimit)).Items.Select(Row).ToList();

    public async Task<List<ProcurementPackageRow>> DetailAsync(int id) => (await service.GetDetailAsync(id)) is { } d ? [Row(d.Summary)] : [];

    private static readonly string[] Stages = ["MR", "VendorInquiry", "TechnicalClarification", "MRQ", "Response", "Approval", "Closeout"];

    public async Task<List<ProcurementPackageStageRow>> StagesAsync(int id)
    {
        if (await service.GetDetailAsync(id) is not { } d) return [];
        var current = Array.IndexOf(Stages, d.Summary.Stage);
        var closed = d.Summary.Status == "Closed";
        return Stages.Select((stage, i) => new ProcurementPackageStageRow(stage, closed || i < current ? "done" : i == current ? "current" : "upcoming", stage)).ToList();
    }

    public async Task<List<MaterialRequisitionRow>> MrsAsync(int id)
        => (await service.GetDetailAsync(id))?.MaterialRequisitions.Select(m => new MaterialRequisitionRow(m.MRId, m.MRNumber, m.ProjectName, m.DisciplineName, m.Description, m.RequiredDate, m.Status, m.CreatedDate, m.QuotationsCount)).ToList() ?? [];

    public async Task<List<MaterialRequisitionQuotationRow>> QuotationsAsync(int id)
        => (await service.GetDetailAsync(id))?.Quotations.Select(q => new MaterialRequisitionQuotationRow(q.MRQId, q.MRQNumber, q.MRId, q.MRNumber, q.VendorName, q.InquiryDate, q.QuotedAmount, q.Currency ?? "", q.QuotationStatus, q.TechnicalEvaluation, q.CommercialEvaluation, q.ApprovalStatus, q.Notes ?? "")).ToList() ?? [];

    public async Task<List<ProcurementCommunicationRow>> CommunicationsAsync(int id)
        => (await service.GetDetailAsync(id))?.Communications.Select(c => new ProcurementCommunicationRow(c.ProcurementCommunicationId, c.Type, c.Subject, c.Body, c.VendorName ?? "", c.RaisedByName ?? "", c.RaisedDate, c.ActionStatus, c.ResponseText ?? "", c.RespondedByName ?? "", c.ResponseDate)).ToList() ?? [];

    public async Task<List<ProcurementPackageTenderRow>> TendersAsync(int id)
        => (await context.Tenders.AsNoTracking().Include(x => x.AwardedBid).ThenInclude(x => x!.Vendor).Where(x => x.ProcurementPackageId == id).OrderByDescending(x => x.TenderId).ToListAsync())
            .Select(t => new ProcurementPackageTenderRow(t.TenderId, t.TenderNumber, t.Title, t.Status, t.AwardedBid?.Vendor?.Name ?? "", t.AwardedDate, t.ContractId)).ToList();

    private static ReportChoiceRow Choice(int id, string label) => new(id.ToString(CultureInfo.InvariantCulture), label);

    public async Task<List<ReportChoiceRow>> UnlinkedMrsAsync()
        => (await context.MaterialRequisitions.AsNoTracking().Where(x => x.ProcurementPackageId == null).Select(x => new { x.MRId, x.MRNumber }).ToListAsync()).Select(x => Choice(x.MRId, x.MRNumber)).ToList();

    public async Task<(bool Success, string? Error)> CreateAsync(string packageNumber, int projectId, int? disciplineId, string title, string? description, int? userId, string? ip)
    {
        int id;
        try { id = await service.CreateAsync(packageNumber, projectId, disciplineId, title, description); }
        catch (InvalidOperationException ex) { return (false, ex.Message); }   // an empty or duplicate number: a readable refusal
        // the Allow record of the creation: if the same user later tries to approve this package, the separation-of-duties check of the approval refuses (the creator may not approve)
        if (userId.HasValue)
            await access.AuthorizeAsync(new AccessControlRequest { UserId = userId.Value, ResourceName = "ProcurementPackage", ActionName = "Create", ResourceId = id.ToString(CultureInfo.InvariantCulture), IpAddress = ip });
        return (true, null);
    }
}

/// <summary>One procurement package of the list (and the head of one package).</summary>
public sealed record ProcurementPackageRow(int ProcurementPackageId, string PackageNumber, string Project, string Discipline, string Title, string Stage, string Status, int Mrs, int Mrqs, int OpenCommunications, DateTime CreatedDate)
{
    // SCRUM-940 (Typed Baseline): the baseline details page changed the stage, linked MRs and added clarifications only while the package was open, and closed it out only from the Closeout stage.
    public bool IsOpen => Status is not ("Closed" or "Cancelled");
    public bool CanCloseout => IsOpen && Stage == "Closeout";
}

/// <summary>SCRUM-940: one stage of the package pipeline for the stepper (Step is done, current or upcoming).</summary>
public sealed record ProcurementPackageStageRow(string Stage, string Step, string StepLabel);

/// <summary>One clarification or communication of a package.</summary>
public sealed record ProcurementCommunicationRow(int ProcurementCommunicationId, string Type, string Subject, string Body, string Vendor, string RaisedBy, DateTime RaisedDate, string ActionStatus, string Response, string RespondedBy, DateTime? ResponseDate);

/// <summary>One tender of the package with its award and contract.</summary>
public sealed record ProcurementPackageTenderRow(int TenderId, string TenderNumber, string Title, string Status, string AwardedVendor, DateTime? AwardedDate, int? ContractId);
