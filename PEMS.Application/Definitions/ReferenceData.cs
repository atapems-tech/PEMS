using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PEMS.Application.Definitions;

// Reference data (lookups, templates, numbering schemes) that the product ships.

/// <summary>The owner of a list or a row: the platform ships and may update it; the application (the customer) owns it and nothing of ours overwrites
/// it.</summary>
public static class DataOwners
{
    public const string Platform = "platform";
    public const string Application = "application";
    public static bool IsOwner(string? owner) => owner is Platform or Application;
}

/// <summary>The <c>reference-data</c> definition: <c>{ "list": "unit-of-measure", "owner": "platform", "rows": [ { "key": "kg", "values": { "name": "Kilogram"
/// } } ] }</c>.</summary>
public sealed class ReferenceDataKind : IDefinitionKind
{
    public const int MaxRows = 5000;
    // a run of separators is allowed (LIST__VALUE keys of the shipped option lists)
    private static readonly Regex KeyShape = new("^[A-Za-z0-9]+([._-]+[A-Za-z0-9]+)*$", RegexOptions.Compiled);
    private static readonly Regex RecordTypeKey = new("^[a-z][a-z0-9]*(-[a-z0-9]+)*$", RegexOptions.Compiled);

    /// <summary>The model the rows go to (null: a platform list bound in ReferenceDataCatalog) and whether the list is sample data.</summary>
    public static (string? RecordType, bool Sample) Target(string payloadJson)
        => JsonNode.Parse(payloadJson) is JsonObject root ? (Str(root["recordType"]), On(root["sample"]))
            : (null, false);

    /// <summary>The field of a model whose value is each row's key (<c>keyField</c>); null: the model's only unique field.</summary>
    public static string? KeyField(string payloadJson) => JsonNode.Parse(payloadJson) is JsonObject root ? Str(root["keyField"]) : null;

    /// <summary>A target of the rows: the address <c>m.x</c> of a model.</summary>
    public static bool IsTargetKey(string key) => key.Length <= 100
        && (RecordTypeKey.IsMatch(key) || (key.Contains('.') && Slug.TryParseKey(SlugKinds.Model, key, out _, out _, out _)));

    /// <summary>The seed inputs of a list that writes into a model (all optional, none names a module or a model).</summary>
    public static SeedOptions Options(string payloadJson)
    {
        var root = JsonNode.Parse(payloadJson) as JsonObject ?? [];
        static IReadOnlyDictionary<string, string?> Texts(JsonNode? node)
            => (node as JsonObject ?? []).ToDictionary(p => p.Key, p => Str(p.Value)
            ?? p.Value?.ToJsonString(), StringComparer.Ordinal);
        var retire = root["retire"] as JsonObject;
        var legacy = root["legacy"] as JsonObject;
        return new SeedOptions(
            Str(retire?["field"]), retire?["value"] is { } rv ? (Str(rv) ?? rv.ToJsonString()) : null,
            Texts(root["defaults"]),
            (root["ensure"] as JsonArray ?? []).OfType<JsonObject>()
                .Select(e => new SeedEnsure(Str(e["recordType"]) ?? "", Str(e["key"]) ?? "", Texts(e["values"]))).ToList(),
            legacy is null ? null : new SeedLegacy(Str(legacy["list"])
                ?? "", Texts(legacy["names"])!, (legacy["keys"] as JsonArray ?? []).Select(Str).OfType<string>().ToList()),
            root["addMissing"] is JsonArray am ? am.Select(Str).OfType<string>().ToList() : null)
        {
            OnlyEmpty = On(root["onlyEmpty"]),
            File = root["file"] is JsonObject file
                ? new SeedFile(Str(file["name"]) ?? "", (file["columns"] as JsonArray ?? []).Select(Str).OfType<string>().ToList()) : null,
        };
    }

    public string Key => "reference-data";

    /// <summary>A definition is one list, or a bundle <c>{ "lists": [ { "key": "...", "list":..., "rows": [...] } ] }</c> holding the lists of one module. Each
    /// inner key is the list's own key (the key its rows are remembered under in ReferenceDataRowStates and the key a model's choice field names), so bundling
    /// changes no stored state.</summary>
    public static bool IsBundle(string payloadJson) => JsonNode.Parse(payloadJson) is JsonObject root && root.ContainsKey("lists");

