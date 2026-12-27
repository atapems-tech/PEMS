using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// a quantity posting. One object, used as the parameters of the action handler "record.post" and as the "post" of a flow effect { "kind": "post", "post": { ...
// } }:
//   { "recordType": "shop.order", action only: the record the posted id names (read under its read right and row access); the root `record`
//     "refuse": [ { "when": "number(posted.quantity) <= 0", "message": { "fa": "...", "en": "..." } } ], checked before any leg, over record, posted and user
//     "each": { "model": "shop.order-line", "match": { "order": "id" }, "where": { "is-active": true } }, the legs run once per matched row (the root `line`),
//     in the order of their ids
//     "legs": [ { "when": "line['accepted'] > 0",                  the leg is left out when it does not hold
//                 "balance": "shop.stock",                         the model of the balance rows
//                 "key": { "item": "line.item", "store": "record.store", "bin": "line.bin" }, the ONE balance row: its fields equal to these values (an empty
//                 value: the field is empty)
//                                                                  the name "id" is the id of the row itself (a posting on one known row; it goes with no
//                                                                  "create")
//                 "activeOnly": true,                              only an active row is the balance row
//                 "create": true,                                  no such row: a new one (the model's defaults, the key values) through the create pipeline
//                 "add": { "on-hand": "line['accepted']" },        the field becomes its value plus this number
//                 "set": { "on-hand": "number(posted.counted)" },  the field becomes this value
//                 "stamp": "last-updated",                         a date field of the balance row that takes the time of the posting
//                 "refuse": [ { "when": "after['on-hand'] < after['reserved']", "message": { "fa": "... {balance.reserved}", "en": "..." } } ],
//                 "missing": { "fa": "...", "en": "..." }, the refusal when there is no balance row and the leg does not create one (after the refuse list,
//                 where balance is empty)
//                 "ledger": { "model": "shop.movement", "values": { "item": "line.item", "quantity": "delta['on-hand']", "type": "'Receipt'" } } } ] }
// Expressions read the roots record, posted (the values of the request), user (name, roles, employee, discipline), line, and inside a leg balance (the row
// before), after (the row as it will be) and delta (after minus before, for the fields of add and set that are numbers). A message takes {root.field} and {=
// expression}. Rules of the part: the balance row is read with an update lock that holds its key range until the commit, so two postings of one key never count
// from the same quantity (no retry is needed) and never create two rows; several rows for one key refuse the posting and name their ids (the engine never picks
// or sums them); a leg whose add and set change nothing writes nothing (no ledger row); every write goes through the record pipeline (rules, unique, audit);
// the whole posting is one transaction, a refusal undoes all of it.

public static partial class RecordPosting
{
    public const string Kind = "post";
    public const int MaxLegs = 6, MaxKey = 6, MaxRefuse = 8, MaxLines = 500, MaxCandidates = 5;
    /// <summary>The name of the row's own id in the key of a leg.</summary>
    public const string RowId = "id";
    public static readonly IReadOnlyCollection<string> HeadRoots = ["record", "posted", "user"];
    public static readonly IReadOnlyCollection<string> LineRoots = ["record", "posted", "user", "line"];
    public static readonly IReadOnlyCollection<string> LegRoots = ["record", "posted", "user", "line", "balance", "after", "delta"];
    private static readonly CatalogInputs Properties = CatalogInputs.Of("posting");
    private static readonly CatalogInputs LegProperties = CatalogInputs.Of("posting.leg");

    private static ActionOutcome NotSetUp() => ActionOutcome.Refused(Msg("The posting is not set up.", "ثبت مقدار درست تنظیم نشده است."));

    // ---- the check of the definition

