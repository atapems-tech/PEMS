using System.Collections;
using PEMS.Application.Interfaces;
using PEMS.Web.Definitions;

namespace PEMS.Web.Functions.Quality;

// SCRUM-1321 (W1-S): the QC operations as named queries and named functions of the quality module over the moved QualityControl code. QCController checked no module permission, so none of
// them needs one (any signed-in user), as before; the NCR approval still runs the platform workflow of the NCR (flow quality.ncr-critical-approval) inside QualityControl.

public sealed class QcSummaryQuery : NamedListQuery
{
    public override string Name => "quality.qc-summary";
    protected override string? Right => null;
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<QualityControl>(call).SummaryAsync();
}

public sealed class QcRecentNcrsQuery : NamedListQuery
{
    public override string Name => "quality.qc-recent-ncrs";
    protected override string? Right => null;
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<QualityControl>(call).RecentNcrsAsync();
}

public sealed class QcRecentItpsQuery : NamedListQuery
{
    public override string Name => "quality.qc-recent-itps";
    protected override string? Right => null;
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<QualityControl>(call).RecentItpsAsync();
}

public sealed class QcItpsQuery : NamedListQuery
{
    public override string Name => "quality.qc-itps";
    protected override string? Right => null;
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<QualityControl>(call).ItpListAsync();
}

public sealed class QcItpQuery : NamedListQuery
{
    public override string Name => "quality.qc-itp";
    protected override string? Right => null;
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<QualityControl>(call).ItpHeadAsync(Arg<int>(call, "id"));
}

public sealed class QcItpLineItemsQuery : NamedListQuery
{
    public override string Name => "quality.qc-itp-line-items";
    protected override string? Right => null;
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<QualityControl>(call).ItpLineItemsAsync(Arg<int>(call, "id"));
}

public sealed class QcNcrsQuery : NamedListQuery
{
    public override string Name => "quality.qc-ncrs";
    protected override string? Right => null;
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<QualityControl>(call).NcrListAsync();
}

public sealed class QcNcrQuery : NamedListQuery
{
    public override string Name => "quality.qc-ncr";
    protected override string? Right => null;
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<QualityControl>(call).NcrHeadAsync(Arg<int>(call, "id"));
}

public sealed class QcKpiQuery : NamedListQuery
{
    public override string Name => "quality.qc-kpi";
    protected override string? Right => null;
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<QualityControl>(call).KpiAsync();
}

public sealed class QcKpiByDisciplineQuery : NamedListQuery
{
    public override string Name => "quality.qc-kpi-by-discipline";
    protected override string? Right => null;
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<QualityControl>(call).KpiByDisciplineAsync();
}

public sealed class QcKpiBySeverityQuery : NamedListQuery
{
    public override string Name => "quality.qc-kpi-by-severity";
    protected override string? Right => null;
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<QualityControl>(call).KpiBySeverityAsync();
}

public sealed class QcKpiByMonthQuery : NamedListQuery
{
    public override string Name => "quality.qc-kpi-by-month";
    protected override string? Right => null;
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<QualityControl>(call).KpiByMonthAsync();
}

public sealed class QcProjectOptionsQuery : NamedListQuery
{
    public override string Name => "quality.qc-project-options";
    protected override string? Right => null;
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<QualityControl>(call).ProjectOptionsAsync();
}

public sealed class QcEquipmentOptionsQuery : NamedListQuery
{
    public override string Name => "quality.qc-equipment-options";
    protected override string? Right => null;
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<QualityControl>(call).EquipmentOptionsAsync();
}

public sealed class QcPackageOptionsQuery : NamedListQuery
{
    public override string Name => "quality.qc-package-options";
    protected override string? Right => null;
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<QualityControl>(call).PackageOptionsAsync();
}

public sealed class QcContractOptionsQuery : NamedListQuery
{
    public override string Name => "quality.qc-contract-options";
    protected override string? Right => null;
    protected override async Task<IEnumerable?> ReadAsync(NamedQueryCall call, CancellationToken ct) => await Make<QualityControl>(call).ContractOptionsAsync();
}

