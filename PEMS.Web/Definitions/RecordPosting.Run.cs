using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// the run of a posting: its lines, and each leg over its balance row and its ledger
public static partial class RecordPosting
{
    /// <summary>
    /// What every leg of one posting shares; <c>Ledgers</c> takes the ids of the ledger rows that are written (null when nobody asks for them).
    /// </summary>
    private sealed record Run(IServiceProvider Services, PEMSDbContext Db, RecordTypeRegistry Registry, ActionInvocation Invocation,
        DateTime Now, List<int>? Ledgers, CancellationToken Ct)
    {
        /// <summary>What a refusal may not show, by root.</summary>
        public Dictionary<string, IReadOnlySet<string>> Hidden { get; } = new(StringComparer.Ordinal);
    }

    /// <summary>
    /// Runs the posting <paramref name="spec"/> for <paramref name="record"/> of <paramref name="type"/> (null: none) inside the caller's transaction. Null
    /// when everything was written, else the refusal (the caller undoes the transaction).
    /// </summary>
    internal static async Task<ActionOutcome?> RunAsync(IServiceProvider services, PEMSDbContext db, JsonObject spec, RecordType? type, int? recordId,
        IReadOnlyDictionary<string, object?>? record, ActionInvocation invocation, CancellationToken ct, List<int>? ledgers = null)
    {
        try { return await PostAsync(services, db, spec, type, recordId, record, invocation, ledgers, ct); }
        catch (ExpressionException e) { return BrokenConditions.Refused(services, e, $"a posting of {type?.Key ?? "an action"}", recordId); }
    }

    private static async Task<ActionOutcome?> PostAsync(IServiceProvider services, PEMSDbContext db, JsonObject spec, RecordType? type, int? recordId,
        IReadOnlyDictionary<string, object?>? record, ActionInvocation invocation, List<int>? ledgers, CancellationToken ct)
    {
        var run = new Run(services, db, services.GetRequiredService<RecordTypeRegistry>(), invocation, Clock.Now, ledgers, ct);
        var user = await FlowUser.ForAsync(db, invocation.UserName, invocation.Roles, Texts(spec), ct);
        var shownRecord = Shown(record);
        if (recordId is { } rid) shownRecord["id"] = rid;
        var head = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["record"] = shownRecord,
            ["posted"] = invocation.Values.AsRoot(),
            ["user"] = user.Root(),
        };
        if (type is not null) run.Hidden["record"] = await RefusalTexts.HiddenAsync(services, type, ct);
        if (Refused(spec["refuse"], head, run.Now, run.Hidden) is { } refusedHead) return ActionOutcome.Refused(refusedHead);

