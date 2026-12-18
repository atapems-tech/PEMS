using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2, P7): two inputs the option providers share (<c>record-options</c>, <c>entity-options</c>).
/// <c>"first": [ { "value": "", "label": { "fa": "بک‌لاگ", "en": "Backlog" } } ]</c>: 1 to 5 fixed options put before the rows ("no sprint", "all").
/// <c>"exclude": { "model": "tasks.member", "match": { "employee": "EmployeeId" }, "where": { "work-space": "param:id" } }</c>: the rows for which a row of the named model (or
/// <c>entity</c>) exists with <c>match</c> (its field to a field of the option row) and the fixed <c>where</c> are left out; the short form of a <c>notExists</c> in the where.
/// </summary>
public static class OptionInputs
{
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
}