    public static IReadOnlyList<(string Key, string PayloadJson)> Lists(string definitionKey, string payloadJson)
    {
        if (JsonNode.Parse(payloadJson) is not JsonObject root) return [];
        if (root["lists"] is not JsonArray lists) return [(definitionKey, payloadJson)];
        var result = new List<(string, string)>();
        foreach (var item in lists.OfType<JsonObject>())
        {
            if (Str(item["key"]) is not { } key) continue;
            var single = new JsonObject();
            foreach (var p in item) if (p.Key != "key") single[p.Key] = p.Value?.DeepClone();
            result.Add((key, single.ToJsonString()));
        }
        return result;
    }

    /// <summary>The single-list payload with this key among published definitions: the definition of that key, else the inner list of a bundle.</summary>
    public static async Task<string?> FindAsync(IDefinitionStore store, string key, string appKey = "core", CancellationToken ct = default)
    {
        if (await store.GetPublishedAsync("reference-data", key, appKey, ct) is { } own && !IsBundle(own.PayloadJson)) return own.PayloadJson;
        foreach (var d in await store.ListPublishedAsync("reference-data", appKey, ct))
            if (IsBundle(d.PayloadJson) && Lists(d.Key, d.PayloadJson).FirstOrDefault(l => l.Key == key) is { PayloadJson: { } found }) return found;
        return null;
    }

    public IReadOnlyList<DefinitionFieldError> Validate(string payloadJson, DefinitionLimits limits)
    {
        if (JsonNode.Parse(payloadJson) is not JsonObject root) return [new("", "wrong-type", "Def_Err_Type", "A reference data list is an object.")];
        if (!root.ContainsKey("lists")) return ValidateList(root, "");
        var errors = new List<DefinitionFieldError>();
        foreach (var p in root)
            if (p.Key is not ("$schema" or "lists"))
                errors.Add(DefinitionFieldError.Unknown("/" + p.Key, $"'{p.Key}' is not a property of a reference data bundle."));
        if (root["lists"] is not JsonArray lists || lists.Count == 0)
            { errors.Add(new("/lists", "required", "Def_Err_Required", "A bundle holds at least one list.")); return errors; }
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var total = 0;
        for (var i = 0; i < lists.Count; i++)
        {
            var at = $"/lists/{i}";
            if (lists[i] is not JsonObject item) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A list is an object.")); continue; }
            if (Str(item["key"]) is not { } key || !RecordTypeKey.IsMatch(key) || key.Length > 100)
                errors.Add(new($"{at}/key", "invalid-key", "Def_Err_Key", "key is the key of the list (small letters, digits and -)."));
            else if (!keys.Add(key)) errors.Add(new($"{at}/key", "duplicate", "Def_Err_Duplicate", $"The list key '{key}' is used twice."));
            var single = new JsonObject();
            foreach (var p in item) if (p.Key != "key") single[p.Key] = p.Value?.DeepClone();
            total += (single["rows"] as JsonArray)?.Count ?? 0;
            errors.AddRange(ValidateList(single, at));
        }
        if (total > MaxRows) errors.Add(new("/lists", "too-many", "Def_Err_Range", $"A bundle has at most {MaxRows} rows."));
        return errors;
    }

