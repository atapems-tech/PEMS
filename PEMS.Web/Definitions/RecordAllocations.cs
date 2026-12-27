using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// flow effects that hold a quantity of a balance row for the child lines of a record, take it out, or give it back, and one that settles the status after them.
//   { "kind": "allocate", "lines": { "model": "m.line", "parent": "order", "where": { "is-active": true }, "quantity": "coalesce(line.approved, line.asked)" },
//     "balance": { "model": "m.balance", "match": { "item": "line.item", "store": "record.store" }, "where": { "is-active": true }, "onHand": "on-hand",
//     "reserved": "reserved", "stamp": "last-updated" },
//     "allocation": { "model": "m.hold", "line": "order-line", "parent": "order", "quantity": "quantity", "consumed": "issued", "status": "status",
//                     "statuses": { "active": "Active", "partial": "PartiallyIssued", "full": "FullyIssued", "released": "Released" }, "values": { "item":
//                     "line.item" } },
//     "ledger": { "model": "m.movement", "values": { "quantity": "quantity", "kind": "'Reservation'" } }, "texts": { "short": { "fa": "...", "en": "..." } } }
// allocate: for each line, what its quantity asks beyond what its live allocations already hold is added to the balance row's reserved (never beyond on-hand
// minus reserved), as a new
//   allocation row and a ledger row. A second run adds nothing.
// consume: for each line (or only the posted line `only`, with the posted `amount`; else everything its allocations still hold) the quantity leaves on-hand and
// reserved of the balance
//   row, the allocations (oldest first) count it as consumed, the line's `issued` field grows, one ledger row per allocation. Refused: a negative amount, more
//   than held, more than the line's quantity, nothing to take. "orphans": { "item": "item" } gives an allocation without a line to the one line with the same
//   values.
// release: what the live allocations still hold goes back from reserved (not below zero), a ledger row each; the allocation ends as full (something was
// consumed) or released.
// settle: { "kind": "settle", "to": "done", "none": { "model": "m.line", "parent": "order", "where": {..}, "when": "line.issued < line.asked" } }: when no
// child row fits `when`, the
//   record lands in `to` instead of the step's own target (the history row and the entry follow the status the record landed in).
// The balance row is the ONE row its match and where find: several refuse the step (text `ambiguous`, {ids}); the part never creates a balance row. The balance
// changes by one conditional UPDATE (a delta with its floor in the WHERE), so two users at once cannot take the same quantity. Expressions read record, line,
// allocation, balance, user, posted and quantity. Texts (all optional, {line} {item} {quantity} {held} {cap} {ids}): short, ambiguous, noBalance, insufficient,
// negative, overHeld, overCap, nothing, notLine, orphan.
public static partial class RecordAllocations
{
    public static readonly IReadOnlyList<string> Kinds = ["allocate", "consume", "release", "settle"];
    public static readonly string[] Roots = ["record", "line", "allocation", "balance", "user", "posted", "quantity"];
    public const int MaxLines = 500;

    private static readonly IReadOnlyDictionary<string, (string En, string Fa)> DefaultTexts = new Dictionary<string, (string, string)>(StringComparer.Ordinal)
    {
        ["short"] = ("There is not enough free quantity for line {line}.", "مقدار آزاد کافی برای ردیف {line} وجود ندارد."),
        ["ambiguous"] = ("Several balance rows fit line {line} (rows {ids}); merge them first.",
            "چند ردیف موجودی با ردیف {line} جور است (ردیف‌های {ids})؛ ابتدا آن‌ها را یکی کنید."),
        ["noBalance"] = ("The balance row of line {line} was not found.", "ردیف موجودی ردیف {line} یافت نشد."),
        ["insufficient"] = ("The balance of line {line} does not cover {quantity}.", "موجودی ردیف {line} برای {quantity} کافی نیست."),
        ["negative"] = ("The quantity of line {line} cannot be negative.", "مقدار ردیف {line} نمی‌تواند منفی باشد."),
        ["overHeld"] = ("The quantity of line {line} ({quantity}) is more than what is held for it ({held}).",
            "مقدار ردیف {line} ({quantity}) از مقدار نگه‌داشته‌شده ({held}) بیشتر است."),
        ["overCap"] = ("Line {line} cannot go beyond {cap}.", "ردیف {line} نمی‌تواند از {cap} بیشتر شود."),
        ["nothing"] = ("There is nothing to take.", "مقداری برای برداشت وجود ندارد."),
        ["notLine"] = ("Line {line} does not belong to this record.", "ردیف {line} به این رکورد تعلق ندارد."),
        ["orphan"] = ("An older allocation of {item} cannot be given to one line; correct or release it first.",
            "یک تخصیص قدیمی {item} به یک ردیف یکتا قابل انتساب نیست؛ ابتدا آن را اصلاح یا آزاد کنید."),
    };