public sealed class QcItpCreateFunction : NamedCommand
{
    public override string Name => "quality.qc-itp-create";
    protected override string? Right => null;
    public override async Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
    {
        var q = Make<QualityControl>(call);
        return NamedFunctionResult.Created(await q.ItpCreateAsync(Arg<string>(call, "itpNumber"), Arg<int>(call, "projectId"), Arg<int>(call, "qcDisciplineId"), Arg<string>(call, "title"), Arg<int?>(call, "equipmentId", null),
            Arg<string?>(call, "referenceCodeStandard", null), Arg<string?>(call, "description", null), Arg<int?>(call, "procurementPackageId", null), Arg<int?>(call, "contractId", null)));
    }
}

public sealed class QcNcrCreateFunction : NamedCommand
{
    public override string Name => "quality.qc-ncr-create";
    protected override string? Right => null;
    public override async Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
    {
        var q = Make<QualityControl>(call);
        return NamedFunctionResult.Created(await q.NcrCreateAsync(Arg<string>(call, "ncrNumber"), Arg<int>(call, "projectId"), Arg<int>(call, "qcDisciplineId"), Arg<string>(call, "description"), Arg<string>(call, "severity"),
            Arg<int?>(call, "equipmentId", null), Arg<int?>(call, "itpLineItemId", null)));
    }
}

public sealed class QcItpAddLineItemFunction : NamedCommand
{
    public override string Name => "quality.qc-itp-add-line-item";
    protected override string? Right => null;
    public override async Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
    {
        var q = Make<QualityControl>(call);
        return Answer(await q.ItpAddLineItemAsync(Arg<int>(call, "itpId"), Arg<string>(call, "activity"), Arg<int>(call, "qcDisciplineId"), Arg<string>(call, "inspectionCategory"),
            Arg<string?>(call, "acceptanceCriteria", null), Arg<string?>(call, "referenceCodeStandard", null), Arg<string?>(call, "responsibleParty", null)));
    }
}

public sealed class QcItpApproveFunction : NamedCommand
{
    public override string Name => "quality.qc-itp-approve";
    protected override string? Right => null;
    public override async Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
    {
        var q = Make<QualityControl>(call);
        return Answer(await q.ItpApproveAsync(Arg<int>(call, "id")));
    }
}

public sealed class QcItpNotifyHoldPointFunction : NamedCommand
{
    public override string Name => "quality.qc-itp-notify-hold-point";
    protected override string? Right => null;
    public override async Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
    {
        var q = Make<QualityControl>(call);
        return Answer(await q.ItpNotifyHoldPointAsync(Arg<int>(call, "lineItemId")));
    }
}

public sealed class QcItpPerformInspectionFunction : NamedCommand
{
    public override string Name => "quality.qc-itp-perform-inspection";
    protected override string? Right => null;
    public override async Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
    {
        var q = Make<QualityControl>(call);
        return Answer(await q.ItpPerformInspectionAsync(Arg<int>(call, "lineItemId"), Arg<string>(call, "result"), Arg<string?>(call, "inspector", null), Arg<string?>(call, "description", null)));
    }
}

public sealed class QcNcrDispositionFunction : NamedCommand
{
    public override string Name => "quality.qc-ncr-disposition";
    protected override string? Right => null;
    public override async Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
    {
        var q = Make<QualityControl>(call);
        return Answer(await q.NcrDispositionAsync(Arg<int>(call, "id"), Arg<string>(call, "disposition"), Arg<string?>(call, "rootCause", null), Arg<string?>(call, "correctiveAction", null),
            Arg<string?>(call, "preventiveAction", null)));
    }
}

public sealed class QcNcrApproveFunction : NamedCommand
{
    public override string Name => "quality.qc-ncr-approve";
    protected override string? Right => null;
    public override async Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
    {
        var q = Make<QualityControl>(call);
        return Answer(await q.NcrApproveAsync(Arg<int>(call, "id"), Arg<string>(call, "decision"), Arg<string?>(call, "comment", null)));
    }
}

public sealed class QcNcrCloseFunction : NamedCommand
{
    public override string Name => "quality.qc-ncr-close";
    protected override string? Right => null;
    public override async Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
    {
        var q = Make<QualityControl>(call);
        return Answer(await q.NcrCloseAsync(Arg<int>(call, "id")));
    }
}