    private static List<DefinitionFieldError> ValidateList(JsonObject root, string prefix)
    {
        var errors = new List<DefinitionFieldError>();
        errors.AddRange(CatalogInputs.Of("reference-data.list").Refused(root, prefix, "a property of a reference data list"));
        ValidateSeedInputs(root, prefix, errors);
        errors.AddRange(ReferenceTable.Problems(root).Select(p => new DefinitionFieldError(prefix + p.Pointer, "invalid-table", "Def_Err_Type", p.Message)));
        ValidateTarget(root, prefix, errors);

        if (Str(root["list"]) is not { } list || !KeyShape.IsMatch(list) || list.Length > 80)
            errors.Add(new(prefix + "/list", "invalid-key", "Def_Err_Key", "list is the key of the list (letters, digits and . _ -)."));
        if (!DataOwners.IsOwner(Str(root["owner"]))) errors.Add(new(prefix + "/owner", "unknown-owner", "Def_Err_Type", "owner is platform or application."));
        if (root["file"] is not null && root["rows"] is null) return errors;   // the rows come from the file
        if (root["rows"] is not JsonArray rows || rows.Count == 0)
            { errors.Add(new(prefix + "/rows", "required", "Def_Err_Required", "A list ships at least one row.")); return errors; }
        if (rows.Count > MaxRows) errors.Add(new(prefix + "/rows", "too-many", "Def_Err_Range", $"A list definition has at most {MaxRows} rows."));

        var keys = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < rows.Count; i++)
        {
            var at = $"{prefix}/rows/{i}";
            if (rows[i] is JsonObject row) ValidateRow(row, at, keys, errors);
            else errors.Add(new(at, "wrong-type", "Def_Err_Type", "A row is an object, or with columns the list of its values, one for each column."));
        }
        return errors;
    }

    // where the rows go
    private static void ValidateTarget(JsonObject root, string prefix, List<DefinitionFieldError> errors)
    {
        // The rows of a list may go to a model of a module (no catalog line), and a list may be synthetic sample data (applied only where samples are switched
        // on) or to a model (m.x), keyed by its unique field (keyField, else the model's only unique field)
        if (root["recordType"] is { } rt && (Str(rt) is not { } recordType || !IsTargetKey(recordType)))
            errors.Add(new(prefix + "/recordType", "invalid-key", "Def_Err_Key",
                "recordType is the key of a record type (small letters, digits and -) or the address of a model (module.model)."));
        if (root["keyField"] is { } kf && (Str(kf) is not { } keyField || !Slug.IsValid(keyField) || !(Str(root["recordType"]) ?? "").Contains('.')))
            errors.Add(new(prefix + "/keyField", "invalid-key", "Def_Err_Key",
                "keyField is the slug of a unique field of the model the rows go to (recordType module.model), or record-key, its system row key."));
        if (root["sample"] is { } sample && !IsYesNo(sample))
            errors.Add(new(prefix + "/sample", "wrong-type", "Def_Err_Type", "sample is true or false."));
        if (On(root["sample"]) && root["recordType"] is null)
            errors.Add(new(prefix + "/sample", "needs-record-type", "Def_Err_Type", "Sample rows go to a record type (recordType)."));
    }

    private static void ValidateRow(JsonObject row, string at, HashSet<string> keys, List<DefinitionFieldError> errors)
    {
        errors.AddRange(CatalogInputs.Of("reference-data.row").Refused(row, at, "a property of a row"));
        if (Str(row["key"]) is not { } key || !KeyShape.IsMatch(key) || key.Length > 80)
            errors.Add(new($"{at}/key", "invalid-key", "Def_Err_Key", "A row has a stable key (letters, digits and . _ -)."));
        else if (!keys.Add(key)) errors.Add(new($"{at}/key", "duplicate", "Def_Err_Duplicate", $"The row key '{key}' is used twice."));
        if (row["owner"] is { } owner && !DataOwners.IsOwner(Str(owner)))
            errors.Add(new($"{at}/owner", "unknown-owner", "Def_Err_Type", "owner is platform or application."));
        if (row["values"] is not JsonObject values || values.Count == 0)
            errors.Add(new($"{at}/values", "required", "Def_Err_Required", "A row has values."));
        else
        {
            foreach (var v in values)
                if (v.Value is not null && !(v.Value is JsonValue))
                    errors.Add(new($"{at}/values/{v.Key}", "wrong-type", "Def_Err_Type", "A value is text, a number, true or false."));
            // a Persian value {x}Fa comes with its English value {x}, both filled (the platform lists' name/nameFa and the models' twins)
            foreach (var v in values)
                if (v.Key.Length > 2 && v.Key.EndsWith("Fa", StringComparison.Ordinal)
                    && (string.IsNullOrWhiteSpace(Str(v.Value)) || string.IsNullOrWhiteSpace(Str(values[v.Key[..^2]]))))
                    errors.Add(new($"{at}/values/{v.Key}", "missing-translation", "Def_Err_Translation",
                        $"'{v.Key}' and '{v.Key[..^2]}' are the fa and en of one text: both are filled."));
        }
    }

    // The seed inputs (Options) are for a list that writes into a model (recordType module.model); each is checked here, the fields they name when the list is
    // applied
    private static void ValidateSeedInputs(JsonObject root, string prefix, List<DefinitionFieldError> errors)
    {
        var isModel = Str(root["recordType"]) is { } rt && rt.Contains('.');
        foreach (var input in new[] { "retire", "defaults", "ensure", "legacy", "addMissing", "onlyEmpty", "file" })
            if (root[input] is not null && !isModel)
                errors.Add(new(prefix + "/" + input, "needs-model", "Def_Err_Type", $"{input} is for a list whose recordType is a model (module.model)."));
        if (root["retire"] is { } retire
            && (retire is not JsonObject r || Str(r["field"]) is not { } rf || !Slug.IsValid(rf) || r["value"] is not JsonValue
            || CatalogInputs.Of("reference-data.retire").Unknown(r).Any()))
            errors.Add(new(prefix + "/retire", "wrong-type", "Def_Err_Type", "retire is { field (a field slug), value (the value that switches a row off) }."));
        if (root["defaults"] is { } defaults && (defaults is not JsonObject d || d.Any(p => !Slug.IsValid(p.Key) || p.Value is not JsonValue)))
            errors.Add(new(prefix + "/defaults", "wrong-type", "Def_Err_Type", "defaults maps a field slug to a text, number, true or false."));
        if (root["ensure"] is { } ensure) ValidateEnsure(ensure, prefix, errors);
        if (root["legacy"] is { } legacy
            && (legacy is not JsonObject l || Str(l["list"]) is not { } ll || !KeyShape.IsMatch(ll) || l["names"] is not JsonObject names
            || names.Any(p => !Slug.IsValid(p.Key) || Str(p.Value) is null)
            || (l["keys"] is { } keys && (keys is not JsonArray ka || ka.Any(k => Str(k) is not { } ks || !Slug.IsValid(ks))))
            || CatalogInputs.Of("reference-data.legacy").Unknown(l).Any()))
            errors.Add(new(prefix + "/legacy", "wrong-type", "Def_Err_Type",
                "legacy is { list (the old list key), names (field slug to the value name it was remembered under), keys (lookup slugs remembered by the key "
                + "of their target) }."));
        if (root["addMissing"] is { } add && (add is not JsonArray fields || fields.Count == 0 || fields.Any(f => Str(f) is not { } fs || !Slug.IsValid(fs))))
            errors.Add(new(prefix + "/addMissing", "wrong-type", "Def_Err_Type",
                "addMissing is the list of field slugs that identify a row (a row whose values of them match a stored row is skipped)."));
        if (root["onlyEmpty"] is { } onlyEmpty && !IsYesNo(onlyEmpty))
            errors.Add(new(prefix + "/onlyEmpty", "wrong-type", "Def_Err_Type", "onlyEmpty is true or false."));
        if (root["file"] is { } file && (file is not JsonObject fo || Str(fo["name"]) is not { Length: > 0 }
            || fo["columns"] is not JsonArray { Count: > 0 } fileColumns || fileColumns.Any(c => Str(c) is not { } cs || !Slug.IsValid(cs))
            || CatalogInputs.Of("reference-data.file").Unknown(fo).Any() || root["addMissing"] is null || root["rows"] is not null))
            errors.Add(new(prefix + "/file", "wrong-type", "Def_Err_Type",
                "file is { name (a shipped data file), columns (the field of each column) }; it stands in place of rows and needs addMissing."));
        if (root["rows"] is JsonArray rows)
            for (var i = 0; i < rows.Count; i++)
                if (rows[i] is JsonObject row) ValidateRowInputs(row, $"{prefix}/rows/{i}", isModel, root["table"] is not null, errors);
    }

    // rows of another model a list needs
    private static void ValidateEnsure(JsonNode ensure, string prefix, List<DefinitionFieldError> errors)
    {
        if (ensure is not JsonArray list || list.Count > 50)
            errors.Add(new(prefix + "/ensure", "wrong-type", "Def_Err_Type",
                "ensure is a list of at most 50 rows: { recordType (a model), key, values }."));
        else for (var i = 0; i < list.Count; i++)
            if (list[i] is not JsonObject e || Str(e["recordType"]) is not { } target || !IsTargetKey(target) || !target.Contains('.')
                || Str(e["key"]) is not { } key || !KeyShape.IsMatch(key) || e["values"] is not JsonObject { Count: > 0 } v
                || v.Any(p => !Slug.IsValid(p.Key) || p.Value is not JsonValue) || CatalogInputs.Of("reference-data.ensure").Unknown(e).Any())
                errors.Add(new($"{prefix}/ensure/{i}", "wrong-type", "Def_Err_Type", "An ensure row is { recordType (a model), key, values }."));
    }

    private static void ValidateRowInputs(JsonObject row, string at, bool isModel, bool isTable, List<DefinitionFieldError> errors)
    {
        if (row["fill"] is { } fill && (fill is not JsonObject f || f.Any(p => !Slug.IsValid(p.Key) || p.Value is not JsonValue)))
            errors.Add(new(at + "/fill", "wrong-type", "Def_Err_Type", "fill maps a field slug to a text, number, true or false."));
        if (row["links"] is { } links && !isTable
            && (!isModel || links is not JsonObject lk
            || lk.Any(p => !Slug.IsValid(p.Key) || p.Value is not JsonArray keys || keys.Any(k => Str(k) is not { } ks || !KeyShape.IsMatch(ks)))))
            errors.Add(new(at + "/links", "wrong-type", "Def_Err_Type",
                "links maps a link-list field slug to the list of row keys it links to (a list for a model)."));
    }

    public IReadOnlyList<DefinitionRef> References(string payloadJson) => [];

    /// <summary>The rows of a valid list definition, each with the list's owner unless it names its own.</summary>
    public static IReadOnlyList<ShippedRow> Rows(string payloadJson)
    {
        var root = (JsonObject)JsonNode.Parse(payloadJson)!;
        var listOwner = Str(root["owner"]) ?? DataOwners.Platform;
        var result = new List<ShippedRow>();
        foreach (var row in ((JsonArray)root["rows"]!).OfType<JsonObject>())
        {
            var values = new SortedDictionary<string, string?>(StringComparer.Ordinal);
            foreach (var v in (JsonObject)row["values"]!)
                values[v.Key] = Str(v.Value) ?? v.Value?.ToJsonString();
            result.Add(new ShippedRow(Str(row["key"])!, Str(row["owner"]) ?? listOwner, values)
            {
                Fill = (row["fill"] as JsonObject ?? [])
                    .ToDictionary(p => p.Key, p => Str(p.Value)
                    ?? p.Value?.ToJsonString(), StringComparer.Ordinal),
                Links = (row["links"] as JsonObject ?? [])
                    .ToDictionary(p => p.Key, p => (IReadOnlyList<string>)((JsonArray)p.Value!).Select(Str).OfType<string>().ToList(), StringComparer.Ordinal),
            });
        }
        return result;
    }
}

