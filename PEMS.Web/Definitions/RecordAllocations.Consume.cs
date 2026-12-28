using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// the effect consume: what the lines still hold, or the posted amount of one line, leaves the balance
public static partial class RecordAllocations
{
    private static async Task<ActionOutcome?> ConsumeAsync(Run run)
    {
        var linesSpec = run.Effect["lines"] as JsonObject;
        if (await LinesAsync(run, linesSpec) is not { } lines || await LinesAsync(run, linesSpec, false) is not { } every) return NotSetUp;
        if (await AllocationAsync(run) is not { } spec) return NotSetUp;
        if (Str(linesSpec?["quantity"]) is not { } quantity || FieldOf(lines.Model, linesSpec, "issued") is not { } issuedName) return NotSetUp;
        var lineIds = every.Rows.Select(l => Whole(l["id"]) ?? 0).ToList();
        var live = await AllocationsAsync(run, spec, lineIds, true, [spec.Statuses["active"], spec.Statuses["partial"]], false);
        if (run.Effect["orphans"] is JsonObject orphans && await LinkOrphansAsync(run, spec, orphans, live, lines.Rows) is { } notLinked) return notLinked;
        var (only, amount, notPosted) = PostedLine(run, every.Rows);
        if (notPosted is not null) return notPosted;

        var any = false;
        foreach (var line in lines.Rows)
        {
            var lineId = Whole(line["id"]) ?? 0;
            if (only is not null && only != lineId) continue;
            var rows = live.Where(a => Whole(a.GetValueOrDefault(spec.Line)) == lineId).ToList();
            var held = rows.Select(spec.Of).ToList();
            var cap = Number(Evaluate(quantity, run.Context(line, null, null, null)));
            var issued = Number(line.GetValueOrDefault(issuedName));
            var asked = only is null ? held.Sum(h => h.Left) : amount;
            var (takes, problem) = Plan(asked, cap, issued, held);
            if (problem is not null) return run.Refuse(problem, ("line", lineId), ("quantity", asked), ("held", held.Sum(h => h.Left)), ("cap", cap));
            if (takes.Count == 0) continue;
            foreach (var (taken, take) in takes)
                if (await TakeAsync(run, spec, line, rows.First(a => Whole(a["id"]) == taken.Id), taken, take) is { } notTaken) return notTaken;
            var lineChanges = new Dictionary<string, object?>(StringComparer.Ordinal) { [issuedName] = issued + asked };
            if (await ChangeAsync(run, lines.Model, line, lineChanges) is { } notIssued) return notIssued;
            any = true;
        }
        return any ? null : run.Refuse("nothing");
    }

    /// <summary>An allocation from before the lines were tracked goes to the one line with the same values; none or several: refused, never guessed.</summary>
    private static async Task<ActionOutcome?> LinkOrphansAsync(Run run, AllocationSpec spec, JsonObject orphans, List<Dictionary<string, object?>> live,
        List<Dictionary<string, object?>> lines)
    {
        foreach (var orphan in live.Where(a => a.GetValueOrDefault(spec.Line) is null))
        {
            bool Fits(Dictionary<string, object?> line)
                => orphans.All(o => Shown(orphan.GetValueOrDefault(o.Key)) == Shown(line.GetValueOrDefault(Str(o.Value) ?? "")));
            var fits = lines.Where(Fits).ToList();
            if (fits.Count != 1) return run.Refuse("orphan", ("item", orphan.GetValueOrDefault(orphans.First().Key)));
            var changes = new Dictionary<string, object?>(StringComparer.Ordinal) { [spec.Line] = Whole(fits[0]["id"]) };
            if (await ChangeAsync(run, spec.Model, orphan, changes) is { } notLinked) return notLinked;
            orphan[spec.Line] = changes[spec.Line];
        }
        return null;
    }

    /// <summary>The one line and the amount the request names (<c>only</c>, <c>amount</c>); no line when it names none.</summary>
    private static (int? Line, decimal Amount, ActionOutcome? Refused) PostedLine(Run run, List<Dictionary<string, object?>> lines)
    {
        if (Posted(run, "only") is not { } only) return (null, 0m, null);
        if (!int.TryParse(only, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) || lines.All(l => Whole(l["id"]) != id))
            return (null, 0m, run.Refuse("notLine", ("line", only)));
        if (!decimal.TryParse(Posted(run, "amount") ?? "", NumberStyles.Number, CultureInfo.InvariantCulture, out var amount))
            return (null, 0m, run.Refuse("negative", ("line", only)));
        return (id, amount, null);
    }

    /// <summary>
    /// The posted value an effect names as <c>"only": "param:line"</c> / <c>"amount": "param:quantity"</c>; null when it names none or nothing was posted.
    /// </summary>
    private static string? Posted(Run run, string property)
    {
        if (Str(run.Effect[property]) is not { } named || !named.StartsWith(ModelFlows.PostedPrefix, StringComparison.Ordinal)) return null;
        return run.Invocation.Values.GetValueOrDefault(named[ModelFlows.PostedPrefix.Length..]) is { } text && !string.IsNullOrWhiteSpace(text)
            ? text.Trim() : null;
    }

    /// <summary>Takes <paramref name="take"/> of one allocation of a line: from the balance, onto what the allocation consumed, and into the ledger.</summary>
    private static async Task<ActionOutcome?> TakeAsync(Run run, AllocationSpec spec, Dictionary<string, object?> line,
        Dictionary<string, object?> allocation, Held taken, decimal take)
    {
        var lineId = Whole(line["id"]) ?? 0;
        var (balanceModel, balance, refused) = await BalanceAsync(run, run.Context(line, allocation, null, take), lineId);
        if (refused is not null) return refused;
        if (balance is null) return run.Refuse("noBalance", ("line", lineId));
        if (!await MoveAsync(run, balanceModel!, balance, -take, -take, false)) return run.Refuse("insufficient", ("line", lineId), ("quantity", take));
        var consumed = taken.Consumed + take;
        var changes = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            [spec.Consumed] = consumed,
            [spec.Status] = spec.Statuses[StatusKey(taken.Quantity, consumed, false)],
        };
        if (await ChangeAsync(run, spec.Model, allocation, changes) is { } notCounted) return notCounted;
        foreach (var (name, value) in changes) allocation[name] = value;
        return await LedgerAsync(run, run.Context(line, allocation, balance, take));
    }
}