    public static void Check(JsonNode? node, string at, List<DefinitionFieldError> errors, bool action)
    {
        if (node is not JsonObject spec) { errors.Required(at, "A posting is an object { refuse, each, legs }."); return; }
        foreach (var p in spec)
            if (!Properties.Contains(p.Key) || (p.Key == "recordType" && !action))
                errors.Unknown($"{at}/{p.Key}", $"'{p.Key}' is not a property of a posting.");
        if (action && spec["recordType"] is { } rt && !RecordSql.IsTypeKey(Str(rt)))
            errors.InvalidName(at + "/recordType", "recordType is the model of the record the posted id names.");
        var hasLine = spec["each"] is not null;
        if (spec["refuse"] is { } refuse) Refusals(refuse, at + "/refuse", HeadRoots, errors);
        if (spec["each"] is { } eachNode)
        {
            if (eachNode is not JsonObject each || !RecordSql.IsTypeKey(Str(each["model"])) || each["match"] is not JsonObject { Count: > 0 } match
                || match.Any(m => !RecordSql.IsName(m.Key) || !RecordSql.IsName(Str(m.Value))) || CatalogInputs.Of("posting.each").Unknown(each).Any())
                errors.WrongType(at + "/each", "each is { model, match, where }: the rows of a model whose fields (match) hold the fields of the record (id "
                    + "for its id).");
            else if (each["where"] is { } where && !RecordFilter.IsWhere(where)) errors.WrongType(at + "/each/where", RecordFilter.WhereShape);
        }
        if (spec["legs"] is not JsonArray legs || legs.Count is 0 or > MaxLegs)
            { errors.Required(at + "/legs", $"legs is a list of 1 to {MaxLegs} legs."); return; }
        var roots = hasLine ? LineRoots : HeadRoots;
        for (var i = 0; i < legs.Count; i++)
        {
            var l = $"{at}/legs/{i}";
            if (legs[i] is not JsonObject leg) { errors.WrongType(l, "A leg is an object."); continue; }
            errors.ExpectOnly(leg, LegProperties, l, "a property of a leg");
            if (!RecordSql.IsTypeKey(Str(leg["balance"]))) errors.Required(l + "/balance", "A leg names the model of its balance rows (balance).");
            if (leg["when"] is { } when) Expression(when, l + "/when", roots, errors);
            if (leg["key"] is not JsonObject key || key.Count is 0 or > MaxKey)
                errors.Required(l + "/key", $"key is 1 to {MaxKey} fields of the balance model, each to an expression: the one balance row.");
            else Expressions(key, l + "/key", roots, errors);
            if (leg["key"]?[RowId] is not null && On(leg["create"]))
                errors.WrongType(l + "/create", "A key that names the row by its id finds a row; it never creates one.");
            foreach (var flag in new[] { "activeOnly", "create" })
                errors.Expect(leg[flag], IsYesNo, $"{l}/{flag}", flag + " is true or false.");
            var legRoots = hasLine ? LegRoots : LegRoots.Where(r => r != "line").ToList();
            var changes = 0;
            foreach (var name in new[] { "add", "set" })
            {
                if (leg[name] is null) continue;
                if (leg[name] is not JsonObject { Count: > 0 } map)
                    { errors.WrongType($"{l}/{name}", name + " is an object: a field of the balance model to an expression."); continue; }
                changes += map.Count;
                Expressions(map, $"{l}/{name}", roots.Append("balance").ToList(), errors);
            }
            if (changes == 0) errors.Required(l + "/add", "A leg changes its balance row: add or set.");
            if (leg["add"] is JsonObject added && leg["set"] is JsonObject set && added.Any(a => set.ContainsKey(a.Key)))
                errors.WrongType(l + "/set", "A field is in add or in set, not in both.");
            if (leg["stamp"] is { } stamp && !RecordSql.IsName(Str(stamp)))
                errors.InvalidName(l + "/stamp", "stamp is a date field of the balance model.");
            if (leg["refuse"] is { } legRefuse) Refusals(legRefuse, l + "/refuse", legRoots, errors);
            if (leg["missing"] is { } missing) DataSourceDefinitionKind.CheckLabel(missing, l + "/missing", errors);
            if (leg["ledger"] is { } ledger) CheckLedger(ledger, l + "/ledger", legRoots, errors);
        }
    }