        var lines = new List<Dictionary<string, object?>?> { null };
        if (spec["each"] is JsonObject each)
        {
            var (read, notRead) = await LinesAsync(run, each, shownRecord);
            if (notRead is not null) return notRead;
            lines = read;
        }
        foreach (var line in lines)
        {
            var roots = new Dictionary<string, object?>(head, StringComparer.Ordinal);
            if (line is not null) roots["line"] = Shown(line);
            foreach (var leg in (spec["legs"] as JsonArray ?? []).OfType<JsonObject>())
                if (await LegAsync(run, leg, roots) is { } refused) return refused;
        }
        return null;
    }

    /// <summary>The rows of <c>each</c>, by id: its where, and its match to the fields of the record.</summary>
    private static async Task<(List<Dictionary<string, object?>?> Lines, ActionOutcome? Refused)> LinesAsync(Run run, JsonObject each,
        Dictionary<string, object?> shownRecord)
    {
        if (await run.Registry.GetAsync(Str(each["model"]), run.Ct) is not { } type) return ([], NotSetUp());
        run.Hidden["line"] = await RefusalTexts.HiddenOfAsync(run.Services, run.Db, type, null, run.Invocation.UserName, run.Ct);
        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        filter.Fixed(each["where"] as JsonObject, run.Invocation.UserName);
        foreach (var (theirs, mine) in each["match"] as JsonObject ?? [])
        {
            if (RecordFields.Of(type, theirs) is null) return ([], NotSetUp());
            filter.Equal(theirs, shownRecord.GetValueOrDefault(Str(mine) ?? ""));
        }
        var names = RecordFields.All(type);
        var columns = string.Join(", ", names.Select(n => RecordSql.Column(type, n)));
        var sql = $"SELECT TOP ({(MaxLines + 1).ToString(CultureInfo.InvariantCulture)}) {columns} "
            + $"FROM {RecordSql.Quoted(type.Key)}{filter.Sql} ORDER BY {RecordSql.Sys(type, "id")};";
        var rows = await RecordDb.RowsAsync(run.Db, sql, parameters, names, run.Ct);
        if (rows.Count > MaxLines)
            return ([], ActionOutcome.Refused(Msg(
                $"This posting has more than {MaxLines} lines; it is refused.", $"این ثبت بیش از {MaxLines} ردیف دارد؛ پذیرفته نشد.")));
        return (rows.Cast<Dictionary<string, object?>?>().ToList(), null);
    }

    private static IEnumerable<string?> Texts(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => Texts(p.Value)),
        JsonArray a => a.SelectMany(Texts),
        JsonValue v when v.GetValueKind() == JsonValueKind.String => [v.GetValue<string>()],
        _ => [],
    };

    /// <summary>A new row as the defaults of its model fill it.</summary>
    private static Dictionary<string, object?> WithDefaults(RecordType type, string? userName)
    {
        var row = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var f in type.Fields.Where(f => f.Default is not null))
        {
            var value = RecordValues.Default(f, f.Default, userName);
            if (value is not EntityJson.NotConvertible) row[f.Name] = value;
        }
        return row;
    }

    /// <summary>A new balance row with its key and the defaults of its model; the refusal when it was not made.</summary>
    private static async Task<(int? Id, ActionOutcome? Refused)> NewBalanceAsync(Run run, RecordType type, Dictionary<string, object?> key)
    {
        var fresh = WithDefaults(type, run.Invocation.UserName);
        foreach (var (name, value) in key) fresh[name] = value;
        var refused = await RecordWrites.CreateAsync(run.Services, run.Db, type, fresh, run.Invocation.UserName, run.Invocation.Roles, null, run.Ct);
        return (refused is null ? RecordLookups.Id(fresh.GetValueOrDefault("id")) : null, refused);
    }

    private static async Task<ActionOutcome?> LegAsync(Run run, JsonObject leg, Dictionary<string, object?> roots)
    {
        var user = run.Invocation.UserName;
        var allowed = roots.Keys.ToList();
        var context = new ExpressionContext(roots, run.Now);
        if (Str(leg["when"]) is { } when && !ExpressionCompiler.Compile(when, allowed).EvaluateCondition(context)) return null;
        if (await run.Registry.GetAsync(Str(leg["balance"]), run.Ct) is not { IsModel: true } type) return NotSetUp();
        var (key, badKey) = KeyOf(leg, type, allowed, context, user);
        if (badKey is not null) return badKey;
        var (id, balance, notFound) = await BalanceAsync(run, leg, type, key);
        if (notFound is not null) return notFound;
        IReadOnlyDictionary<string, object?> before = balance ?? new Dictionary<string, object?>(StringComparer.Ordinal);

        // the change, then the refusals over balance, after and delta
        var (changes, delta, problem) = Change(leg, type, before, roots, user, run.Now);
        if (changes is null)
            return ActionOutcome.Refused(Msg($"The value of '{problem}' could not be worked out.", $"مقدار «{problem}» قابل محاسبه نبود."));
        var after = new Dictionary<string, object?>(before, StringComparer.Ordinal);
        foreach (var (name, value) in changes) after[name] = value;
        var legRoots = new Dictionary<string, object?>(roots, StringComparer.Ordinal)
        {
            ["balance"] = Shown(before), ["after"] = Shown(after), ["delta"] = delta,
        };
        if (Refused(leg["refuse"], legRoots, run.Now) is not null)
            return ActionOutcome.Refused(Refused(leg["refuse"], legRoots, run.Now, await UnreadAsync(run, type, id))!);
        if (id is not { } rowId)
            return ActionOutcome.Refused(leg["missing"] is JsonObject missing ? Message(missing, legRoots, await UnreadAsync(run, type, id))
                : Msg($"There is no row of {type.Key} for this posting.", $"ردیفی از {type.Key} برای این ثبت وجود ندارد."));
        if (changes.Count == 0) return null;   // nothing changes: no write, no ledger row

        if (Str(leg["stamp"]) is { } stamp)
        {
            if (type.Field(stamp) is not { Type: "date" or "datetime" }) return NotSetUp();
            changes[stamp] = run.Now;
        }
        if (await RecordWrites.UpdateAsync(run.Services, run.Db, type, rowId, before, changes, user, run.Ct) is { } unwritten) return unwritten;
        return leg["ledger"] is JsonObject ledger ? await LedgerAsync(run, ledger, legRoots) : null;
    }

    /// <summary>The key of the balance row a leg posts to: each field of <c>key</c> with the value of its expression.</summary>
    private static (Dictionary<string, object?> Key, ActionOutcome? Refused) KeyOf(JsonObject leg, RecordType type, List<string> allowed,
        ExpressionContext context, string? userName)
    {
        var key = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (slug, node) in leg["key"] as JsonObject ?? [])
        {
            if ((slug == RowId ? RecordFields.Of(type, slug) : type.Field(slug)) is not { } field || Str(node) is not { } expression)
                return (key, NotSetUp());
            var value = RecordValues.ConvertHeld(field, Text(ExpressionCompiler.Compile(expression, allowed).Evaluate(context)), userName);
            if (value is EntityJson.NotConvertible) return (key, ActionOutcome.Refused(RefusalTexts.NotValid));
            key[slug] = value;
        }
        return (key, null);
    }

    /// <summary>The one balance row of the key, made when the leg says <c>create</c>; without a row and without a refusal when there is none.</summary>
    private static async Task<(int? Id, Dictionary<string, object?>? Row, ActionOutcome? Refused)> BalanceAsync(Run run, JsonObject leg, RecordType type,
        Dictionary<string, object?> key)
    {
        var (sql, parameters) = FindSql(type, key, On(leg["activeOnly"]));
        var ids = (await RecordDb.RowsAsync(run.Db, sql, parameters, ["id"], run.Ct)).Select(r => RecordDb.IdOf(r)).ToList();
        if (ids.Count > 1) return (null, null, ActionOutcome.Refused(Ambiguous(type, ids)));
        int? id = ids.Count == 1 ? ids[0] : null;
        if (id is null && On(leg["create"]))
        {
            (id, var uncreated) = await NewBalanceAsync(run, type, key);
            if (id is null) return (null, null, uncreated ?? NotSetUp());
        }
        if (id is not { } found) return (null, null, null);
        var row = await RecordFields.RowAsync(run.Db, type, found, run.Ct);
        return (id, row, row is null ? NotSetUp() : null);
    }

    /// <summary>What a refusal of a leg may not show: the hidden fields of the posting and those of the balance.</summary>
    private static async Task<Dictionary<string, IReadOnlySet<string>>> UnreadAsync(Run run, RecordType type, int? id)
    {
        var unread = await RefusalTexts.HiddenOfAsync(run.Services, run.Db, type, id, run.Invocation.UserName, run.Ct);
        return new(run.Hidden, StringComparer.Ordinal) { ["balance"] = unread, ["after"] = unread, ["delta"] = unread };
    }

    /// <summary>The ledger row of a leg: the defaults of its model, then its <c>values</c> over the roots of the leg.</summary>
    private static async Task<ActionOutcome?> LedgerAsync(Run run, JsonObject ledger, Dictionary<string, object?> legRoots)
    {
        var user = run.Invocation.UserName;
        if (await run.Registry.GetAsync(Str(ledger["model"]), run.Ct) is not { IsModel: true } type) return NotSetUp();
        var entry = WithDefaults(type, user);
        var context = new ExpressionContext(legRoots, run.Now);
        var allowed = legRoots.Keys.ToList();
        foreach (var (slug, node) in ledger["values"] as JsonObject ?? [])
        {
            if (type.Field(slug) is not { } field || Str(node) is not { } expression) return NotSetUp();
            var value = RecordValues.Convert(field, Text(ExpressionCompiler.Compile(expression, allowed).Evaluate(context)), user);
            if (value is EntityJson.NotConvertible)
                return ActionOutcome.Refused(Msg($"The value of '{slug}' does not fit its field.", $"مقدار «{slug}» با فیلد خود جور نیست."));
            entry[slug] = value;
        }
        if (await RecordWrites.CreateAsync(run.Services, run.Db, type, entry, user, run.Invocation.Roles, null, run.Ct) is { } unlogged) return unlogged;
        // the ledger rows written, for the step's answer (record.post returns the last as "ledger")
        if (run.Ledgers is not null && RecordLookups.Id(entry.GetValueOrDefault("id")) is { } ledgerId) run.Ledgers.Add(ledgerId);
        return null;
    }
}
