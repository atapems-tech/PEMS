using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// what a published field was before its type changed and what becomes of its values, one entry of <c>storage.changed</c>:
/// <c>{ "due": { "from": "text", "values": "convert" } }</c>. <c>from</c> is the old field type (<see cref="Type"/>), or, for a field that was a column of an
/// adopted table, its old entry of <c>adopt.columns</c> (<see cref="Column"/>), so a value map or a reference is read as it always was, and <c>type</c> names
/// its old type. Without an entry a column is never made anew; the schema only tells the difference.
/// </summary>
public sealed record FieldChange(string? Type, JsonNode? Column, bool Convert)
{
    public const string Property = "changed", ConvertValues = "convert", EmptyValues = "empty";

    private static readonly CatalogInputs Allowed = CatalogInputs.Of("model.changed");

    /// <summary>The entries of a model payload, by field.</summary>
    public static IReadOnlyDictionary<string, FieldChange> Of(JsonObject root)
        => (root[Property] as JsonObject ?? []).Where(p => p.Value is JsonObject)
            .ToDictionary(p => p.Key, p => Parse((JsonObject)p.Value!), StringComparer.Ordinal);

    private static FieldChange Parse(JsonObject entry)
    {
        var type = Str(entry["from"]) is { } word && ModelDefinitionKind.Types.Contains(word) ? word : null;
        return new(type ?? Str(entry["type"]), type is null ? entry["from"] : null, Str(entry["values"]) == ConvertValues);
    }

    /// <summary>The <c>adopt</c> of a model with the old columns of its changed fields mapped again; as it stands when no field left its column.</summary>
    public static JsonNode? EarlierAdopt(JsonObject root)
    {
        var left = Of(root).Where(c => c.Value.Column is not null).ToList();
        if (left.Count == 0 || root["adopt"] is not JsonObject adopt) return root["adopt"];
        var earlier = (JsonObject)adopt.DeepClone();
        if (earlier["columns"] is not JsonObject columns) earlier["columns"] = columns = [];
        foreach (var (field, change) in left) columns[field] ??= change.Column!.DeepClone();
        return earlier;
    }

    /// <summary>The adoption of a model payload, with what it was before (<see cref="ModelAdoption.Earlier"/>).</summary>
    public static ModelAdoption? Adoption(JsonObject root)
    {
        var before = EarlierAdopt(root);
        var now = ModelAdoption.Parse(root["adopt"]);
        return now is null || ReferenceEquals(before, root["adopt"]) ? now : now with { Earlier = ModelAdoption.Parse(before) };
    }

    /// <summary>The definition check of <c>changed</c>.</summary>
    public static void Validate(JsonObject root, IReadOnlyCollection<string> fields, List<DefinitionFieldError> errors)
    {
        if (root[Property] is not { } node) return;
        const string at = "/" + Property;
        if (node is not JsonObject entries)
            { errors.Add(DefinitionFieldError.Told(at, "wrong-type", "Def_Err_Type", InBoth("changed.shape"))); return; }
        var columns = (root["adopt"] as JsonObject)?["columns"] as JsonObject;
        foreach (var (field, value) in entries)
        {
            var here = $"{at}/{field}";
            if (!fields.Contains(field))
                { errors.Add(DefinitionFieldError.Told(here, "unknown-field", "Def_Err_UnknownField", InBoth("changed.unknownField", field)));
                    continue; }
            if (value is not JsonObject entry)
                { errors.Add(DefinitionFieldError.Told(here, "wrong-type", "Def_Err_Type", InBoth("changed.entryShape")));
                    continue; }
            errors.ExpectOnly(entry, Allowed, here);
            if (Str(entry["values"]) is not (ConvertValues or EmptyValues))
                errors.Add(DefinitionFieldError.Told(here + "/values", "required", "Def_Err_Required", InBoth("changed.values")));
            var change = Parse(entry);
            if (entry["type"] is { } type && !(Str(type) is { } named && ModelDefinitionKind.Types.Contains(named)))
                errors.Add(DefinitionFieldError.Told(here + "/type", "wrong-type", "Def_Err_Type", InBoth("changed.type")));
            if ((entry["from"] is null || change.Column is not null) && !(root["adopt"] is JsonObject && IsColumn(change.Column)))
                errors.Add(DefinitionFieldError.Told(here + "/from", "wrong-type", "Def_Err_Type",
                    InBoth("changed.from")));
            if (columns?.ContainsKey(field) == true)
                errors.Add(DefinitionFieldError.Told(here, "overlap", "Def_Err_Type",
                    InBoth("changed.stillAdopted", field)));
        }
    }

    /// <summary>
    /// What the undo of a change set adds to the model <paramref name="before"/> the set, given the model <paramref name="mine"/> it published: a field whose
    /// type the set changed changes back as a change of its own, so what was entered since is taken over and what did not fit comes back from the archive
    /// (<see cref="FieldRetype"/>); a field that left its old column stays out of it. True when something was added. Pure.
    /// </summary>
    public static bool Undo(JsonObject before, JsonObject mine)
    {
        static JsonObject Storage(JsonObject model)
        {
            if (!DefinitionSections.IsSectioned(DefinitionSections.Model, model)) return model;
            if (model["storage"] is not JsonObject storage) model["storage"] = storage = [];
            AdoptedColumns.WriteOut(storage["adopt"] as JsonObject, model["fields"]);
            StandardTexts.WriteOut(model["fields"]);
            return storage;
        }
        static JsonObject? Columns(JsonObject storage) => (storage["adopt"] as JsonObject)?["columns"] as JsonObject;
        static Dictionary<string, JsonObject> Fields(JsonObject model)
            => Objects(model["fields"]).Where(f => Str(f["slug"]) is not null).DistinctBy(f => Str(f["slug"]))
                .ToDictionary(f => Str(f["slug"])!, StringComparer.Ordinal);

        var (to, from) = (Storage(before), Storage(mine));
        var (had, has) = (Fields(before), Fields(mine));
        var undone = false;
        foreach (var (slug, field) in has)
        {
            var left = Columns(from)?[slug];
            if (!had.TryGetValue(slug, out var old))   // a field the set added comes back retired, with the old column it named
            {
                if (left is not null && Columns(to) is { } columns) columns[slug] ??= left.DeepClone();
                continue;
            }
            if ((from[Property] as JsonObject)?[slug] is null) continue;   // its column was never made anew
            var mapped = left is null ? Columns(to)?[slug] : null;
            if (mapped is null && new[] { "type", "maxLength", "precision", "scale" }.All(p => JsonNode.DeepEquals(old[p], field[p]))) continue;
            Columns(to)?.Remove(slug);
            if (to[Property] is not JsonObject changed) to[Property] = changed = [];
            var earlier = Of(to).GetValueOrDefault(slug);
            changed[slug] = (mapped ?? earlier?.Column) is { } column
                ? new JsonObject { ["from"] = column.DeepClone(), ["type"] = mapped is null ? earlier?.Type : Str(old["type"]), ["values"] = ConvertValues }
                : new JsonObject { ["from"] = Str(field["type"]), ["values"] = ConvertValues };
            undone = true;
        }
        return undone;
    }

    // a plain name, or a map one of the shapes of adopt.columns reads; the names inside are checked when the table is resolved (ModelAdoptions.Resolve)
    private static bool IsColumn(JsonNode? column) => Str(column) is { Length: > 0 }
        || AdoptedValues.Parse(column) is not null || AdoptedReference.Parse(column) is not null || AdoptedChild.Parse(column) is not null
            || AdoptedLinks.Parse(column) is not null;
}