public sealed record ShippedRow(string Key, string Owner, IReadOnlyDictionary<string, string?> Values)
{
    /// <summary>Values written only into fields of the stored row that are still empty (never compared, remembered or changed after).</summary>
    public IReadOnlyDictionary<string, string?> Fill { get; init; } = new Dictionary<string, string?>(StringComparer.Ordinal);

    /// <summary>Link-list field to the row keys it links to; missing links are added after every list is applied, none is removed.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Links { get; init; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
}

/// <summary>The seed inputs of a list (see <see cref="ReferenceDataKind.Options"/>).</summary>
public sealed record SeedOptions(string? RetireField, string? RetireValue, IReadOnlyDictionary<string, string?> Defaults, IReadOnlyList<SeedEnsure> Ensure,
    SeedLegacy? Legacy, IReadOnlyList<string>? AddMissing)
{
    /// <summary>The list is applied only while the table has no row (the first start; after that the list is the customer's).</summary>
    public bool OnlyEmpty { get; init; }

    /// <summary>The shipped data file the rows come from.</summary>
    public SeedFile? File { get; init; }
}

/// <summary>A shipped data file and the field of each of its columns.</summary>
public sealed record SeedFile(string Name, IReadOnlyList<string> Columns);

/// <summary>A row of another model (or the same) that must exist before the rows of the list.</summary>
public sealed record SeedEnsure(string RecordType, string Key, IReadOnlyDictionary<string, string?> Values);

