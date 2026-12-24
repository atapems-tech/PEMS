using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Interfaces;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1): `authority` of a flow transition: who may take the step is decided by a rule table (a model the customer edits), not by fixed roles.
//   "authority": { "model": "shop.approval-rule", "where": { "is-active": true }, "order": "priority",
//                  "range": { "value": "coalesce(record['current-value'], record.value, 0)", "min": "min-value", "max": "max-value" },
//                  "equal": { "class": "class" }, "role": "approver-role", "none": "allow",
//                  "noMatch": { "fa": "...", "en": "..." }, "notHolder": { "fa": "... {role} ...", "en": "... {role} ..." } }
// The rule rows `where` keeps are read in `order` (then by id). The first row fits when the value of the record (an expression over `record`) is inside its range (an empty min or
// max is open) and each `equal` field of the row is empty or equals the named field of the record. The actor must hold the role that row names (`role`); nobody is exempt, an
// administrator neither. No rule row at all: `none` decides (allow = the step is not limited, the default refuse = the step is refused). Rows but none fits: refused with `noMatch`.
// Asked in ModelFlows.CheckAsync after the guards, so the screen and the move agree. The engine names no model: the table, its fields and the texts are the definition's.

/// <summary>The parsed <c>authority</c> of a transition.</summary>
public sealed record FlowAuthority(string Model, JsonObject? Where, string? Order, string? Value, string? Min, string? Max, IReadOnlyDictionary<string, string> Equal, string Role, bool NoneAllows,
    JsonObject? NoMatch, JsonObject? NotHolder);

public static class ModelFlowAuthority
{
    /// <summary>The rule rows asked for one step; when none of them fits and there are more, the refusal says so (<see cref="NoMatch"/>).</summary>
    public const int MaxRules = 500;
    public static readonly string[] ValueRoots = ["record"];
    private static readonly CatalogInputs Properties = CatalogInputs.Of("flow.transition.authority");
    private static readonly CatalogInputs RangeProperties = CatalogInputs.Of("flow.transition.authority.range");

    public static FlowAuthority? Parse(JsonNode? node)
    {
        if (node is not JsonObject a || KindChecks.Str(a["model"]) is not { Length: > 0 } model || KindChecks.Str(a["role"]) is not { Length: > 0 } role) return null;
        var range = a["range"] as JsonObject;
        return new FlowAuthority(model, a["where"] as JsonObject, KindChecks.Str(a["order"]), KindChecks.Str(range?["value"]), KindChecks.Str(range?["min"]), KindChecks.Str(range?["max"]),
            (a["equal"] as JsonObject ?? []).Where(e => KindChecks.Str(e.Value) is not null).ToDictionary(e => e.Key, e => KindChecks.Str(e.Value)!, StringComparer.Ordinal), role,
            KindChecks.Str(a["none"]) == "allow", a["noMatch"] as JsonObject, a["notHolder"] as JsonObject);
    }