    /// <summary>The row a leg writes for its change: a field of the ledger model to an expression.</summary>
    private static void CheckLedger(JsonNode node, string at, IReadOnlyCollection<string> roots, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject ledger || !RecordSql.IsTypeKey(Str(ledger["model"]))
            || ledger["values"] is not JsonObject { Count: > 0 } values || CatalogInputs.Of("posting.ledger").Unknown(ledger).Any())
            errors.WrongType(at, "ledger is { model, values }: the row written for the change, a field of that model to an expression.");
        else Expressions(values, at + "/values", roots, errors);
    }

    private static void Expression(JsonNode? node, string at, IReadOnlyCollection<string> roots, List<DefinitionFieldError> errors)
    {
        errors.ExpectExpression(node, roots, at, "An expression is a text of at most 2000 characters over " + string.Join(", ", roots) + ".");
    }

    private static void Expressions(JsonObject map, string at, IReadOnlyCollection<string> roots, List<DefinitionFieldError> errors)
    {
        foreach (var (field, node) in map)
        {
            if (!RecordSql.IsName(field)) errors.InvalidName($"{at}/{field}", "A field is named by its slug.");
            else Expression(node, $"{at}/{field}", roots, errors);
        }
    }

    private static void Refusals(JsonNode node, string at, IReadOnlyCollection<string> roots, List<DefinitionFieldError> errors)
    {
        if (node is not JsonArray list || list.Count is 0 or > MaxRefuse)
            { errors.WrongType(at, $"refuse is a list of 1 to {MaxRefuse} {{ when, message }}."); return; }
        for (var i = 0; i < list.Count; i++)
        {
            if (CatalogInputs.Of("posting.refusal").Fit(list[i]) is not { } rule || rule["message"] is null)
                { errors.WrongType($"{at}/{i}", "A refusal is { when, message }: an expression and its text in fa and en."); continue; }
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
    /// The change of one leg: the fields of <c>add</c> (the stored number plus the value) and <c>set</c> (the value) that differ from
    /// <paramref name="balance"/> (the row before; empty when there is none), and their numeric differences. Null with the name of the field whose value does
    /// not fit it or is no number where one is needed.
    /// </summary>
    public static (Dictionary<string, object?>? Changes, Dictionary<string, object?> Delta, string? Problem) Change(JsonObject leg, RecordType type,
        IReadOnlyDictionary<string, object?> balance,
        IReadOnlyDictionary<string, object?> roots, string? userName, DateTime now)
    {
        var changes = new Dictionary<string, object?>(StringComparer.Ordinal);
        var delta = new Dictionary<string, object?>(StringComparer.Ordinal);
        var context = new ExpressionContext(new Dictionary<string, object?>(roots, StringComparer.Ordinal) { ["balance"] = Shown(balance) }, now);
        var allowed = roots.Keys.Append("balance").ToList();
        foreach (var (name, adds) in new[] { ("add", true), ("set", false) })
            foreach (var (slug, node) in leg[name] as JsonObject ?? [])
            {
                if (type.Field(slug) is not { } field || field.Rollup is not null || Str(node) is not { } expression) return (null, delta, slug);
                var result = ExpressionCompiler.Compile(expression, allowed).Evaluate(context);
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

    /// <summary>The first refusal of <paramref name="rules"/> that holds over <paramref name="roots"/>, its message filled; null when none holds (a when that
    /// cannot be worked out throws: the posting stops and says so).</summary>
    public static TranslatableText? Refused(JsonNode? rules, IReadOnlyDictionary<string, object?> roots, DateTime now,
        IReadOnlyDictionary<string, IReadOnlySet<string>>? hidden = null)
    {
        foreach (var rule in (rules as JsonArray ?? []).OfType<JsonObject>())
        {
            if (ExpressionCompiler.Compile(Str(rule["when"]) ?? "", roots.Keys.ToList()).EvaluateCondition(new ExpressionContext(roots, now)))
                return Message(rule["message"], roots, hidden);
        }
        return null;
    }

    /// <summary>A text of the definition in fa and en with its slots filled from the roots (<see cref="RefusalTexts.Fill"/>); <paramref name="hidden"/> are the
    /// names the reader may not read.</summary>
    public static TranslatableText Message(JsonNode? message, IReadOnlyDictionary<string, object?> roots,
        IReadOnlyDictionary<string, IReadOnlySet<string>>? hidden = null)
    {
        var o = message as JsonObject;
        var en = Str(o?["en"]) ?? Str(o?["fa"]) ?? "The posting was refused.";
        var fa = Str(o?["fa"]) ?? Str(o?["en"]) ?? "ثبت مقدار پذیرفته نشد.";
        return RefusalTexts.Fill(Msg(en, fa), roots, "record", hidden);
    }

    /// <summary>The read of the balance row of a key, with the update lock that holds the key range until the commit: at most <see cref="MaxCandidates"/> ids,
    /// in their order.</summary>
    public static (string Sql, List<object?> Parameters) FindSql(RecordType type, IReadOnlyDictionary<string, object?> key, bool activeOnly)
    {
        var parameters = new List<object?>();
        var conditions = key.Select(k => RecordDb.Holds(RecordSql.Column(type, k.Key), k.Value, parameters)).ToList();
        if (activeOnly && RecordFields.Of(type, RecordSql.SystemName(type, "isActive")) is not null) conditions.Add(RecordSql.Sys(type, "isActive") + " = 1");
        var id = RecordSql.Sys(type, "id");
        return ($"SELECT TOP ({MaxCandidates.ToString(CultureInfo.InvariantCulture)}) {id} FROM {RecordSql.Quoted(type.Key)} WITH (UPDLOCK, HOLDLOCK) WHERE "
            + $"{string.Join(" AND ", conditions)} ORDER BY {id};", parameters);
    }

    /// <summary>The refusal of a key that several balance rows hold: nothing is picked or summed; the ids are named.</summary>
    public static TranslatableText Ambiguous(RecordType type, IEnumerable<int> ids)
    {
        var list = string.Join(", ", ids.Select(i => i.ToString(CultureInfo.InvariantCulture)));
        return Msg($"Several rows of {type.Key} hold this key (ids {list}); the posting was stopped and nothing was changed. Reconcile the "
            + "rows first.", $"چند ردیف از {type.Key} همین کلید را دارند (شناسه‌ها: {list})؛ ثبت متوقف شد و هیچ چیزی تغییر نکرد. ابتدا ردیف‌ها را یکی کنید.");
    }
}
