using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>What an effect does with the balances: allocate, release, settle, and the lines of the ledger.</summary>
public static partial class RecordAllocations
{
    /// <summary>
    /// One conditional UPDATE of the balance row: on-hand and reserved move by their deltas only while the row still covers them (<paramref name="floor"/>:
    /// reserved never below zero, no condition). False when the row no longer covers the move (another user took it meanwhile, or it never did).
    /// </summary>
    private static async Task<bool> MoveAsync(Run run, RecordType model, Dictionary<string, object?> balance, decimal onHandDelta, decimal reservedDelta,
        bool floor)
    {
        var spec = (JsonObject)run.Effect["balance"]!;
        if (FieldOf(model, spec, "onHand") is not { } onHandName || FieldOf(model, spec, "reserved") is not { } reservedName)
            throw new GridQueryException("The balance fields are not fields of " + model.Key + ".");
        var onHand = Number(balance.GetValueOrDefault(onHandName));
        var reserved = Number(balance.GetValueOrDefault(reservedName));
        var changes = new Dictionary<string, object?>(StringComparer.Ordinal);
        var parameters = new List<object?> { Whole(balance["id"]) };
        string P(object? value) => RecordDb.Param(parameters, value);
        var onHandColumn = ModelAdoptions.WriteColumn(model, onHandName, onHand).Column;
        var reservedColumn = ModelAdoptions.WriteColumn(model, reservedName, reserved).Column;
        var set = new List<string>();
        var where = new List<string> { $"{RecordSql.Column(model, "id")} = @p0" };
        if (onHandDelta != 0)
        {
            set.Add($"{onHandColumn} = {onHandColumn} + {P(onHandDelta)}");
            changes[onHandName] = onHand + onHandDelta;
            where.Add($"{RecordSql.Column(model, onHandName)} + {P(onHandDelta)} >= 0");
        }
        if (floor)
        {
            var back = P(-reservedDelta);
            set.Add($"{reservedColumn} = CASE WHEN {reservedColumn} < {back} THEN 0 ELSE {reservedColumn} - {back} END");
            changes[reservedName] = Math.Max(0m, reserved + reservedDelta);
        }
        else if (reservedDelta != 0)
        {
            set.Add($"{reservedColumn} = {reservedColumn} + {P(reservedDelta)}");
            changes[reservedName] = reserved + reservedDelta;
            // more reserved: only what is free (on-hand minus reserved, before the move); less reserved: only what is reserved
            where.Add(reservedDelta > 0
                ? $"{RecordSql.Column(model, onHandName)} - {RecordSql.Column(model, reservedName)} >= {P(reservedDelta)}"
                : $"{RecordSql.Column(model, reservedName)} + {P(reservedDelta)} >= 0");
        }
        if (Str(spec["stamp"]) is { } stamp && model.Field(stamp) is not null)
        {
            var now = Clock.Now;
            set.Add($"{ModelAdoptions.WriteColumn(model, stamp, now).Column} = {P(now)}");
            changes[stamp] = now;
        }
        if (set.Count == 0) return true;
        var user = P(PEMS.Application.Common.ActorName.Resolve(run.Invocation.UserName));
        var assignments = string.Join(", ", set) + ModelAdoptions.Stamp(model, user);
        return await RecordAudit.UpdateAsync(run.Db, model, assignments, string.Join(" AND ", where), parameters, changes, run.Invocation.UserName, run.Ct) > 0;
    }

    /// <summary>The field of the model that a property of a definition names; null when it names none.</summary>
    private static string? FieldOf(RecordType model, JsonObject? spec, string property) => Str(spec?[property]) is { } name && model.Field(name) is not null
        ? name : null;

    /// <summary>Changes a row that was read by the step; null when it is written, else the refusal.</summary>
    private static Task<ActionOutcome?> ChangeAsync(Run run, RecordType model, Dictionary<string, object?> row, Dictionary<string, object?> changes)
        => RecordWrites.UpdateAsync(run.Services, run.Db, model, Whole(row["id"])
            ?? 0, new Dictionary<string, object?>(row, StringComparer.Ordinal), changes, run.Invocation.UserName, run.Ct);

