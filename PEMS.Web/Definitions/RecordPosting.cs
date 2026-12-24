using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1): a quantity posting. One object, used as the parameters of the action handler "record.post" and as the "post" of a flow effect { "kind": "post", "post": { ... } }:
//   { "recordType": "shop.order",                                  action only: the record the posted id names (read under its read right and row access); the root `record`
//     "refuse": [ { "when": "number(posted.quantity) <= 0", "message": { "fa": "...", "en": "..." } } ],     checked before any leg, over record, posted and user
//     "each":   { "model": "shop.order-line", "match": { "order": "id" }, "where": { "is-active": true } },   the legs run once per matched row (the root `line`), in the order of their ids
//     "legs": [ { "when": "line['accepted'] > 0",                  the leg is left out when it does not hold
//                 "balance": "shop.stock",                         the model of the balance rows
//                 "key": { "item": "line.item", "store": "record.store", "bin": "line.bin" },   the ONE balance row: its fields equal to these values (an empty value: the field is empty)
//                                                                  SCRUM-1350: the name "id" is the id of the row itself (a posting on one known row; it goes with no "create")
//                 "activeOnly": true,                              only an active row is the balance row
//                 "create": true,                                  no such row: a new one (the model's defaults, the key values) through the create pipeline
//                 "add": { "on-hand": "line['accepted']" },        the field becomes its value plus this number
//                 "set": { "on-hand": "number(posted.counted)" },  the field becomes this value
//                 "stamp": "last-updated",                         a date field of the balance row that takes the time of the posting
//                 "refuse": [ { "when": "after['on-hand'] < after['reserved']", "message": { "fa": "... {balance.reserved}", "en": "..." } } ],
//                 "missing": { "fa": "...", "en": "..." },         the refusal when there is no balance row and the leg does not create one (after the refuse list, where balance is empty)
//                 "ledger": { "model": "shop.movement", "values": { "item": "line.item", "quantity": "delta['on-hand']", "type": "'Receipt'" } } } ] }
// Expressions read the roots record, posted (the values of the request), user (name, roles, employee, discipline), line, and inside a leg balance (the row before), after (the row as it
// will be) and delta (after minus before, for the fields of add and set that are numbers). A message takes {root.field} and {= expression}.
// Rules of the part: the balance row is read with an update lock that holds its key range until the commit, so two postings of one key never count from the same quantity (no retry is
// needed) and never create two rows; several rows for one key refuse the posting and name their ids (the engine never picks or sums them); a leg whose add and set change nothing writes
// nothing (no ledger row); every write goes through the record pipeline (rules, unique, audit); the whole posting is one transaction, a refusal undoes all of it.

