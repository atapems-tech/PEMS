using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1): a read-time column of a record grid that shows the rows a link-list field (ModelAdoption.Links, P4) links, as one text:
//   "linkTexts": [ { "name": "causes", "field": "causes", "entity": "Name", "label": "Name", "second": "NameFa", "active": "IsActive", "separator": ", " } ]
// "field" is one of the grid's fields (the comma list of linked ids), "entity" the catalog entity of the linked rows, "label" its property shown, "second" a property added after " / "
// when it is not empty, "active" a bool property: only the rows where it is true are shown. The texts are in the order of the label. The linked rows are read with the entity's own
// read rights (RecordEntityLookups.ValuesAsync): a reader without them sees an empty column.
public static class RecordLinkTexts
{
    public const string Key = "linkTexts";
    public const int MaxColumns = 5;
    private static readonly HashSet<string> Properties = new(StringComparer.Ordinal) { "name", "field", "entity", "label", "second", "active", "separator" };

    private static bool IsProperty(string? name) => name is { Length: > 0 and <= 64 } && char.IsAsciiLetter(name[0]) && name.All(char.IsAsciiLetterOrDigit);

    /// <summary>The names of the columns this input adds.</summary>
    public static IReadOnlyList<string> Added(JsonObject? parameters)
        => (parameters?[Key] as JsonArray ?? []).OfType<JsonObject>().Select(o => EntityJson.Str(o["name"])).OfType<string>().ToList();

    public static void Check(JsonObject? parameters, IReadOnlyCollection<string> fields, List<DefinitionFieldError> errors)
    {
        if (parameters?[Key] is not { } node) return;
        if (node is not JsonArray list || list.Count is 0 or > MaxColumns || list.Any(x => x is not JsonObject))
        {
            errors.Add(new("/" + Key, "wrong-type", "Def_Err_Type", $"{Key} is a list of 1 to {MaxColumns} objects."));
            return;
        }
        for (var i = 0; i < list.Count; i++)
        {
            var column = (JsonObject)list[i]!;
            var at = $"/{Key}/{i}";
            foreach (var p in column) if (!Properties.Contains(p.Key)) errors.Add(new($"{at}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a link text."));
            if (EntityJson.Str(column["name"]) is not { } name || !RecordLookups.ColumnName.IsMatch(name) || fields.Contains(name))
                errors.Add(new(at + "/name", "wrong-type", "Def_Err_Type", "name is a new column of the rows (letters and digits, a letter first)."));
            if (EntityJson.Str(column["field"]) is not { } field || !fields.Contains(field))
                errors.Add(new(at + "/field", "not-exposed", "Def_Err_NotReadable", "field is one of the fields of the source: the link-list field whose linked rows are shown."));
            if (!IsProperty(EntityJson.Str(column["entity"]))) errors.Add(new(at + "/entity", "required", "Def_Err_Required", "A link text names the entity of the linked rows (entity)."));
            if (!IsProperty(EntityJson.Str(column["label"]))) errors.Add(new(at + "/label", "required", "Def_Err_Required", "A link text names the property shown (label)."));
            foreach (var optional in new[] { "second", "active" })
                if (column[optional] is { } given && !IsProperty(EntityJson.Str(given))) errors.Add(new($"{at}/{optional}", "wrong-type", "Def_Err_Type", $"{optional} names a property of the entity."));
            if (column["separator"] is { } separator && EntityJson.Str(separator) is not { Length: >= 1 and <= 5 })
                errors.Add(new(at + "/separator", "wrong-type", "Def_Err_Type", "separator is a text of 1 to 5 characters (\", \" when left out)."));
        }
    }

    /// <summary>The text of one row: the labels of the linked rows in the order of the label, the inactive ones left out. Pure.</summary>
    public static string Compose(IEnumerable<int> ids, IReadOnlyDictionary<int, Dictionary<string, object?>> values, string label, string? second, string? active, string separator)
        => string.Join(separator, ids.Distinct().Select(id => values.GetValueOrDefault(id)).OfType<Dictionary<string, object?>>()
            .Where(row => active is null || row.GetValueOrDefault(active) is true)
            .Select(row => (Label: Convert.ToString(row.GetValueOrDefault(label)) ?? "", Second: second is null ? null : Convert.ToString(row.GetValueOrDefault(second))))
            .OrderBy(x => x.Label, StringComparer.CurrentCulture)
            .Select(x => string.IsNullOrWhiteSpace(x.Second) ? x.Label : x.Label + " / " + x.Second));

    /// <summary>Adds the link texts of the request to the rows of the page.</summary>
    internal static async Task ApplyAsync(IServiceProvider services, IReadOnlyList<Dictionary<string, object?>> rows, IReadOnlyDictionary<string, string?> parameters, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        if (rows.Count == 0 || parameters.GetValueOrDefault(Key) is not { } json || JsonNode.Parse(json) is not JsonArray list) return;
        static List<int> Ids(object? value)
            => (Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(t => int.TryParse(t, out var n) ? n : 0).Where(n => n > 0).ToList();
        foreach (var column in list.OfType<JsonObject>())
        {
            if (EntityJson.Str(column["name"]) is not { } name || EntityJson.Str(column["field"]) is not { } field || EntityJson.Str(column["entity"]) is not { } entity || EntityJson.Str(column["label"]) is not { } label) continue;
            var second = EntityJson.Str(column["second"]);
            var active = EntityJson.Str(column["active"]);
            var linked = rows.Select(row => Ids(row.GetValueOrDefault(field))).ToList();
            var properties = new[] { label, second, active }.OfType<string>().Distinct(StringComparer.Ordinal).ToList();
            var values = await RecordEntityLookups.ValuesAsync(services, entity, properties, linked.SelectMany(x => x).Distinct().ToList(), roles, ct);
            for (var i = 0; i < rows.Count; i++)
                rows[i][name] = values is null ? "" : Compose(linked[i], values, label, second, active, EntityJson.Str(column["separator"]) ?? ", ");
        }
    }
}
