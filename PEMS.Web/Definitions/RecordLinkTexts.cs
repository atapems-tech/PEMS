using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// a read-time column of a record grid that shows the rows a link-list field (ModelAdoption.Links, P4) links, as one text:
//   "linkTexts": [ { "name": "causes", "field": "causes", "model": "plant.cause", "label": "name", "second": "name-fa", "active": "is-active", "separator": ",
//   " } ]
// "field" is one of the grid's fields (the comma list of linked ids), "model" the model of the linked rows, "label" its field shown, "second" a field added
// after " / " when it is not empty, "active" a yes or no field: only the rows where it is true are shown. The texts are in the order of the label. The linked
// rows are read with the model's own read right or a grant of it: a reader without them sees an empty column.
public static class RecordLinkTexts
{
    public const string Key = "linkTexts";
    public const int MaxColumns = 5;
    private static readonly CatalogInputs Properties = CatalogInputs.Of("record.linkTexts");

    public static void Check(JsonObject? parameters, IReadOnlyCollection<string> fields, List<DefinitionFieldError> errors)
    {
        if (parameters?[Key] is not { } node) return;
        if (node is not JsonArray list || list.Count is 0 or > MaxColumns || list.Any(x => x is not JsonObject))
        {
            errors.WrongType("/" + Key, $"{Key} is a list of 1 to {MaxColumns} objects.");
            return;
        }
        for (var i = 0; i < list.Count; i++)
        {
            var column = (JsonObject)list[i]!;
            var at = $"/{Key}/{i}";
            errors.ExpectOnly(column, Properties, at, "a property of a link text");
            if (Str(column["name"]) is not { } name || !RecordLookups.ColumnName.IsMatch(name) || fields.Contains(name))
                errors.WrongType(at + "/name", "name is a new column of the rows (letters and digits, a letter first).");
            if (Str(column["field"]) is not { } field || !fields.Contains(field))
                errors.NotExposed(at + "/field", "field is one of the fields of the source: the link-list field whose linked rows are shown.");
            if (!IsModelName(column["model"])) errors.Required(at + "/model", "A link text names the model of the linked rows (model).");
            if (!IsSlug(column["label"])) errors.Required(at + "/label", "A link text names the field shown (label).");
            foreach (var optional in new[] { "second", "active" })
                if (column[optional] is { } given && !IsSlug(given))
                    errors.WrongType($"{at}/{optional}", $"{optional} names a field of the model.");
            if (column["separator"] is { } separator && Str(separator) is not { Length: >= 1 and <= 5 })
                errors.WrongType(at + "/separator", "separator is a text of 1 to 5 characters (\", \" when left out).");
        }
    }

    /// <summary>The text of one row: the labels of the linked rows in the order of the label, the inactive ones left out. Pure.</summary>
    public static string Compose(IEnumerable<int> ids, IReadOnlyDictionary<int, Dictionary<string, object?>> values, string label, string? second,
        string? active, string separator)
        => string.Join(separator, ids.Distinct().Select(id => values.GetValueOrDefault(id)).OfType<Dictionary<string, object?>>()
            .Where(row => active is null || row.GetValueOrDefault(active) is true)
            .Select(row => (Label: Convert.ToString(row.GetValueOrDefault(label)) ?? "", Second: second is null ? null
                : Convert.ToString(row.GetValueOrDefault(second))))
            .OrderBy(x => x.Label, StringComparer.CurrentCulture)
            .Select(x => string.IsNullOrWhiteSpace(x.Second) ? x.Label : x.Label + " / " + x.Second));

    /// <summary>Adds the link texts of the request to the rows of the page.</summary>
    internal static async Task ApplyAsync(IServiceProvider services, IReadOnlyList<Dictionary<string, object?>> rows,
        IReadOnlyDictionary<string, string?> parameters, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        if (rows.Count == 0 || parameters.GetValueOrDefault(Key) is not { } json || JsonNode.Parse(json) is not JsonArray list) return;
        static List<int> Ids(object? value)
            => (Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "")
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(t => int.TryParse(t, out var n) ? n : 0).Where(n => n > 0).ToList();
        foreach (var column in list.OfType<JsonObject>())
        {
            if (Str(column["name"]) is not { } name || Str(column["field"]) is not { } field || Str(column["model"]) is not { } key
                || Str(column["label"]) is not { } label) continue;
            var second = Str(column["second"]);
            var active = Str(column["active"]);
            var linked = rows.Select(row => Ids(row.GetValueOrDefault(field))).ToList();
            var properties = new[] { label, second, active }.OfType<string>().Distinct(StringComparer.Ordinal).ToList();
            var values = await services.GetRequiredService<RecordTypeRegistry>().GetAsync(key, ct) is { } target
                && await RecordFieldGrants.ReaderAsync(services, target, column, properties, roles, ct) is not null
                ? await LookupTargets.RowsAsync(services, key, properties, linked.SelectMany(x => x).Distinct().ToList(), ct) : null;
            for (var i = 0; i < rows.Count; i++)
                rows[i][name] = values is null ? "" : Compose(linked[i], values, label, second, active, Str(column["separator"]) ?? ", ");
        }
    }
}