    public static bool IsKind(string? kind) => kind is not null && Kinds.Contains(kind);

    // ------------------------------------------------------------------ the pure parts (spec tests)

    /// <summary>One live allocation of a line: what it holds and what was consumed of it.</summary>
    public sealed record Held(int Id, int? Line, decimal Quantity, decimal Consumed)
    {
        public decimal Left => Quantity - Consumed;
    }

    /// <summary>Allocate: what a line still needs held: its quantity minus what its live allocations hold; never negative.</summary>
    public static decimal Needed(decimal target, IEnumerable<Held> held) => Math.Max(0m, target - held.Sum(h => h.Quantity));

    /// <summary>
    /// consume: how <paramref name="asked"/> is taken from the allocations of one line, oldest first. The problem is the text key of the refusal (negative,
    /// overHeld, overCap); a zero amount takes nothing without a problem.
    /// </summary>
    public static (IReadOnlyList<(Held Allocation, decimal Take)> Takes, string? Problem) Plan(decimal asked, decimal cap, decimal issued,
        IReadOnlyList<Held> held)
    {
        if (asked < 0) return ([], "negative");
        if (asked == 0) return ([], null);
        if (asked > held.Sum(h => h.Left)) return ([], "overHeld");
        if (issued + asked > cap) return ([], "overCap");
        var takes = new List<(Held, decimal)>();
        var left = asked;
        foreach (var h in held.OrderBy(h => h.Id))
        {
            if (left <= 0) break;
            var take = Math.Min(left, h.Left);
            if (take <= 0) continue;
            takes.Add((h, take));
            left -= take;
        }
        return (takes, null);
    }

    /// <summary>The status key of an allocation after a take (full when nothing is left) or after a release (full when something was consumed, else
    /// released).</summary>
    public static string StatusKey(decimal quantity, decimal consumed, bool released) => released ? (consumed > 0 ? "full" : "released")
        : (consumed >= quantity ? "full" : "partial");

    /// <summary>The text <paramref name="key"/> of the effect (its <c>texts</c>, else the engine's), with the placeholders filled.</summary>
    public static TranslatableText Text(JsonObject effect, string key, IReadOnlyDictionary<string, string?> fill)
    {
        var (en, fa) = DefaultTexts[key];
        if (effect["texts"]?[key] is JsonObject own)
        {
            en = Str(own["en"]) ?? Str(own["fa"]) ?? en;
            fa = Str(own["fa"]) ?? Str(own["en"]) ?? fa;
        }
        foreach (var (name, value) in fill)
        {
            en = en.Replace("{" + name + "}", value ?? "", StringComparison.Ordinal);
            fa = fa.Replace("{" + name + "}", value ?? "", StringComparison.Ordinal);
        }
        return Msg(en, fa);
    }

    // ------------------------------------------------------------------ the run

    private sealed record Run(IServiceProvider Services, PEMSDbContext Db, RecordTypeRegistry Registry, JsonObject Effect, RecordType Type, int Id,
        Dictionary<string, object?> Record,
        ActionInvocation Invocation, Dictionary<string, object?> User, CancellationToken Ct)
    {
        public Dictionary<string, object?> Context(Dictionary<string, object?>? line, Dictionary<string, object?>? allocation,
            Dictionary<string, object?>? balance, decimal? quantity) => new(StringComparer.Ordinal)
        {
            ["record"] = Record, ["line"] = line, ["allocation"] = allocation, ["balance"] = balance, ["user"] = User, ["quantity"] = quantity,
            ["posted"] = Invocation.Values.AsRoot(),
        };

        public ActionOutcome Refuse(string key, params (string Name, object? Value)[] fill)
            => ActionOutcome.Refused(Text(Effect, key, fill.ToDictionary(f => f.Name, f => Shown(f.Value), StringComparer.Ordinal)));
    }

