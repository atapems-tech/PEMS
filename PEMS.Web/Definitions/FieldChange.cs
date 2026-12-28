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
            { errors.Add(new(at, "wrong-type", "Def_Err_Type", 
                "changed maps a field to { from, values }.", "changed هر فیلد را به ‎{ from, values }‎ نگاشت می‌کند.")); return; }
        var columns = (root["adopt"] as JsonObject)?["columns"] as JsonObject;
        foreach (var (field, value) in entries)
        {
            var here = $"{at}/{field}";
            if (!fields.Contains(field))
                { errors.Add(new(here, "unknown-field", "Def_Err_UnknownField", $"'{field}' is not a field of the model.", $"«{field}» فیلدِ مدل نیست."));
                    continue; }
            if (value is not JsonObject entry)
                { errors.Add(new(here, "wrong-type", "Def_Err_Type", "A changed field is { from, values }.", "فیلدِ تغییرکرده به شکل ‎{ from, values }‎ است."));
                    continue; }
            KindChecks.UnknownProperties(entry, here, Allowed, errors);
            if (Str(entry["values"]) is not (ConvertValues or EmptyValues))
                errors.Add(new(here + "/values", "required", "Def_Err_Required",
                    "values is convert (what fits the new type is taken over) or "
                    + "empty (the field starts empty).", "values یا convert است (آنچه در نوع تازه جا می‌شود منتقل می‌شود) یا empty (فیلد خالی شروع می‌کند)."));
            var change = Parse(entry);
            if (entry["type"] is { } type && !(Str(type) is { } named && ModelDefinitionKind.Types.Contains(named)))
                errors.Add(new(here + "/type", "wrong-type", "Def_Err_Type",
                    "type is the old type of the field, one of the field types.", "type نوعِ پیشینِ فیلد است، یکی از نوع‌های فیلد."));
            if ((entry["from"] is null || change.Column is not null) && !(root["adopt"] is JsonObject && IsColumn(change.Column)))
                errors.Add(new(here + "/from", "wrong-type", "Def_Err_Type",
                    "from is the old type of the field, or its old entry of adopt.columns "
                    + "when the model adopts a table.", "from نوعِ پیشینِ فیلد است، یا نگاشتِ پیشینِ آن در adopt.columns اگر مدل جدولی را می‌پذیرد."));
            if (columns?.ContainsKey(field) == true)
                errors.Add(new(here, "overlap", "Def_Err_Type",
                    $"'{field}' still names its old column in adopt.columns; take that entry away, so the field gets a column "
                    + "of its new type.", $"«{field}» هنوز ستونِ پیشینش را در adopt.columns نام می‌برد؛ آن را بردارید تا فیلد ستونی از نوعِ تازه بگیرد."));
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
