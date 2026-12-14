using Microsoft.Extensions.Localization;
using PEMS.Application.DTOs;
using PEMS.Application.Imports;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Web.Resources;
using PEMS.Web.Security;

namespace PEMS.Web.Functions.Maintenance;

// SCRUM-1319 (W1-M): the strategy and assignment preview kinds moved from PEMS.Web/Services/ImportPreviewKinds.cs into the home of the module maintenance, unchanged; the home
// registers each as IImportPreviewKind (EngineRegistrations.ModuleClassTypes), so Program.cs names them no more.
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
