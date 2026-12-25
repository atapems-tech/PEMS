using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1): the number of a text field from an admin numbering scheme of a NAMED document type, with the project and the discipline of the row:
//   { "slug": "order-no", "type": "text", "required": true, "numberingScheme": { "type": "Order", "project": "project", "discipline": "discipline" } }
// On create the field's value is what INumberingService.ResolveNumberAsync answers for the typed value: without an active scheme of that type the typed number stays (an empty one is then
// refused by `required`), with a scheme that allows manual entry a typed number stays, otherwise the next number of the scheme (its project and discipline tokens read from the two lookup
// fields). It runs right after the defaults, before required, so a number the scheme gives satisfies `required`.
// SCRUM-1350: with `numbering` (a pattern of the model) next to it the scheme goes first and the pattern numbers what it leaves empty: "the administrator's scheme, else WO-2026-0001".

/// <summary>The <c>numberingScheme</c> of a field: the document type of the scheme and the lookup fields that give its project and discipline.</summary>
public sealed record NumberScheme(string Type, string? Project, string? Discipline);

public static class RecordNumberScheme
{
    public const string Property = "numberingScheme";
    private static readonly CatalogInputs Known = CatalogInputs.Of("model.field.numberingScheme");

    /// <summary>The scheme of a valid <c>numberingScheme</c>; null when the field has none or it does not validate.</summary>
    public static NumberScheme? Parse(JsonNode? node)
    {
        if (node is not JsonObject o || o.Any(p => !Known.Contains(p.Key))) return null;
        if (EntityJson.Str(o["type"]) is not { Length: > 0 and <= 100 } type || !type.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')) return null;
        string? Field(string key, out bool ok) { var name = EntityJson.Str(o[key]); ok = o[key] is null || name is not null && Slug.IsValid(name); return name; }
        var project = Field("project", out var projectOk);
        var discipline = Field("discipline", out var disciplineOk);
        return projectOk && disciplineOk ? new NumberScheme(type, project, discipline) : null;
    }

    /// <summary>The definition check of one field's <c>numberingScheme</c>.</summary>
    public static void Validate(JsonObject f, string? type, string at, JsonArray fields, List<DefinitionFieldError> errors)
    {
        if (f[Property] is not { } node) return;
        if (type != "text" || Parse(node) is not { } scheme)
        {
            errors.Add(new($"{at}/{Property}", "wrong-type", "Def_Err_Type",
                "numberingScheme is { \"type\": \"<document type of the numbering scheme>\", \"project\": \"<lookup field>\", \"discipline\": \"<lookup field>\" } on a text field."));
            return;
        }
        foreach (var name in new[] { scheme.Project, scheme.Discipline }.OfType<string>())
            if (!fields.OfType<JsonObject>().Any(o => EntityJson.Str(o["slug"]) == name && EntityJson.Str(o["type"]) == "lookup"))
                errors.Add(new($"{at}/{Property}", "unknown-field", "Def_Err_UnknownField", $"'{name}' is not a lookup field of the model."));
    }

    public static bool Any(RecordType type) => type.Fields.Any(f => f.Scheme is not null);

    /// <summary>
    /// Sets every field with a scheme to the number the numbering service answers for the row: the typed one, or the next of the scheme that no record has (<paramref name="taken"/>: field and number).
    /// Never refuses: an empty answer is left to <c>required</c>, a typed number that is taken to the unique rule.
    /// </summary>
    public static async Task<ActionOutcome?> ApplyAsync(IServiceProvider services, RecordType type, Dictionary<string, object?> row, Func<string, string, Task<bool>> taken)
    {
        if (services.GetService<INumberingService>() is not { } numbering) return null;
        foreach (var field in type.Fields.Where(f => f.Scheme is not null))
        {
            var scheme = field.Scheme!;
            var typed = row.GetValueOrDefault(field.Name) is { } value ? EntityJson.Show(value) : null;
            int? Id(string? lookup) => lookup is null ? null : RecordLookups.Id(row.GetValueOrDefault(lookup));
            row[field.Name] = await RecordNumbers.NextFreeAsync(() => numbering.ResolveNumberAsync(scheme.Type, typed, Id(scheme.Project), Id(scheme.Discipline)),
                async number => number != typed?.Trim() && await taken(field.Name, number));
        }
        return null;
    }
}
