using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2, P7): two inputs the option providers share (<c>record-options</c>, <c>entity-options</c>).
/// <c>"first": [ { "value": "", "label": { "fa": "بک‌لاگ", "en": "Backlog" } } ]</c>: 1 to 5 fixed options put before the rows ("no sprint", "all").
/// <c>"exclude": { "model": "example.member", "match": { "employee": "EmployeeId" }, "where": { "work-space": "param:id" } }</c>: the rows for which a row of the named model (or
/// <c>entity</c>) exists with <c>match</c> (its field to a field of the option row) and the fixed <c>where</c> are left out; the short form of a <c>notExists</c> in the where.
/// SCRUM-1250 (wave 2d), entity options only: <c>"only": { "when": "id", "any": [ { "model": "example.member", "match": { "employee": "EmployeeId" }, "where": { "work-space": "param:id" } },
/// { "entity": "ExampleSpace", "match": { "OwnerDepartmentId": "DepartmentId" }, "where": { "ExampleSpaceId": "param:id" } } ] }</c>: the opposite of <c>exclude</c>, a union of 1 to 5 sets: a row is
/// kept when its own property (the right side of <c>match</c>) is among the values of the left side over the rows that hold <c>where</c>; with <c>when</c> (a request parameter) the restriction
/// applies only while the request gives it. <c>"keepCurrent": { "id": "param:id", "suffix": { fa, en } }</c> (with <c>model</c> and <c>field</c>): the value the stored row of that id holds
/// in the field stays in the list, marked with the suffix, when the rows above left it out.
/// </summary>
public static class OptionInputs
{
    /// <summary>The most fields an <c>order</c> names.</summary>
    public const int MaxOrder = 3;

    /// <summary>
    /// The fields an <c>order</c> names: one field, or (SCRUM-1385) a list of them, the next one deciding between equal values. SCRUM-1069: <c>"-field"</c> puts the largest first.
    /// </summary>
    public static IReadOnlyList<(string Field, bool Descending)> Order(JsonNode? order)
        => (EntityJson.Str(order) is { } one ? [one] : EntityJson.Names(order)).Select(n => n.StartsWith('-') ? (n[1..], true) : (n, false)).ToList();

    /// <summary><see cref="Order(JsonNode?)"/> of a parameter as a request carries it: a list as its JSON text.</summary>
    public static IReadOnlyList<(string Field, bool Descending)> Order(string? order)
        => Order(order?.StartsWith('[') == true ? JsonNode.Parse(order) : order is null ? null : JsonValue.Create(order));

