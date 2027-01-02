using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Persistence.Initialization;
using PEMS.Shared.Updates;
using PEMS.UI;
using PEMS.UI.Abstractions;
using PEMS.Web.Updates;

namespace PEMS.Web.Definitions;

/// <summary><c>update-history</c>: what was installed here, the newest first: <c>at, what, from, to, result, why, by</c>. The updates come from the folder of
/// the updates, because one that went back is not in the database; the packages and the first installation from the table of the packages.</summary>
public sealed class UpdateHistoryProvider(ProgramUpdates updates, IServiceScopeFactory scopes) : DefinitionHandler("update-history"), IGridDataProvider
{
    // the steps of a start have rows in the same table; they are no package somebody installed
    private static readonly IReadOnlyCollection<string> Packages = [InstallRecord.Kind, "definitions", "feed"];

    public override IReadOnlyCollection<string>? AllowedRoles => [SystemRoles.SystemAdmin];

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var packages = await scope.ServiceProvider.GetRequiredService<PEMSDbContext>().AppliedPackages.AsNoTracking()
            .Where(p => Packages.Contains(p.Kind)).ToListAsync(ct);   // one short row for each
        var ended = updates.Ended;
        var rows = ended.Select(u => (At: u.AtUtc, Shown: Row(u.AtUtc, InstallRecord.Kind, u.From, u.To, u.Result.ToString(),
                u.Fault is null ? null : DefaultTexts.Format("update.fault." + u.Fault, u.Detail, updates.Version), u.By)))
            .Concat(packages.Where(p => p.Kind != InstallRecord.Kind || !ended.Any(u => u.Result == UpdateStage.Done && u.To == p.Version))
                .Select(p => (At: p.AppliedAtUtc, Shown: Row(p.AppliedAtUtc, p.Kind, null, p.Version, p.Succeeded ? "Done" : "Failed",
                    TranslatableText.Literal(p.Summary ?? ""), p.AppliedBy))));
        return GridRows.Answer(rows.OrderByDescending(row => row.At).Select(row => row.Shown), request.Grid);

        string Said(string key) => DefaultTexts.In(DefaultTexts.Text(key), request.Culture);
        Dictionary<string, object?> Row(DateTime utc, string what, string? from, string? to, string result, TranslatableText? why, string? by) => new()
        {
            ["at"] = PemsDates.DateTime(Clock.Local(utc)), ["what"] = Said("update.what." + what), ["from"] = from ?? "", ["to"] = to ?? "",
            ["result"] = Said("update.result." + result), ["why"] = why is null ? "" : DefaultTexts.In(why, request.Culture), ["by"] = by ?? "",
        };
    }
}