public static class RecordPosting
{
    public const string Kind = "post";
    public const int MaxLegs = 6, MaxKey = 6, MaxRefuse = 8, MaxLines = 500, MaxCandidates = 5;
    /// <summary>SCRUM-1350: the name of the row's own id in the key of a leg.</summary>
    public const string RowId = "id";
    public static readonly IReadOnlyCollection<string> HeadRoots = ["record", "posted", "user"];
    public static readonly IReadOnlyCollection<string> LineRoots = ["record", "posted", "user", "line"];
    public static readonly IReadOnlyCollection<string> LegRoots = ["record", "posted", "user", "line", "balance", "after", "delta"];
    private static readonly CatalogInputs Properties = CatalogInputs.Of("posting");
    private static readonly CatalogInputs LegProperties = CatalogInputs.Of("posting.leg");

    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));
    private static ActionOutcome NotSetUp() => ActionOutcome.Refused(Msg("The posting is not set up.", "ثبت مقدار درست تنظیم نشده است."));

    // ---- the check of the definition

    public static void Check(JsonNode? node, string at, List<DefinitionFieldError> errors, bool action)
    {
        if (node is not JsonObject spec) { errors.Add(new(at, "required", "Def_Err_Required", "A posting is an object { refuse, each, legs }.")); return; }
        foreach (var p in spec) if (!Properties.Contains(p.Key) || (p.Key == "recordType" && !action)) errors.Add(new($"{at}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a posting."));
        if (action && spec["recordType"] is { } rt && !RecordSql.IsTypeKey(EntityJson.Str(rt))) errors.Add(new(at + "/recordType", "invalid-name", "Def_Err_Key", "recordType is the model of the record the posted id names."));
        var hasLine = spec["each"] is not null;
        if (spec["refuse"] is { } refuse) Refusals(refuse, at + "/refuse", HeadRoots, errors);
        if (spec["each"] is { } eachNode)
        {
            if (eachNode is not JsonObject each || !RecordSql.IsTypeKey(EntityJson.Str(each["model"])) || each["match"] is not JsonObject { Count: > 0 } match
                || match.Any(m => !RecordSql.IsName(m.Key) || !RecordSql.IsName(EntityJson.Str(m.Value))) || each.Any(p => !CatalogInputs.Of("posting.each").Contains(p.Key)))
                errors.Add(new(at + "/each", "wrong-type", "Def_Err_Type", "each is { model, match, where }: the rows of a model whose fields (match) hold the fields of the record (id for its id)."));
            else if (each["where"] is { } where && !RecordFilter.IsWhere(where)) errors.Add(new(at + "/each/where", "wrong-type", "Def_Err_Type", RecordFilter.WhereShape));
        }
        if (spec["legs"] is not JsonArray legs || legs.Count is 0 or > MaxLegs) { errors.Add(new(at + "/legs", "required", "Def_Err_Required", $"legs is a list of 1 to {MaxLegs} legs.")); return; }
        var roots = hasLine ? LineRoots : HeadRoots;
        for (var i = 0; i < legs.Count; i++)
        {
            var l = $"{at}/legs/{i}";
            if (legs[i] is not JsonObject leg) { errors.Add(new(l, "wrong-type", "Def_Err_Type", "A leg is an object.")); continue; }
            foreach (var p in leg) if (!LegProperties.Contains(p.Key)) errors.Add(new($"{l}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a leg."));
            if (!RecordSql.IsTypeKey(EntityJson.Str(leg["balance"]))) errors.Add(new(l + "/balance", "required", "Def_Err_Required", "A leg names the model of its balance rows (balance)."));
            if (leg["when"] is { } when) Expression(when, l + "/when", roots, errors);
            if (leg["key"] is not JsonObject key || key.Count is 0 or > MaxKey) errors.Add(new(l + "/key", "required", "Def_Err_Required", $"key is 1 to {MaxKey} fields of the balance model, each to an expression: the one balance row."));
            else Expressions(key, l + "/key", roots, errors);
            if (leg["key"]?[RowId] is not null && leg["create"] is JsonValue made && made.TryGetValue<bool>(out var creating) && creating) errors.Add(new(l + "/create", "wrong-type", "Def_Err_Type", "A key that names the row by its id finds a row; it never creates one."));
            foreach (var flag in new[] { "activeOnly", "create" })
                if (leg[flag] is { } f && !(f is JsonValue fv && fv.TryGetValue<bool>(out _))) errors.Add(new($"{l}/{flag}", "wrong-type", "Def_Err_Type", flag + " is true or false."));
            var legRoots = hasLine ? LegRoots : LegRoots.Where(r => r != "line").ToList();
            var changes = 0;
            foreach (var name in new[] { "add", "set" })
            {
                if (leg[name] is null) continue;
                if (leg[name] is not JsonObject { Count: > 0 } map) { errors.Add(new($"{l}/{name}", "wrong-type", "Def_Err_Type", name + " is an object: a field of the balance model to an expression.")); continue; }
                changes += map.Count;
                Expressions(map, $"{l}/{name}", roots.Append("balance").ToList(), errors);
            }
            if (changes == 0) errors.Add(new(l + "/add", "required", "Def_Err_Required", "A leg changes its balance row: add or set."));
            if (leg["add"] is JsonObject added && leg["set"] is JsonObject set && added.Any(a => set.ContainsKey(a.Key))) errors.Add(new(l + "/set", "wrong-type", "Def_Err_Type", "A field is in add or in set, not in both."));
            if (leg["stamp"] is { } stamp && !RecordSql.IsName(EntityJson.Str(stamp))) errors.Add(new(l + "/stamp", "invalid-name", "Def_Err_Key", "stamp is a date field of the balance model."));
            if (leg["refuse"] is { } legRefuse) Refusals(legRefuse, l + "/refuse", legRoots, errors);
            if (leg["missing"] is { } missing) DataSourceDefinitionKind.CheckLabel(missing, l + "/missing", errors);
            if (leg["ledger"] is { } ledgerNode)
            {
                if (ledgerNode is not JsonObject ledger || !RecordSql.IsTypeKey(EntityJson.Str(ledger["model"])) || ledger["values"] is not JsonObject { Count: > 0 } values || ledger.Any(p => !CatalogInputs.Of("posting.ledger").Contains(p.Key)))
                    errors.Add(new(l + "/ledger", "wrong-type", "Def_Err_Type", "ledger is { model, values }: the row written for the change, a field of that model to an expression."));
                else Expressions(values, l + "/ledger/values", legRoots, errors);
            }
        }
    }

    private static void Expression(JsonNode? node, string at, IReadOnlyCollection<string> roots, List<DefinitionFieldError> errors)
    {
        if (EntityJson.Str(node) is not { Length: > 0 and <= 2000 } expression) errors.Add(new(at, "wrong-type", "Def_Err_Type", "An expression is a text of at most 2000 characters over " + string.Join(", ", roots) + "."));
        else if (!ExpressionCompiler.TryCompile(expression, out _, out var error, roots)) errors.Add(new(at, error!.Code, "Def_Err_Expression", error.Message));
    }

    private static void Expressions(JsonObject map, string at, IReadOnlyCollection<string> roots, List<DefinitionFieldError> errors)
    {
        foreach (var (field, node) in map)
        {
            if (!RecordSql.IsName(field)) errors.Add(new($"{at}/{field}", "invalid-name", "Def_Err_Key", "A field is named by its slug."));
            else Expression(node, $"{at}/{field}", roots, errors);
        }
    }

    private static void Refusals(JsonNode node, string at, IReadOnlyCollection<string> roots, List<DefinitionFieldError> errors)
    {
        if (node is not JsonArray list || list.Count is 0 or > MaxRefuse) { errors.Add(new(at, "wrong-type", "Def_Err_Type", $"refuse is a list of 1 to {MaxRefuse} {{ when, message }}.")); return; }
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] is not JsonObject rule || rule.Any(p => !CatalogInputs.Of("posting.refusal").Contains(p.Key)) || rule["message"] is null) { errors.Add(new($"{at}/{i}", "wrong-type", "Def_Err_Type", "A refusal is { when, message }: an expression and its text in fa and en.")); continue; }
            Expression(rule["when"], $"{at}/{i}/when", roots, errors);
            RefusalTexts.Check(rule["message"], $"{at}/{i}/message", roots, errors);
        }
    }

    // ---- pure parts (tested without a database)

    /// <summary>The values a root shows to an expression (a date as its ISO text, no DBNull).</summary>
    public static Dictionary<string, object?> Shown(IReadOnlyDictionary<string, object?>? row)
        => (row ?? new Dictionary<string, object?>()).ToDictionary(r => r.Key, r => RecordValues.Shown(r.Value), StringComparer.Ordinal);

    /// <summary>A number an expression answered; null when it is none.</summary>
    public static decimal? Number(object? value) => value switch
    {
        null or bool => null,
        decimal d => d,
        string s => decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) ? parsed : null,
        IConvertible c => TryDecimal(c),
        _ => null,
    };

    private static decimal? TryDecimal(IConvertible value)
    {
        try { return value.ToDecimal(CultureInfo.InvariantCulture); }
        catch (Exception e) when (e is FormatException or InvalidCastException or OverflowException) { return null; }
    }

    /// <summary>What an expression answered as the text a field converts (<see cref="RecordValues.Convert"/>).</summary>
    public static string? Text(object? result) => result switch
    {
        null => null,
        bool b => b ? "true" : "false",
        DateTime d => d.ToString("s", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => result.ToString(),
    };

    /// <summary>
    /// The change of one leg: the fields of <c>add</c> (the stored number plus the value) and <c>set</c> (the value) that differ from <paramref name="balance"/> (the row before; empty when there
    /// is none), and their numeric differences. Null with the name of the field whose value cannot be worked out or is no number where one is needed.
    /// </summary>
    public static (Dictionary<string, object?>? Changes, Dictionary<string, object?> Delta, string? Problem) Change(JsonObject leg, RecordType type, IReadOnlyDictionary<string, object?> balance,
        IReadOnlyDictionary<string, object?> roots, string? userName, DateTime now)
    {
        var changes = new Dictionary<string, object?>(StringComparer.Ordinal);
        var delta = new Dictionary<string, object?>(StringComparer.Ordinal);
        var context = new ExpressionContext(new Dictionary<string, object?>(roots, StringComparer.Ordinal) { ["balance"] = Shown(balance) }, now);
        var allowed = roots.Keys.Append("balance").ToList();
        foreach (var (name, adds) in new[] { ("add", true), ("set", false) })
            foreach (var (slug, node) in leg[name] as JsonObject ?? [])
            {
                if (type.Field(slug) is not { } field || field.Rollup is not null || EntityJson.Str(node) is not { } expression) return (null, delta, slug);
                object? result;
                try { result = ExpressionCompiler.Compile(expression, allowed).Evaluate(context); }
                catch (ExpressionException) { return (null, delta, slug); }
                var before = balance.GetValueOrDefault(slug) is DBNull ? null : balance.GetValueOrDefault(slug);
                if (adds)
                {
                    if (Number(result) is not { } amount) return (null, delta, slug);
                    result = (Number(before) ?? 0m) + amount;
                }
                var value = RecordValues.Convert(field, Text(result), userName);
                if (value is EntityJson.NotConvertible) return (null, delta, slug);
                if (Number(value) is { } after && value is not string)
                {
                    var was = Number(before) ?? 0m;
                    if (after == was && before is not null) continue;
                    delta[slug] = after - was;
                }
                else if (Equals(value, before)) continue;
                changes[slug] = value;
            }
        return (changes, delta, null);
    }

    /// <summary>The first refusal of <paramref name="rules"/> that holds over <paramref name="roots"/>, its message filled; null when none holds (a when that cannot be worked out holds: the posting stops).</summary>
    public static TranslatableText? Refused(JsonNode? rules, IReadOnlyDictionary<string, object?> roots, DateTime now, IReadOnlyDictionary<string, IReadOnlySet<string>>? hidden = null)
    {
        foreach (var rule in (rules as JsonArray ?? []).OfType<JsonObject>())
        {
            bool holds;
            try { holds = ExpressionCompiler.Compile(EntityJson.Str(rule["when"]) ?? "", roots.Keys.ToList()).EvaluateCondition(new ExpressionContext(roots, now)); }
            catch (ExpressionException) { holds = true; }
            if (holds) return Message(rule["message"], roots, hidden);
        }
        return null;
    }

    /// <summary>A text of the definition in fa and en with its slots filled from the roots (<see cref="RefusalTexts.Fill"/>); <paramref name="hidden"/> are the names the reader may not read.</summary>
    public static TranslatableText Message(JsonNode? message, IReadOnlyDictionary<string, object?> roots, IReadOnlyDictionary<string, IReadOnlySet<string>>? hidden = null)
    {
        var o = message as JsonObject;
        var en = EntityJson.Str(o?["en"]) ?? EntityJson.Str(o?["fa"]) ?? "The posting was refused.";
        var fa = EntityJson.Str(o?["fa"]) ?? EntityJson.Str(o?["en"]) ?? "ثبت مقدار پذیرفته نشد.";
        return RefusalTexts.Fill(Msg(en, fa), roots, "record", hidden);
    }

    /// <summary>The read of the balance row of a key, with the update lock that holds the key range until the commit: at most <see cref="MaxCandidates"/> ids, in their order.</summary>
    public static (string Sql, List<object?> Parameters) FindSql(RecordType type, IReadOnlyDictionary<string, object?> key, bool activeOnly)
    {
        var parameters = new List<object?>();
        var conditions = key.Select(k =>
        {
            if (k.Value is null or "") return RecordSql.Column(type, k.Key) + " IS NULL";
            parameters.Add(k.Value);
            return $"{RecordSql.Column(type, k.Key)} = @p{(parameters.Count - 1).ToString(CultureInfo.InvariantCulture)}";
        }).ToList();
        if (activeOnly && RecordFields.Of(type, RecordSql.SystemName(type, "isActive")) is not null) conditions.Add(RecordSql.Sys(type, "isActive") + " = 1");
        var id = RecordSql.Sys(type, "id");
        return ($"SELECT TOP ({MaxCandidates.ToString(CultureInfo.InvariantCulture)}) {id} FROM {RecordSql.Quoted(type.Key)} WITH (UPDLOCK, HOLDLOCK) WHERE {string.Join(" AND ", conditions)} ORDER BY {id};", parameters);
    }

    /// <summary>The refusal of a key that several balance rows hold: nothing is picked or summed; the ids are named.</summary>
    public static TranslatableText Ambiguous(RecordType type, IEnumerable<int> ids)
    {
        var list = string.Join(", ", ids.Select(i => i.ToString(CultureInfo.InvariantCulture)));
        return Msg($"Several rows of {type.Key} hold this key (ids {list}); the posting was stopped and nothing was changed. Reconcile the rows first.", $"چند ردیف از {type.Key} همین کلید را دارند (شناسه‌ها: {list})؛ ثبت متوقف شد و هیچ چیزی تغییر نکرد. ابتدا ردیف‌ها را یکی کنید.");
    }

    // ---- the run

    /// <summary>
    /// Runs the posting <paramref name="spec"/> for <paramref name="record"/> of <paramref name="type"/> (null: none) inside the caller's transaction. Null when everything was written, else the refusal (the caller
    /// undoes the transaction).
    /// </summary>
    internal static async Task<ActionOutcome?> RunAsync(IServiceProvider services, PEMSDbContext db, JsonObject spec, RecordType? type, int? recordId, IReadOnlyDictionary<string, object?>? record,
        ActionInvocation invocation, CancellationToken ct, List<int>? ledgers = null)
    {
        var now = DateTime.Now;
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        var user = await FlowUser.ForAsync(db, invocation.UserName, invocation.Roles, Texts(spec), ct);
        var shownRecord = Shown(record);
        if (recordId is { } rid) shownRecord["id"] = rid;
        var head = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["record"] = shownRecord,
            ["posted"] = invocation.Values.ToDictionary(v => v.Key, v => (object?)v.Value, StringComparer.Ordinal),
            ["user"] = user.Root(),
        };
        var hidden = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);   // SCRUM-1383: what a refusal may not show
        if (type is not null) hidden["record"] = await RefusalTexts.HiddenAsync(services, type, ct);
        if (Refused(spec["refuse"], head, now, hidden) is { } refusedHead) return ActionOutcome.Refused(refusedHead);

        var lines = new List<Dictionary<string, object?>?> { null };
        if (spec["each"] is JsonObject each)
        {
            if (await registry.GetAsync(EntityJson.Str(each["model"]), ct) is not { } lineType) return NotSetUp();
            hidden["line"] = await RefusalTexts.HiddenOfAsync(services, db, lineType, null, invocation.UserName, ct);
            var parameters = new List<object?>();
            var filter = new RecordFilter(lineType, parameters);
            filter.Fixed(each["where"] as JsonObject, invocation.UserName);
            foreach (var (theirs, mine) in each["match"] as JsonObject ?? [])
            {
                if (RecordFields.Of(lineType, theirs) is null) return NotSetUp();
                var value = shownRecord.GetValueOrDefault(EntityJson.Str(mine) ?? "");
                filter.Add(value is null ? RecordSql.Column(lineType, theirs) + " IS NULL" : RecordSql.Column(lineType, theirs) + " = " + filter.Param(value));
            }
            var names = RecordFields.All(lineType);
            var id = RecordSql.Sys(lineType, "id");
            var rows = await RecordDb.RowsAsync(db, $"SELECT TOP ({(MaxLines + 1).ToString(CultureInfo.InvariantCulture)}) {string.Join(", ", names.Select(n => RecordSql.Column(lineType, n)))} FROM {RecordSql.Quoted(lineType.Key)}{filter.Sql} ORDER BY {id};",
                parameters, names, ct);
            if (rows.Count > MaxLines) return ActionOutcome.Refused(Msg($"This posting has more than {MaxLines} lines; it is refused.", $"این ثبت بیش از {MaxLines} ردیف دارد؛ پذیرفته نشد."));
            lines = rows.Cast<Dictionary<string, object?>?>().ToList();
        }

        foreach (var line in lines)
        {
            var roots = new Dictionary<string, object?>(head, StringComparer.Ordinal);
            if (line is not null) roots["line"] = Shown(line);
            foreach (var leg in (spec["legs"] as JsonArray ?? []).OfType<JsonObject>())
                if (await LegAsync(services, db, registry, leg, roots, hidden, invocation, now, ledgers, ct) is { } refused) return refused;
        }
        return null;
    }

    private static IEnumerable<string?> Texts(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => Texts(p.Value)),
        JsonArray a => a.SelectMany(Texts),
        JsonValue v when v.GetValueKind() == JsonValueKind.String => [v.GetValue<string>()],
        _ => [],
    };

    /// <summary>A new balance row with its key and the defaults of its model; the refusal when it was not made.</summary>
    private static async Task<(int? Id, ActionOutcome? Refused)> NewBalanceAsync(IServiceProvider services, PEMSDbContext db, RecordType type, Dictionary<string, object?> key, ActionInvocation invocation,
        CancellationToken ct)
    {
        var fresh = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var f in type.Fields.Where(f => f.Default is not null))
        {
            var value = RecordValues.Default(f, f.Default, invocation.UserName);
            if (value is not EntityJson.NotConvertible) fresh[f.Name] = value;
        }
        foreach (var (name, value) in key) fresh[name] = value;
        var refused = await RecordWrites.CreateAsync(services, db, type, fresh, invocation.UserName, invocation.Roles, null, ct);
        return (refused is null ? RecordLookups.Id(fresh.GetValueOrDefault("id")) : null, refused);
    }

    private static async Task<ActionOutcome?> LegAsync(IServiceProvider services, PEMSDbContext db, RecordTypeRegistry registry, JsonObject leg, Dictionary<string, object?> roots,
        Dictionary<string, IReadOnlySet<string>> hidden, ActionInvocation invocation, DateTime now, List<int>? ledgers, CancellationToken ct)
    {
        var allowed = roots.Keys.ToList();
        var context = new ExpressionContext(roots, now);
        if (EntityJson.Str(leg["when"]) is { } when)
        {
            try { if (!ExpressionCompiler.Compile(when, allowed).EvaluateCondition(context)) return null; }
            catch (ExpressionException) { return NotSetUp(); }
        }
        if (await registry.GetAsync(EntityJson.Str(leg["balance"]), ct) is not { IsModel: true } type) return NotSetUp();

        // the one balance row of the key
        var key = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (slug, node) in leg["key"] as JsonObject ?? [])
        {
            if ((slug == RowId ? RecordFields.Of(type, slug) : type.Field(slug)) is not { } field || EntityJson.Str(node) is not { } expression) return NotSetUp();
            object? result;
            try { result = ExpressionCompiler.Compile(expression, allowed).Evaluate(context); }
            catch (ExpressionException) { return NotSetUp(); }
            var value = RecordValues.ConvertHeld(field, Text(result), invocation.UserName);
            if (value is EntityJson.NotConvertible) return ActionOutcome.Refused(Msg("The value is not valid.", "مقدار معتبر نیست."));
            key[slug] = value;
        }
        var activeOnly = leg["activeOnly"] is JsonValue ao && ao.TryGetValue<bool>(out var only) && only;
        var creates = leg["create"] is JsonValue cr && cr.TryGetValue<bool>(out var create) && create;
        var (sql, parameters) = FindSql(type, key, activeOnly);
        var ids = (await RecordDb.RowsAsync(db, sql, parameters, ["id"], ct)).Select(r => Convert.ToInt32(r["id"], CultureInfo.InvariantCulture)).ToList();
        if (ids.Count > 1) return ActionOutcome.Refused(Ambiguous(type, ids));
        int? id = ids.Count == 1 ? ids[0] : null;
        if (id is null && creates)
        {
            (id, var uncreated) = await NewBalanceAsync(services, db, type, key, invocation, ct);
            if (id is null) return uncreated ?? NotSetUp();
        }
        var balance = id is { } found ? await RecordFields.RowAsync(db, type, found, ct) : null;
        if (id is not null && balance is null) return NotSetUp();
        IReadOnlyDictionary<string, object?> before = balance ?? new Dictionary<string, object?>(StringComparer.Ordinal);

        // the change, then the refusals over balance, after and delta
        var (changes, delta, problem) = Change(leg, type, before, roots, invocation.UserName, now);
        if (changes is null) return ActionOutcome.Refused(Msg($"The value of '{problem}' could not be worked out.", $"مقدار «{problem}» قابل محاسبه نبود."));
        var after = new Dictionary<string, object?>(before, StringComparer.Ordinal);
        foreach (var (name, value) in changes) after[name] = value;
        var legRoots = new Dictionary<string, object?>(roots, StringComparer.Ordinal) { ["balance"] = Shown(before), ["after"] = Shown(after), ["delta"] = delta };
        async Task<Dictionary<string, IReadOnlySet<string>>> Unread()
        {
            var unread = await RefusalTexts.HiddenOfAsync(services, db, type, id, invocation.UserName, ct);
            return new(hidden, StringComparer.Ordinal) { ["balance"] = unread, ["after"] = unread, ["delta"] = unread };
        }
        if (Refused(leg["refuse"], legRoots, now) is not null) return ActionOutcome.Refused(Refused(leg["refuse"], legRoots, now, await Unread())!);
        if (id is not { } rowId)
            return ActionOutcome.Refused(leg["missing"] is JsonObject missing ? Message(missing, legRoots, await Unread()) : Msg($"There is no row of {type.Key} for this posting.", $"ردیفی از {type.Key} برای این ثبت وجود ندارد."));
        if (changes.Count == 0) return null;   // nothing changes: no write, no ledger row

        if (EntityJson.Str(leg["stamp"]) is { } stamp)
        {
            if (type.Field(stamp) is not { Type: "date" or "datetime" }) return NotSetUp();
            changes[stamp] = now;
        }
        if (await RecordWrites.UpdateAsync(services, db, type, rowId, before, changes, invocation.UserName, ct) is { } unwritten) return unwritten;

        if (leg["ledger"] is not JsonObject ledger) return null;
        if (await registry.GetAsync(EntityJson.Str(ledger["model"]), ct) is not { IsModel: true } ledgerType) return NotSetUp();
        var entry = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var f in ledgerType.Fields.Where(f => f.Default is not null))
        {
            var value = RecordValues.Default(f, f.Default, invocation.UserName);
            if (value is not EntityJson.NotConvertible) entry[f.Name] = value;
        }
        var legContext = new ExpressionContext(legRoots, now);
        var legAllowed = legRoots.Keys.ToList();
        foreach (var (slug, node) in ledger["values"] as JsonObject ?? [])
        {
            if (ledgerType.Field(slug) is not { } field || EntityJson.Str(node) is not { } expression) return NotSetUp();
            object? result;
            try { result = ExpressionCompiler.Compile(expression, legAllowed).Evaluate(legContext); }
            catch (ExpressionException) { return ActionOutcome.Refused(Msg($"The value of '{slug}' could not be worked out.", $"مقدار «{slug}» قابل محاسبه نبود.")); }
            var value = RecordValues.Convert(field, Text(result), invocation.UserName);
            if (value is EntityJson.NotConvertible) return ActionOutcome.Refused(Msg($"The value of '{slug}' does not fit its field.", $"مقدار «{slug}» با فیلد خود جور نیست."));
            entry[slug] = value;
        }
        if (await RecordWrites.CreateAsync(services, db, ledgerType, entry, invocation.UserName, invocation.Roles, null, ct) is { } unlogged) return unlogged;
        if (ledgers is not null && RecordLookups.Id(entry.GetValueOrDefault("id")) is { } ledgerId) ledgers.Add(ledgerId);   // the ledger rows written, for the step's answer (record.post returns the last as "ledger")
        return null;
    }
}