    /// <summary>The shape check of the definition (the fields are checked against the models when the step is asked: an authority that names a missing field is not set up, fail closed).</summary>
    public static void Check(JsonNode node, string at, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject a) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "authority is { model, where, order, range, equal, role, none, noMatch, notHolder }.")); return; }
        KindChecks.UnknownProperties(a, at, Properties, errors);
        if (!Slug.TryParseKey(SlugKinds.Model, KindChecks.Str(a["model"]), out _, out _, out _)) errors.Add(new(at + "/model", "required", "Def_Err_Required", "authority names the model of the rule rows as module.model (slugs)."));
        if (!Slug.IsValid(KindChecks.Str(a["role"]))) errors.Add(new(at + "/role", "required", "Def_Err_Required", "role is the field of a rule row that names the role the actor must hold."));
        if (a["order"] is { } order && !Slug.IsValid(KindChecks.Str(order))) errors.Add(new(at + "/order", "invalid-name", "Def_Err_Key", "order is a field of the rule rows (the smallest is asked first)."));
        if (a["where"] is { } where && (where is not JsonObject || !RecordFilter.IsWhere(where))) errors.Add(new(at + "/where", "wrong-type", "Def_Err_Type", RecordFilter.WhereShape));
        if (a["none"] is { } none && KindChecks.Str(none) is not ("allow" or "refuse")) errors.Add(new(at + "/none", "wrong-type", "Def_Err_Type", "none is allow (with no rule row the step is not limited) or refuse."));
        foreach (var name in new[] { "noMatch", "notHolder" })
            if (a[name] is { } text && !KindChecks.IsText(text)) errors.Add(new($"{at}/{name}", "wrong-type", "Def_Err_Type", name + " is a text in fa and en."));
        if (a["equal"] is { } equal && (equal is not JsonObject pairs || pairs.Count > 5 || pairs.Any(p => !Slug.IsValid(p.Key) || !Slug.IsValid(KindChecks.Str(p.Value)))))
            errors.Add(new(at + "/equal", "wrong-type", "Def_Err_Type", "equal is an object of at most 5 pairs: a field of the rule row to a field of the record."));
        if (a["range"] is not { } rangeNode) return;
        if (rangeNode is not JsonObject range) { errors.Add(new(at + "/range", "wrong-type", "Def_Err_Type", "range is { value, min, max }.")); return; }
        KindChecks.UnknownProperties(range, at + "/range", RangeProperties, errors);
        if (KindChecks.Str(range["value"]) is not { Length: > 0 and <= 2000 } value) errors.Add(new(at + "/range/value", "required", "Def_Err_Required", "value is an expression over record: the number the ranges are asked for."));
        else
            try { ExpressionCompiler.Compile(value, ValueRoots); }
            catch (ExpressionException e) { errors.Add(new(at + "/range/value", "expression", "Def_Err_Expression", "The value is not a valid expression over record: " + e.Message)); }
        if (range["min"] is null && range["max"] is null) errors.Add(new(at + "/range", "required", "Def_Err_Required", "A range names the min field, the max field or both of a rule row."));
        foreach (var name in new[] { "min", "max" })
            if (range[name] is { } bound && !Slug.IsValid(KindChecks.Str(bound))) errors.Add(new($"{at}/range/{name}", "invalid-name", "Def_Err_Key", name + " is a number field of the rule rows."));
    }

    /// <summary>The fields of a rule row the authority reads.</summary>
    public static IReadOnlyList<string> Fields(FlowAuthority authority)
        => new[] { authority.Role, authority.Min, authority.Max }.OfType<string>().Concat(authority.Equal.Keys).Distinct(StringComparer.Ordinal).ToList();

    private static decimal? Number(object? value) => value switch
    {
        null => null,
        string s => decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) ? parsed : null,
        IConvertible c => Convert.ToDecimal(c, CultureInfo.InvariantCulture),
        _ => null,
    };

    private static string? Text(object? value) => value switch
    {
        null => null,
        string s => s.Length == 0 ? null : s,
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };

    /// <summary>The first rule row (they come in their order) that fits the record: its range holds <paramref name="value"/> and each of its equal fields is empty or equals the record's. Pure.</summary>
    public static IReadOnlyDictionary<string, object?>? Pick(FlowAuthority authority, IEnumerable<IReadOnlyDictionary<string, object?>> rules, decimal? value, IReadOnlyDictionary<string, object?> record)
        => rules.FirstOrDefault(rule =>
            (authority.Min is null || Number(rule.GetValueOrDefault(authority.Min)) is not { } min || value >= min)
            && (authority.Max is null || Number(rule.GetValueOrDefault(authority.Max)) is not { } max || value <= max)
            && authority.Equal.All(pair => Text(rule.GetValueOrDefault(pair.Key)) is not { } wanted || string.Equals(wanted, Text(record.GetValueOrDefault(pair.Value)), StringComparison.Ordinal)));

    /// <summary>The value of the record the ranges are asked for (no range, or a value that is not a number: null, which is inside no bounded range).</summary>
    public static decimal? ValueOf(FlowAuthority authority, IReadOnlyDictionary<string, object?> record)
    {
        if (authority.Value is null) return null;
        var context = new ExpressionContext(new Dictionary<string, object?>(StringComparer.Ordinal) { ["record"] = record.ToDictionary(r => r.Key, r => r.Value, StringComparer.Ordinal) }, DateTime.Now);
        return Number(ExpressionCompiler.Compile(authority.Value, ValueRoots).Evaluate(context));
    }

    /// <summary>
    /// The decision over the rule rows as they were read: null = the step may go on. Pure, so every case is tested without a database.
    /// </summary>
    public static (bool Refused, string? Role, bool NoMatch) Decide(FlowAuthority authority, IReadOnlyList<IReadOnlyDictionary<string, object?>> rules, IReadOnlyDictionary<string, object?> record,
        IReadOnlyCollection<string> roles)
    {
        if (rules.Count == 0) return (!authority.NoneAllows, null, true);
        decimal? value;
        try { value = ValueOf(authority, record); }
        catch (ExpressionException) { return (true, null, true); }
        if (Pick(authority, rules, value, record) is not { } rule || Text(rule.GetValueOrDefault(authority.Role)) is not { } role) return (true, null, true);
        return (!roles.Contains(role, StringComparer.OrdinalIgnoreCase), role, false);
    }

    private static TranslatableText Message(JsonObject? text, string? role, string en, string fa)
    {
        if (text is null) return TranslatableText.Of(("en", en.Replace("{role}", role ?? "")), ("fa", fa.Replace("{role}", role ?? "")));
        var filled = new JsonObject();
        foreach (var (language, value) in text) filled[language] = (KindChecks.Str(value) ?? "").Replace("{role}", role ?? "", StringComparison.Ordinal);
        return filled.Deserialize<TranslatableText>(PemsJson.Options) ?? TranslatableText.Of(("en", en), ("fa", fa));
    }

    /// <summary>The refusal when no rule row fits; with more rows than are asked it names the limit.</summary>
    public static TranslatableText NoMatch(FlowAuthority authority, int found) => found <= MaxRules
        ? Message(authority.NoMatch, null, "No approval rule fits this record; the step is blocked until one is set up.", "هیچ قاعده‌ی تأییدی با این رکورد جور نیست؛ تا تنظیم آن این گام بسته است.")
        : TranslatableText.Of(("en", $"None of the first {MaxRules} approval rules fits this record, and the rules after them are not asked; reduce the rules."),
            ("fa", $"هیچ‌یک از {MaxRules} قاعده‌ی نخست تأیید با این رکورد جور نیست و قاعده‌های پس از آن بررسی نمی‌شود؛ قاعده‌ها را کمتر کنید."));

    /// <summary>The refusal of the transition's authority for this record and these roles, or null when the step may go on. A rule model or field that cannot be read refuses (fail closed).</summary>
    public static async Task<FlowCheck?> CheckAsync(IServiceProvider services, FlowAuthority authority, IReadOnlyDictionary<string, object?> row, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        List<Dictionary<string, object?>> rules;
        try
        {
            rules = await services.GetRequiredService<IRecordRows>().RowsAsync(authority.Model, Fields(authority), authority.Where is null ? null : (JsonObject)authority.Where.DeepClone(), authority.Order, MaxRules + 1, null, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            services.GetService<ILoggerFactory>()?.CreateLogger("PEMS.Web.Definitions.ModelFlowAuthority").LogError(e, "The rule rows of {Model} could not be read; the step is refused.", authority.Model);
            return new(false, true, ModelFlows.NotSetUpText);
        }
        var (refused, role, noMatch) = Decide(authority, rules.Take(MaxRules).ToList<IReadOnlyDictionary<string, object?>>(), row, roles);
        if (!refused) return null;
        return noMatch
            ? new(false, true, NoMatch(authority, rules.Count))
            : new(false, true, Message(authority.NotHolder, role, "This step needs the role {role}.", "این گام به نقش «{role}» نیاز دارد."));
    }
}
