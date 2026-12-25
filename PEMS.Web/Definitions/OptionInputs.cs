using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2, P7): the inputs of <c>record-options</c> that change the list around its rows.
/// <c>"first": [ { "value": "", "label": { "fa": "بک‌لاگ", "en": "Backlog" } } ]</c>: 1 to 5 fixed options put before the rows ("no sprint", "all").
/// <c>"exclude": { "model": "example.member", "match": { "employee": "EmployeeId" }, "where": { "work-space": "param:id" } }</c>: the rows for which a row of the named model (or
/// <c>entity</c>) exists with <c>match</c> (its field to a field of the option row) and the fixed <c>where</c> are left out; the short form of a <c>notExists</c> in the where.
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

    /// <summary>The definition check of <c>exclude</c>: a model (module.model) or an entity, a <c>match</c> of 1 to 5 pairs and an optional <c>where</c> of plain values (<c>param:name</c> from the request).</summary>
    public static void CheckExclude(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters?["exclude"] is not { } node) return;
        if (!RecordFilter.IsWhere(new JsonObject { [RecordWhere.NotExists] = node.DeepClone() }) || node is JsonObject withUser && new[] { "user", "userId", "employee" }.Any(k => withUser[k] is not null))
            errors.Add(new("/exclude", "wrong-type", "Def_Err_Type", "exclude is { model (module.model) or entity, match: { its field: a field of the option row }, where: { its field: value } }: the rows that have such a row are left out."));
    }

    /// <summary>The label of the kept current value: the name with the suffix, in every language of the suffix.</summary>
    public static TranslatableText Marked(string name, TranslatableText suffix)
        => suffix.IsEmpty ? TranslatableText.Literal(name) : TranslatableText.From(suffix.Texts.Select(t => KeyValuePair.Create<string, string?>(t.Key, name + " (" + t.Value + ")")));
}
