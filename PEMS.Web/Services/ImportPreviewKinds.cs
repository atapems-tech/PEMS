using Microsoft.Extensions.Localization;
using PEMS.Application.DTOs;
using PEMS.Application.Imports;
using PEMS.Application.Interfaces;
using PEMS.Application.Organization;
using PEMS.Persistence.Context;
using PEMS.Web.Resources;
using PEMS.Web.Security;

namespace PEMS.Web.Services;

/// <summary>SCRUM-948: the strategy and the tag assignment workbooks as preview kinds, with the checks of the old StrategyImportController
/// (strategies: MaintenanceStrategy.Create, assignments: MaintenanceStrategy.Approve) and its error report.</summary>
public abstract class StrategyImportPreviewKind(PEMSDbContext context, IStrategyImportService import, ICurrentUserService currentUser, IPermissionService permissions,
    IStringLocalizer<SharedResource>? localizer) : IImportPreviewKind
{
    public abstract string Kind { get; }
    protected abstract string PermissionAction { get; }
    protected abstract Task<StrategyImportResultDto> Run(IStrategyImportService service, Stream xlsx, bool commit, StrategyActor actor);

    public Task<bool> CanUseAsync() => permissions.HasPermissionAsync(currentUser.Roles, "MaintenanceStrategy", PermissionAction);

    public async Task<ImportPreviewOutcome> RunAsync(byte[] file, bool commit)
    {
        var actor = await context.ResolveStrategyActorAsync(currentUser);
        using var ms = new MemoryStream(file);
        var r = await Run(import, ms, commit, actor);
        var accepted = localizer?["Rcm_RowAccepted"].Value ?? "Accepted";
        var rejected = localizer?["Rcm_RowRejected"].Value ?? "Rejected";
        var rows = r.Rows.Select(x => new ImportPreviewRow(x.RowNumber, x.Reference ?? string.Empty, x.Accepted, x.Accepted ? accepted : rejected,
            string.Join(" | ", localizer.TranslateAll(x.Errors)))).ToList();
        return new ImportPreviewOutcome(r.RowsRead, r.RowsAccepted, r.RowsRejected, r.Committed, r.RowsAccepted > 0, string.Empty, rows, r);
    }

    public byte[]? ErrorReport(ImportPreviewOutcome outcome)
        => outcome.Raw is StrategyImportResultDto r && r.RowsRejected > 0 ? import.BuildErrorReport(r, e => localizer.Translate(e)) : null;
}

public sealed class StrategiesImportPreviewKind(PEMSDbContext context, IStrategyImportService import, ICurrentUserService currentUser, IPermissionService permissions,
    IStringLocalizer<SharedResource>? localizer = null) : StrategyImportPreviewKind(context, import, currentUser, permissions, localizer)
{
    public override string Kind => "strategies";
    protected override string PermissionAction => "Create";
    protected override Task<StrategyImportResultDto> Run(IStrategyImportService service, Stream xlsx, bool commit, StrategyActor actor) => service.ImportStrategiesAsync(xlsx, commit, actor);
}

public sealed class AssignmentsImportPreviewKind(PEMSDbContext context, IStrategyImportService import, ICurrentUserService currentUser, IPermissionService permissions,
    IStringLocalizer<SharedResource>? localizer = null) : StrategyImportPreviewKind(context, import, currentUser, permissions, localizer)
{
    public override string Kind => "assignments";
    protected override string PermissionAction => "Approve";
    protected override Task<StrategyImportResultDto> Run(IStrategyImportService service, Stream xlsx, bool commit, StrategyActor actor) => service.ImportAssignmentsAsync(xlsx, commit, actor);
}

/// <summary>SCRUM-948: the organization structure workbook as a preview kind (SystemAdmin only, as OrganizationImportController). The file is all or nothing:
/// any error rejects it, so a commit is allowed only without errors. Each error and warning is one row; the counts of the baseline result page are the detail line.</summary>
public sealed class OrganizationImportPreviewKind(IOrganizationImportService import, ICurrentUserService currentUser) : IImportPreviewKind
{
    public string Kind => "organization";

    public Task<bool> CanUseAsync() => Task.FromResult(currentUser.Roles.Contains(PEMS.Persistence.Identity.SystemRoles.SystemAdmin, StringComparer.OrdinalIgnoreCase));

    public async Task<ImportPreviewOutcome> RunAsync(byte[] file, bool commit)
    {
        OrganizationImportResult r;
        using (var s = new MemoryStream(file)) r = await import.ImportAsync(s, commit);
        var rows = new List<ImportPreviewRow>();
        var n = 0;
        foreach (var e in r.Errors) rows.Add(new ImportPreviewRow(++n, "Error", false, "Rejected", e));
        foreach (var w in r.Warnings) rows.Add(new ImportPreviewRow(++n, "Warning", true, "Warning", w));
        var changed = r.PositionsCreated + r.PositionsUpdated + r.AssignmentsCreated + r.AssignmentsUpdated;
        var read = changed + r.Unchanged;
        var detail = $"Positions created {r.PositionsCreated}, updated {r.PositionsUpdated} · Assignments created {r.AssignmentsCreated}, updated {r.AssignmentsUpdated} · Unchanged {r.Unchanged}";
        return new ImportPreviewOutcome(read, r.Errors.Count == 0 ? read : 0, r.Errors.Count, r.Committed, r.Errors.Count == 0, detail, rows, r);
    }
}
