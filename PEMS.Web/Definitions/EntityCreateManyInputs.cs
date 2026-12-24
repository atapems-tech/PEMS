using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1): three inputs of entity.createMany, so a snapshot of several lists into one child list is a definition:
//   1. the map kind "text": a text whose places may read the row a source row points to and may carry a format; every place is replaced and nothing around an empty one is dropped
//      (the kind "template" drops an empty place with the text that joins it):
//        "Description": { "text": "{Parent.Number} - {Place} - until {ValidUntil:yyyy-MM-dd HH:mm}" }
//      {Reference.Property}: Reference is a reference of the source entity to a registered entity, Property one of its readable properties (an empty reference gives an empty text);
//      {Property:format}: the format of a date or a number (invariant culture).
//   2. a source of text lines instead of an entity:
//        { "lines": "notes", "map": { "ParentId": { "input": "id" }, "Kind": { "value": "Note" }, "Text": { "from": "line" } } }
//      one row per non-empty line (trimmed) of the invocation value it names (a posted value or one an earlier step passed in).
//   3. the step's "permission" (the right of the action the step belongs to, as on entity.update) also stands for the read of the sources and of the rows they point to; without it
//      each source and each pointed-to entity is read under its own read right. The row scope of a source applies in both cases.

/// <summary>The template places and the line source of <c>entity.createMany</c>.</summary>
public static class EntityCreateManyInputs
{
    private static readonly Regex Place = new(@"\{([A-Za-z_][A-Za-z0-9_]*)(?:\.([A-Za-z_][A-Za-z0-9_]*))?(?::([^{}]{1,40}))?\}", RegexOptions.CultureInvariant);

    /// <summary>The registered entity a reference property of <paramref name="from"/> points to; null when the name is not such a reference.</summary>
    public static EntityRegistration? Target(EntityRegistration from, string reference, EntityCatalog catalog)
        => from.ClrType.GetProperty(reference) is { } pi && pi.PropertyType.IsClass && pi.PropertyType != typeof(string) && catalog.Get(pi.PropertyType.Name) is { } target && target.ClrType == pi.PropertyType ? target : null;

    /// <summary>Whether a template with a pointed-to or formatted place fits the source: at least one place, no stray brace, every place readable.</summary>
    public static bool Fits(string? template, EntityRegistration from, EntityCatalog catalog)
    {
        if (string.IsNullOrWhiteSpace(template)) return false;
        var places = Place.Matches(template);
        if (places.Count == 0 || Place.Replace(template, "").Any(c => c is '{' or '}')) return false;
        foreach (Match m in places)
        {
            var (name, property) = (m.Groups[1].Value, m.Groups[2].Value);
            if (m.Groups[2].Success ? Target(from, name, catalog) is not { } target || !target.Readable.Contains(property) || target.ClrType.GetProperty(property) is null
                                    : !from.Readable.Contains(name) || from.ClrType.GetProperty(name) is null) return false;
        }
        return true;
    }

    /// <summary>The references the texts of a source's map read (<c>{Reference.Property}</c>), once each.</summary>
    public static IReadOnlyList<string> References(JsonObject map)
        => map.Select(m => m.Value is JsonObject s ? EntityJson.Str(s["text"]) : null).Where(t => t is not null)
            .SelectMany(t => Place.Matches(t!).Where(m => m.Groups[2].Success).Select(m => m.Groups[1].Value)).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>The rows a source row points to, by reference name, each read by the key the source row holds (null when the reference is empty or the row is gone).</summary>
    public static async Task<Dictionary<string, object?>> PointedAsync(PEMSDbContext db, EntityRegistration from, object sourceRow, IReadOnlyList<string> references, CancellationToken ct)
    {
        var pointed = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var reference in references)
        {
            var key = db.Model.FindEntityType(from.ClrType)?.FindNavigation(reference)?.ForeignKey.Properties is { Count: 1 } keys ? keys[0].PropertyInfo?.GetValue(sourceRow) : null;
            pointed[reference] = key is null ? null : await db.FindAsync(from.ClrType.GetProperty(reference)!.PropertyType, [key], ct);
        }
        return pointed;
    }

    /// <summary>The text of a template for one source row: each place is the value as the steps show it, or in its format; a place of an empty reference is empty.</summary>
    public static string Compose(string template, object sourceRow, IReadOnlyDictionary<string, object?> pointed)
        => Place.Replace(template, m =>
        {
            var row = m.Groups[2].Success ? pointed.GetValueOrDefault(m.Groups[1].Value) : sourceRow;
            var value = row?.GetType().GetProperty(m.Groups[2].Success ? m.Groups[2].Value : m.Groups[1].Value)?.GetValue(row);
            return m.Groups[3].Success && value is IFormattable formattable ? formattable.ToString(m.Groups[3].Value, CultureInfo.InvariantCulture) : EntityJson.Show(value);
        });

    /// <summary>Whether a source is a line source (<c>lines</c> instead of <c>entity</c>).</summary>
    public static bool IsLines(JsonObject source) => source["lines"] is not null;

    /// <summary>The checks of a line source: <c>lines</c> names a value, the map sets writable properties from the line, a constant or a value of the invocation.</summary>
    public static IEnumerable<DefinitionFieldError> CheckLines(JsonObject source, EntityRegistration child, string at)
    {
        foreach (var p in source) if (!CatalogInputs.Of("action:entity.createMany.lines").Contains(p.Key)) yield return new($"{at}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a line source.");
        if (string.IsNullOrWhiteSpace(EntityJson.Str(source["lines"]))) yield return new($"{at}/lines", "wrong-type", "Def_Err_Type", "lines is the name of a value of the action whose text lines become rows.");
        if (source["map"] is not JsonObject { Count: > 0 } map) { yield return new($"{at}/map", "required", "Def_Err_Required", "map is required: property of the new row to its value."); yield break; }
        foreach (var (prop, spec) in map)
        {
            var pi = child.ClrType.GetProperty(prop);
            if (!child.Writable.Contains(prop) || pi is null || !EntityJson.Supported(pi.PropertyType))
                yield return new($"{at}/map/{prop}", "not-writable", "Def_Err_NotWritable", $"'{prop}' is not a writable property of {child.Name}.");
            var kind = spec is JsonObject { Count: 1 } one ? one.First().Key : null;
            var node = kind is null ? null : ((JsonObject)spec!)[kind];
            var fits = kind switch
            {
                "from" => EntityJson.Str(node) == "line",
                "value" => node is null or JsonValue,
                "input" => !string.IsNullOrWhiteSpace(EntityJson.Str(node)),
                _ => false,
            };
            if (!fits) yield return new($"{at}/map/{prop}", "wrong-type", "Def_Err_Type", "A map value of a line source is one of { from: \"line\" }, { value } or { input }.");
        }
    }

    /// <summary>The non-empty lines of a text, trimmed, in their order.</summary>
    public static string[] Lines(string? text) => string.IsNullOrWhiteSpace(text) ? [] : text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