/// <summary>The list key, value names and remembered-by-key lookups a row was remembered under before the list moved.</summary>
public sealed record SeedLegacy(string List, IReadOnlyDictionary<string, string?> Names, IReadOnlyList<string> Keys);

/// <summary>A row as stored: <see cref="ShippedHash"/> is the fingerprint of the values the product last wrote (null for a row that was not written by the
/// product); <see cref="IsShipped"/> is false for a row the customer created.</summary>
public sealed record StoredRow(string Key, string Owner, IReadOnlyDictionary<string, string?> Values, string? ShippedHash, bool IsActive, bool IsShipped);

public enum RowAction
{
    Insert,
    /// <summary>The product's row changed and the stored row is still the product's: update it (and its fingerprint).</summary>
    Update,
    Unchanged,
    /// <summary>The row is the customer's (application-owned or edited): left as it is, the difference is reported.</summary>
    UpstreamChanged,
    /// <summary>The product no longer ships the row: made inactive, never deleted.</summary>
    Retire,
}

public sealed record RowPlan(string Key, RowAction Action, IReadOnlyList<string> ChangedFields);

public static class ReferenceDataSync
{
    /// <summary>The fingerprint of a row's values (key order does not matter).</summary>
    public static string Fingerprint(IReadOnlyDictionary<string, string?> values)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(values.OrderBy(v => v.Key, StringComparer.Ordinal)
            .ToDictionary(v => v.Key, v => v.Value))))) [..16].ToLowerInvariant();

    /// <summary>The fingerprint of <paramref name="values"/> when <paramref name="hash"/> is what the same values had under the names of
    /// <paramref name="oldNames"/> (name to old name).</summary>
    public static string? Renamed(IReadOnlyDictionary<string, string?> values, IReadOnlyDictionary<string, string> oldNames, string? hash)
        => oldNames.Count > 0 && Fingerprint(values.ToDictionary(v => oldNames.GetValueOrDefault(v.Key)
            ?? v.Key, v => v.Value, StringComparer.Ordinal)) == hash ? Fingerprint(values) : hash;

    public static IReadOnlyList<string> Differences(IReadOnlyDictionary<string, string?> shipped, IReadOnlyDictionary<string, string?> stored)
        => shipped.Keys.Union(stored.Keys).Where(k => !string.Equals(shipped.GetValueOrDefault(k), stored.GetValueOrDefault(k), StringComparison.Ordinal))
            .OrderBy(k => k, StringComparer.Ordinal).ToList();

    public static IReadOnlyList<RowPlan> Plan(IEnumerable<ShippedRow> shipped, IEnumerable<StoredRow> stored)
    {
        var current = stored.ToDictionary(r => r.Key, StringComparer.Ordinal);
        var plan = new List<RowPlan>();
        var shippedKeys = new HashSet<string>(StringComparer.Ordinal);

        foreach (var s in shipped)
        {
            shippedKeys.Add(s.Key);
            if (!current.TryGetValue(s.Key, out var r))
                { plan.Add(new RowPlan(s.Key, RowAction.Insert, s.Values.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList())); continue; }

            var differences = Differences(s.Values, r.Values);
            if (differences.Count == 0) { plan.Add(new RowPlan(s.Key, RowAction.Unchanged, [])); continue; }

            var customerOwns = r.Owner == DataOwners.Application || !r.IsShipped;
            var edited = r.ShippedHash is null || Fingerprint(r.Values) != r.ShippedHash;
            plan.Add(new RowPlan(s.Key, customerOwns || edited ? RowAction.UpstreamChanged : RowAction.Update, differences));
        }

        foreach (var r in current.Values.Where(r => !shippedKeys.Contains(r.Key) && r.IsShipped && r.IsActive && r.Owner == DataOwners.Platform))
            plan.Add(new RowPlan(r.Key, RowAction.Retire, []));
        return plan;
    }
}
