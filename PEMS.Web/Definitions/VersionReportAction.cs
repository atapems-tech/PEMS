using System.Text;
using PEMS.Persistence.Identity;
using PEMS.Web.Updates;

namespace PEMS.Web.Definitions;

/// <summary><c>version.report</c>: the signed file for the supplier to download (<see cref="VersionReports"/>). It is the receipt of an update too.</summary>
public sealed class VersionReportAction(VersionReports reports) : DefinitionHandler("version.report"), IActionHandler
{
    public override IReadOnlyCollection<string>? AllowedRoles => [SystemRoles.SystemAdmin];

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        var (name, text) = await reports.CreateAsync(ct);
        return ActionOutcome.Download(new FileResult(Encoding.UTF8.GetBytes(text), name, "application/octet-stream"));
    }
}