/// <summary>SCRUM-1250 (ERP round 1): <c>record.post</c>, a quantity posting as an action (see the head of this file). The action definition's own permission decides who may post.</summary>
public sealed class RecordPostAction(IServiceScopeFactory scopes) : IActionHandler, IAccessGate<ActionInvocation>
{
    public const string HandlerKey = "record.post";
    public string Key => HandlerKey;
    public IReadOnlyCollection<string>? AllowedRoles => null;
    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters)
    {
        var errors = new List<DefinitionFieldError>();
        RecordPosting.Check(parameters, "", errors, action: true);
        return errors;
    }

    public async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (EntityJson.Str(invocation.Parameters?["recordType"]) is not { } key) return true;
        using var scope = ActionScope.Open(scopes);
        var type = await scope.ServiceProvider.GetRequiredService<RecordTypeRegistry>().GetAsync(key, ct);
        return type is not null && await RecordAccess.CanReadAsync(scope.ServiceProvider, type, invocation.Roles, ct);
    }

    public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(scopes);
        var services = scope.ServiceProvider;
        if (invocation.Parameters is not { } spec) return ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است."));
        var db = services.GetRequiredService<PEMSDbContext>();
        RecordType? type = null;
        int? id = null;
        Dictionary<string, object?>? record = null;
        if (EntityJson.Str(spec["recordType"]) is { } key)
        {
            type = await services.GetRequiredService<RecordTypeRegistry>().GetAsync(key, ct);
            if (type is null) return ActionOutcome.Refused(Msg("The action is not set up.", "کنش درست تنظیم نشده است."));
            if (!await RecordAccess.CanReadAsync(services, type, invocation.Roles, ct)) return ActionOutcome.Refused(Msg("You may not do this.", "اجازه‌ی انجام این کار را ندارید."));
            type = await RecordRowAccess.BindAsync(services, type, invocation.Roles, ct);
            var notFound = type.NotFound();
            if (!int.TryParse(invocation.Values.GetValueOrDefault("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var posted) || posted <= 0) return notFound;
            if (!await RecordRowAccess.CanSeeAsync(db, type, posted, invocation.Roles, invocation.UserName, ct)) return notFound;
            record = await RecordFields.RowAsync(db, type, posted, ct);
            if (record is null) return notFound;
            id = posted;
        }
        // "ledger": the id of the last ledger row the posting wrote (none: no key), so a step after it can keep it on the record that was posted
        var ledgers = new List<int>();
        return await RecordTransaction.RunAsync(db, async () =>
        {
            if (await RecordPosting.RunAsync(services, db, spec, type, id, record, invocation, ct, ledgers) is { } refused) return refused;
            var returned = new Dictionary<string, string?>(StringComparer.Ordinal);
            if (id is { } done) returned["id"] = done.ToString(CultureInfo.InvariantCulture);
            if (ledgers.Count > 0) returned["ledger"] = ledgers[^1].ToString(CultureInfo.InvariantCulture);
            return ActionOutcome.Done(null, null, returned.Count > 0 ? returned : null);
        }, ct);
    }
}