    /// <summary>The values of a written row: the target's defaults, then each expression of <paramref name="values"/>; null when one does not fit its
    /// field.</summary>
    private static Dictionary<string, object?>? Written(Run run, RecordType target, JsonObject? values, Dictionary<string, object?> context)
    {
        var row = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var f in target.Fields.Where(f => f.Default is not null))
        {
            var value = RecordValues.Default(f, f.Default, run.Invocation.UserName);
            if (value is not EntityJson.NotConvertible) row[f.Name] = value;
        }
        foreach (var (slug, node) in values ?? [])
        {
            if (target.Field(slug) is not { } field || Str(node) is not { } expression) return null;
            var result = Evaluate(expression, context);
            var text = result switch
            {
                null => null,
                DateTime d => d.ToString("s", CultureInfo.InvariantCulture),
                IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
                _ => result.ToString(),
            };
            var converted = RecordValues.Convert(field, text, run.Invocation.UserName);
            if (converted is EntityJson.NotConvertible) return null;
            row[slug] = converted;
        }
        return row;
    }

    private static async Task<ActionOutcome?> LedgerAsync(Run run, Dictionary<string, object?> context)
    {
        if (run.Effect["ledger"] is not JsonObject spec) return null;
        if (await ModelAsync(run, spec) is not { } ledger || Written(run, ledger, spec["values"] as JsonObject, context) is not { } row) return NotSetUp;
        return await RecordWrites.CreateAsync(run.Services, run.Db, ledger, row, run.Invocation.UserName, run.Invocation.Roles, null, run.Ct);
    }

    private static async Task<ActionOutcome?> AllocateAsync(Run run)
    {
        var linesSpec = run.Effect["lines"] as JsonObject;
        if (await LinesAsync(run, linesSpec) is not { } lines || await AllocationAsync(run) is not { } spec || Str(linesSpec?["quantity"]) is not { } quantity)
            return NotSetUp;
        var lineIds = lines.Rows.Select(l => Whole(l["id"]) ?? 0).ToList();
        var existing = (await AllocationsAsync(run, spec, lineIds, false, [spec.Statuses["released"]], true)).Select(spec.Of).ToList();
        foreach (var line in lines.Rows)
        {
            var lineId = Whole(line["id"]) ?? 0;
            var needed = Needed(Number(Evaluate(quantity, run.Context(line, null, null, null))), existing.Where(h => h.Line == lineId));
            if (needed <= 0) continue;   // this line is already held (a second run changes nothing)
            var (balanceModel, balance, refused) = await BalanceAsync(run, run.Context(line, null, null, needed), lineId);
            if (refused is not null) return refused;
            if (balance is null || !await MoveAsync(run, balanceModel!, balance, 0m, needed, false))
                return run.Refuse("short", ("line", lineId), ("quantity", needed));

            var context = run.Context(line, null, balance, needed);
            if (Written(run, spec.Model, spec.Values, context) is not { } allocation) return NotSetUp;
            allocation[spec.Line] = lineId;
            allocation[spec.Parent] = run.Id;
            allocation[spec.Quantity] = needed;
            allocation[spec.Consumed] = 0m;
            allocation[spec.Status] = spec.Statuses["active"];
            if (await RecordWrites.CreateAsync(run.Services, run.Db, spec.Model, allocation, run.Invocation.UserName, run.Invocation.Roles, null,
                run.Ct) is { } notCreated)
                return notCreated;
            context["allocation"] = allocation;
            if (await LedgerAsync(run, context) is { } notWritten) return notWritten;
        }
        return null;
    }

    private static async Task<ActionOutcome?> ReleaseAsync(Run run)
    {
        if (await AllocationAsync(run) is not { } spec) return NotSetUp;
        var lines = run.Effect["lines"] is JsonObject linesSpec ? await LinesAsync(run, linesSpec, false) : null;
        var lineIds = lines?.Rows.Select(l => Whole(l["id"]) ?? 0).ToList() ?? [];
        foreach (var allocation in await AllocationsAsync(run, spec, lineIds, true, [spec.Statuses["active"], spec.Statuses["partial"]], false))
        {
            var held = spec.Of(allocation);
            if (held.Left > 0)
            {
                var (balanceModel, balance, refused) = await BalanceAsync(run, run.Context(null, allocation, null, held.Left), held.Line);
                if (refused is not null) return refused;   // several rows fit: never release on one of them by chance; the whole step stops
                if (balance is not null) await MoveAsync(run, balanceModel!, balance, 0m, -held.Left, true);
                if (await LedgerAsync(run, run.Context(null, allocation, balance, held.Left)) is { } notWritten) return notWritten;
            }
            var changes = new Dictionary<string, object?>(StringComparer.Ordinal) { [spec.Status] = spec.Statuses[StatusKey(held.Quantity, held.Consumed,
                true)] };
            if (await ChangeAsync(run, spec.Model, allocation, changes) is { } notEnded) return notEnded;
        }
        return null;
    }

    /// <summary>Settle: when no child row fits <c>none.when</c>, the record lands in <c>to</c> (the status column, its audit row and <paramref name="row"/>,
    /// which the rest of the step reads).</summary>
    private static async Task<ActionOutcome?> SettleAsync(Run run, Dictionary<string, object?> row, RecordField statusField)
    {
        var none = run.Effect["none"] as JsonObject;
        if (Str(run.Effect["to"]) is not { } to || await LinesAsync(run, none) is not { } lines || Str(none?["when"]) is not { } when)
            return NotSetUp;
        var condition = ExpressionCompiler.Compile(when, Roots);
        if (lines.Rows.Any(line => condition.EvaluateCondition(new ExpressionContext(run.Context(line, null, null, null), Clock.Now)))) return null;
        if (row.GetValueOrDefault(statusField.Name) as string == to) return null;
        var (column, stored) = ModelAdoptions.WriteColumn(run.Type, statusField.Name, to);
        await RecordAudit.UpdateAsync(run.Db, run.Type, $"{column} = @p0", $"{RecordSql.Column(run.Type, "id")} = @p1", [stored, run.Id],
            new Dictionary<string, object?>(StringComparer.Ordinal) { [statusField.Name] = to }, run.Invocation.UserName, run.Ct);
        row[statusField.Name] = to;
        return null;
    }
}