    private static readonly ActionOutcome NotSetUp = ActionOutcome.Refused(Msg("The workflow is not set up.", "گردش‌کار درست تنظیم نشده است."));

    private static string? Shown(object? value) => value switch
    {
        null => null,
        decimal d => d.ToString("0.####", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };

    private static decimal Number(object? value) => value is null or DBNull ? 0m : Convert.ToDecimal(value, CultureInfo.InvariantCulture);

    private static int? Whole(object? value) => value is null or DBNull ? null : Convert.ToInt32(value, CultureInfo.InvariantCulture);

    private static object? Evaluate(string expression, Dictionary<string, object?> roots)
        => ExpressionCompiler.Compile(expression, Roots).Evaluate(new ExpressionContext(roots, Clock.Now));

    /// <summary>One effect of these kinds inside the step's transaction; null when it is done, else the refusal (the step is undone).</summary>
    public static async Task<ActionOutcome?> RunAsync(IServiceProvider services, PEMSDbContext db, RecordType type, int id, Dictionary<string, object?> row,
        RecordField statusField, JsonObject effect,
        ActionInvocation invocation, CancellationToken ct)
    {
        var record = row.ToDictionary(r => r.Key, r => r.Value is DBNull ? null : r.Value, StringComparer.Ordinal);
        var user = (await FlowUser.ForAsync(db, invocation.UserName, invocation.Roles, ["employee"], ct)).Root();
        var run = new Run(services, db, services.GetRequiredService<RecordTypeRegistry>(), effect, type, id, record, invocation, user, ct);
        try
        {
            return Str(effect["kind"]) switch
            {
                "allocate" => await AllocateAsync(run),
                "consume" => await ConsumeAsync(run),
                "release" => await ReleaseAsync(run),
                "settle" => await SettleAsync(run, row, statusField),
                _ => NotSetUp,
            };
        }
        catch (ExpressionException) { return ActionOutcome.Refused(Msg("A value of this step could not be worked out.", "یک مقدار این گام قابل محاسبه نبود."));
            }
        catch (GridQueryException) { return NotSetUp; }
    }

    private static async Task<RecordType?> ModelAsync(Run run, JsonNode? spec)
        => await run.Registry.GetAsync(Str(spec?["model"]), run.Ct) is { IsModel: true } model ? model : null;

    /// <summary>The child rows of the record (their where, by id), at most <see cref="MaxLines"/>; null when the lines are not set up or too many.</summary>
    private static async Task<(RecordType Model, List<Dictionary<string, object?>> Rows)?> LinesAsync(Run run, JsonObject? spec, bool filtered = true)
    {
        if (await ModelAsync(run, spec) is not { } model || Str(spec?["parent"]) is not { } parent || model.Field(parent) is null) return null;
        var parameters = new List<object?>();
        var filter = new RecordFilter(model, parameters);
        if (filtered) filter.Fixed(spec?["where"] as JsonObject, run.Invocation.UserName);
        filter.Add(RecordSql.Column(model, parent) + " = " + filter.Param(run.Id));
        var rows = await RowsAsync(run, model, filter.Sql, parameters, MaxLines + 1);
        return rows.Count > MaxLines ? null : (model, rows);
    }

    private static async Task<List<Dictionary<string, object?>>> RowsAsync(Run run, RecordType model, string where, List<object?> parameters, int top)
    {
        var names = RecordFields.All(model);
        var rows = await RecordDb.RowsAsync(run.Db,
            $"SELECT TOP ({top.ToString(CultureInfo.InvariantCulture)}) {string.Join(", ", names.Select(n => RecordSql.Column(model, n)))} FROM "
            + $"{RecordSql.Quoted(model.Key)}{where} ORDER BY {RecordSql.Sys(model, "id")};",
            parameters, names, run.Ct);
        foreach (var r in rows)
            foreach (var name in r.Keys.ToList())
                if (r[name] is DBNull) r[name] = null;
        return rows;
    }

    private sealed record AllocationSpec(RecordType Model, string Line, string Parent, string Quantity, string Consumed, string Status,
        IReadOnlyDictionary<string, string> Statuses, JsonObject? Values)
    {
        public Held Of(Dictionary<string, object?> row)
            => new(Whole(row["id"]) ?? 0, Whole(row.GetValueOrDefault(Line)), Number(row.GetValueOrDefault(Quantity)), Number(row.GetValueOrDefault(Consumed)));
    }

    private static async Task<AllocationSpec?> AllocationAsync(Run run)
    {
        if (run.Effect["allocation"] is not JsonObject spec || await ModelAsync(run, spec) is not { } model) return null;
        var names = new[] { "line", "parent", "quantity", "consumed", "status" }.Select(n => Str(spec[n])).ToArray();
        if (names.Any(n => n is null || model.Field(n) is null)) return null;
        var statuses = new[] { "active", "partial", "full", "released" }.ToDictionary(s => s, s => Str(spec["statuses"]?[s]) ?? "", StringComparer.Ordinal);
        return statuses.Values.Any(v => v.Length == 0) ? null
            : new AllocationSpec(model, names[0]!, names[1]!, names[2]!, names[3]!, names[4]!, statuses, spec["values"] as JsonObject);
    }

    /// <summary>The allocations of the record (by its id or by one of its lines) in the given statuses, oldest first.</summary>
    private static async Task<List<Dictionary<string, object?>>> AllocationsAsync(Run run, AllocationSpec spec, IReadOnlyList<int> lineIds, bool byParent,
        IReadOnlyList<string> statuses, bool not)
    {
        var parameters = new List<object?>();
        var filter = new RecordFilter(spec.Model, parameters);
        var lines = lineIds.Count == 0 ? null : $"{RecordSql.Column(spec.Model, spec.Line)} IN ({string.Join(", ", lineIds.Select(i => filter.Param(i)))})";
        var parent = byParent ? $"{RecordSql.Column(spec.Model, spec.Parent)} = {filter.Param(run.Id)}" : null;
        if (lines is null && parent is null) return [];
        filter.Add("(" + string.Join(" OR ", new[] { parent, lines }.OfType<string>()) + ")");
        filter.Add($"{RecordSql.Column(spec.Model, spec.Status)} {(not ? "NOT IN" : "IN")} ({string.Join(", ", statuses.Select(s => filter.Param(s)))})");
        return await RowsAsync(run, spec.Model, filter.Sql, parameters, MaxLines * 4);
    }

    /// <summary>The one balance row the effect's match and where find for this context; a refusal when several fit; (null, null) when none does.</summary>
    private static async Task<(RecordType? Model, Dictionary<string, object?>? Row, ActionOutcome? Refused)> BalanceAsync(Run run,
        Dictionary<string, object?> context, object? lineId)
    {
        if (run.Effect["balance"] is not JsonObject spec || await ModelAsync(run, spec) is not { } model || spec["match"] is not JsonObject match)
            return (null, null, NotSetUp);
        var parameters = new List<object?>();
        var filter = new RecordFilter(model, parameters);
        filter.Fixed(spec["where"] as JsonObject, run.Invocation.UserName);
        foreach (var (name, expression) in match)
        {
            if (model.Field(name) is not { } field || Str(expression) is not { } text) return (null, null, NotSetUp);
            var value = Evaluate(text, context);
            var converted = value is null ? null : RecordValues.Convert(field, Shown(value), run.Invocation.UserName);
            if (converted is EntityJson.NotConvertible) return (null, null, NotSetUp);
            filter.Equal(name, converted);
        }
        var rows = await RowsAsync(run, model, filter.Sql, parameters, 20);
        if (rows.Count > 1) return (model, null, run.Refuse("ambiguous", ("line", lineId), ("ids", string.Join(", ", rows.Select(r => Shown(r["id"]))))));
        return (model, rows.FirstOrDefault(), null);
    }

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
        var where = new List<string> { $"{RecordSql.Sys(model, "id")} = @p0" };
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
        await RecordAudit.UpdateAsync(run.Db, run.Type, $"{column} = @p0", $"{RecordSql.Sys(run.Type, "id")} = @p1", [stored, run.Id],
            new Dictionary<string, object?>(StringComparer.Ordinal) { [statusField.Name] = to }, run.Invocation.UserName, run.Ct);
        row[statusField.Name] = to;
        return null;
    }
}