    /// <summary>The definition check of <c>order</c>.</summary>
    public static void CheckOrder(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters?["order"] is not { } node) return;
        if (Order(node) is not { Count: > 0 and <= MaxOrder } fields || fields.Any(f => !RecordSql.IsName(f.Field)))
            errors.Add(new("/order", "invalid-name", "Def_Err_Key", $"parameters.order is a field name, with - in front for the largest first, or a list of 1 to {MaxOrder} of them."));
    }

    public const int MaxFirst = 5;

    /// <summary>The definition check of <c>first</c>.</summary>
    public static void CheckFirst(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters?["first"] is not { } node) return;
        if (node is not JsonArray list || list.Count is 0 or > MaxFirst
            || list.Any(o => o is not JsonObject option || option.Count != 2 || option["value"] is not JsonValue value || !value.TryGetValue<string>(out var text) || text.Length > 200 || !KindChecks.IsText(option["label"])))
            errors.Add(new("/first", "wrong-type", "Def_Err_Type", $"first is a list of 1 to {MaxFirst} options {{ value (a text, may be empty), label (a text in fa and en) }}, put before the rows."));
        else if (list.Select(o => EntityJson.Str(o!["value"])).Distinct(StringComparer.Ordinal).Count() != list.Count)
            errors.Add(new("/first", "duplicate", "Def_Err_Type", "Two first options have the same value."));
    }

    /// <summary>The fixed options of <c>first</c> (its JSON text), in order; none for a missing or malformed list.</summary>
    public static IReadOnlyList<FieldOption> First(string? firstJson)
    {
        JsonNode? node;
        try { node = firstJson is null ? null : JsonNode.Parse(firstJson); }
        catch (JsonException) { return []; }
        return (node as JsonArray ?? []).OfType<JsonObject>().Take(MaxFirst)
            .Select(o => new FieldOption { Value = EntityJson.Str(o["value"]) ?? "", Label = o["label"]?.Deserialize<TranslatableText>(PemsJson.Options) ?? TranslatableText.Literal("") }).ToList();
    }

    /// <summary><paramref name="rows"/> with the fixed options before them; a row whose value a fixed option has is left out (the fixed one stands for it).</summary>
    public static IReadOnlyList<FieldOption> WithFirst(string? firstJson, IReadOnlyList<FieldOption> rows)
    {
        var first = First(firstJson);
        if (first.Count == 0) return rows;
        var values = first.Select(f => f.Value).ToHashSet(StringComparer.Ordinal);
        return [.. first, .. rows.Where(r => !values.Contains(r.Value))];
    }

    /// <summary>
    /// The definition check of <c>exclude</c>: a model (module.model) or an entity, a <c>match</c> of 1 to 5 pairs (exactly one when <paramref name="single"/>: its own side is then
    /// <paramref name="ownValue"/>, the value of the options) and an optional <c>where</c> of plain values (<c>param:name</c> from the request).
    /// </summary>
    public static void CheckExclude(JsonObject? parameters, List<DefinitionFieldError> errors, bool single = false, string? ownValue = null)
    {
        if (parameters?["exclude"] is not { } node) return;
        // the own side of an entity's options is a property (the value), checked below; the rest has the shape of a notExists
        var shape = node.DeepClone();
        if (single && shape is JsonObject shaped && shaped["match"] is JsonObject { Count: 1 } one) one[one.First().Key] = "id";
        if (!RecordFilter.IsWhere(new JsonObject { [RecordWhere.NotExists] = shape }) || node is JsonObject withUser && new[] { "user", "userId", "employee" }.Any(k => withUser[k] is not null))
            errors.Add(new("/exclude", "wrong-type", "Def_Err_Type", "exclude is { model (module.model) or entity, match: { its field: a field of the option row }, where: { its field: value } }: the rows that have such a row are left out."));
        else if (single && (((JsonObject)node)["match"] is not JsonObject { Count: 1 } match || EntityJson.Str(match.First().Value) != ownValue))
            errors.Add(new("/exclude/match", "wrong-type", "Def_Err_Type", "Here match has one pair, and its own side is the value of the options (for example { \"employee\": \"EmployeeId\" } with value EmployeeId)."));
    }

    public const int MaxOnly = 5;

    /// <summary>
    /// The definition check of <c>only</c> (SCRUM-1250, wave 2d): an optional <c>when</c> (a request parameter name), and <c>any</c>, 1 to <see cref="MaxOnly"/> sets of the shape of <c>exclude</c>
    /// with one <c>match</c> pair whose own side is a property of the entity (<paramref name="isProperty"/>). The where of the options does not hold an OR group or that property itself.
    /// </summary>
    public static void CheckOnly(JsonObject? parameters, List<DefinitionFieldError> errors, Func<string, bool> isProperty)
    {
        if (parameters?["only"] is not { } node) return;
        if (node is not JsonObject only || only.Any(p => !CatalogInputs.Of("options.only").Contains(p.Key)) || only["any"] is not JsonArray { Count: >= 1 and <= MaxOnly } any
            || only["when"] is { } when && (EntityJson.Str(when) is not { } name || !System.Text.RegularExpressions.Regex.IsMatch(name, "^[A-Za-z][A-Za-z0-9]*$")))
        {
            errors.Add(new("/only", "wrong-type", "Def_Err_Type", $"only is {{ when (a request parameter, optional), any: 1 to {MaxOnly} sets of the shape of exclude }}: the rows that match one of the sets are kept."));
            return;
        }
        var owns = new List<string>();
        for (var i = 0; i < any.Count; i++)
        {
            var shape = any[i]?.DeepClone();
            if (shape is not JsonObject set || set["match"] is not JsonObject { Count: 1 } match || EntityJson.Str(match.First().Value) is not { } own || !isProperty(own))
            {
                errors.Add(new($"/only/any/{i}", "wrong-type", "Def_Err_Type", "A set is { model (module.model) or entity, match: { its field: a property of the option row }, where } (one pair)."));
                continue;
            }
            owns.Add(own);
            match[match.First().Key] = "id";
            if (!StripFrom(set, 0) || !RecordFilter.IsWhere(new JsonObject { [RecordWhere.NotExists] = shape }) || new[] { "user", "userId", "employee" }.Any(k => set[k] is not null))
                errors.Add(new($"/only/any/{i}", "wrong-type", "Def_Err_Type", "A set is { model (module.model) or entity, match: { its field: a property of the option row }, where } (one pair)."));
        }
        if (parameters["where"] is JsonObject where && (where.ContainsKey(EntityFilters.OrKey) || owns.Any(where.ContainsKey)))
            errors.Add(new("/only", "overlap", "Def_Err_Overlap", "With only, the where has no OR group and does not name a property a set matches."));
    }

    /// <summary>
    /// A where value <c>{ "from": { entity or model, "pick": a field, "where": { plain values } } }</c> (one level, the space of a key) is checked here and put by a plain value, so the rest of the set
    /// is checked with the grammar of <c>exclude</c>. False when its shape is wrong.
    /// </summary>
    private static bool StripFrom(JsonObject set, int depth)
    {
        if (set["where"] is not JsonObject where) return true;
        foreach (var (name, value) in where.ToList())
        {
            if (value is not JsonObject { Count: 1 } one || one["from"] is not JsonObject from) continue;
            if (depth > 0 || from.Any(p => !CatalogInputs.Of("options.from").Contains(p.Key)) || (from["entity"] is null) == (from["model"] is null) || EntityJson.Str(from["pick"]) is null
                || from["where"] is not JsonObject inner || inner.Any(p => p.Value is JsonObject or JsonArray)) return false;
            where[name] = "x";
        }
        return true;
    }

    /// <summary>The definition check of <c>keepCurrent</c>: the stored row's id (<c>param:name</c>) and the suffix text; the parameters name the model and field that hold the value.</summary>
    public static void CheckKeepCurrent(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters?["keepCurrent"] is not { } node) return;
        if (node is not JsonObject keep || keep.Any(p => !CatalogInputs.Of("options.keep").Contains(p.Key)) || EntityJson.Str(keep["id"]) is not { } id || !id.StartsWith("param:", StringComparison.Ordinal) || id.Length == 6
            || !KindChecks.IsText(keep["suffix"]) || parameters["model"] is null || parameters["field"] is null)
            errors.Add(new("/keepCurrent", "wrong-type", "Def_Err_Type", "keepCurrent is { id: \"param:name\", suffix: a text in fa and en } and comes with model and field."));
    }

    /// <summary>The value the <c>only</c> sets give for one set as the branch it adds to the where: its own property is among the values (<c>in</c>).</summary>
    public static JsonObject InBranch(string own, IEnumerable<string> values)
        => new() { [own] = new JsonObject { ["in"] = new JsonArray(values.Select(v => (JsonNode?)JsonValue.Create(v)).ToArray()) } };

    /// <summary>
    /// The where with the branches of <c>only</c> put in: one branch is ANDed; two or more are an OR group (the where holds none, <see cref="CheckOnly"/>). Null when there is no branch: no
    /// row can pass (fail closed).
    /// </summary>
    public static JsonObject? WithBranches(JsonObject? where, IReadOnlyList<JsonObject> branches)
    {
        if (branches.Count == 0) return null;
        var result = (JsonObject?)where?.DeepClone() ?? new JsonObject();
        if (branches.Count == 1) foreach (var (k, v) in branches[0]) result[k] = v?.DeepClone();
        else result[EntityFilters.OrKey] = new JsonArray(branches.Select(b => (JsonNode?)b.DeepClone()).ToArray());
        return result;
    }

    /// <summary>The label of the kept current value: the name with the suffix, in every language of the suffix.</summary>
    public static TranslatableText Marked(string name, TranslatableText suffix)
        => suffix.IsEmpty ? TranslatableText.Literal(name) : TranslatableText.From(suffix.Texts.Select(t => KeyValuePair.Create<string, string?>(t.Key, name + " (" + t.Value + ")")));
}
