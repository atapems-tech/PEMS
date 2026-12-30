using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>The labels of lookup fields in read rows (shared by the record grid and, the record aggregate).</summary>
public static partial class RecordLookups
{
    /// <summary>The value of <c>labelAccess</c>: the label is read under the source's permission.</summary>
    public const string GridAccess = "grid";

    private static readonly CatalogInputs LookupProperties = CatalogInputs.Of("lookup");

    /// <summary>True for a lookup that names the source's permission as the right of its label.</summary>
    public static bool UnderGrid(JsonObject lookup) => Str(lookup["labelAccess"]) == GridAccess;

    /// <summary>The lookup field a row's label comes through: the model's own <c>field</c>, or for a chained lookup one made of its <c>from</c> column and
    /// <c>target</c>.</summary>
    public static RecordField? SourceOf(RecordModel type, JsonObject lookup)
        => Str(lookup["from"]) is { } from
            ? new RecordField(from, "lookup", Target: Str(lookup["target"]))
            : type.Field(Str(lookup["field"]));

    /// <summary>A label of a lookup: a field of the target model, or a readable property of a platform entity such as Name.</summary>
    public static readonly System.Text.RegularExpressions.Regex Label = new("^[A-Za-z][A-Za-z0-9]{0,63}$",
        System.Text.RegularExpressions.RegexOptions.Compiled);

    public static readonly System.Text.RegularExpressions.Regex ColumnName = new("^[A-Za-z][A-Za-z0-9]{0,63}$",
        System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>The most columns of the target one lookup reads.</summary>
    public const int MaxColumns = 10;

    private static readonly System.Text.RegularExpressions.Regex Part = new(@"\{([^{}]*)\}", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>A name a label or a column reads: a property (<c>Name</c>) or a field slug (<c>name-fa</c>).</summary>
    public static bool IsName(string? name) => name is not null && (Label.IsMatch(name) || Slug.IsValid(name) || IsPath(name));

    /// <summary>A field of the row a lookup of the target points to: <c>employee-id.position</c> (the user's employee, then its position).</summary>
    public static bool IsPath(string name) => name.Split('.') is [var lookup, var field] && Slug.IsValid(lookup) && Slug.IsValid(field);

    /// <summary>A label without its paths, for the choices of a lookup, which read the target's own properties only.</summary>
    public static string WithoutPaths(string label)
        => Names(label) is var names && names.Any(IsPath) ? string.Join(" ", names.Where(n => !IsPath(n)).Select(n => "{" + n + "}")) : label;

    /// <summary>The names a label reads: itself, or the placeholders of a template (property names or field slugs).</summary>
    public static IReadOnlyList<string> Names(string label)
        => EntityLabel.IsTemplate(label) ? Part.Matches(label).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal).ToList() : [label];

    /// <summary>A label is a name, or a template with at least one placeholder, every one a name, and no stray brace.</summary>
    public static bool IsLabel(string? label)
        => label is not null && (!EntityLabel.IsTemplate(label) ? IsName(label)
            : label.Length <= 200 && Part.IsMatch(label) && Part.Matches(label).All(m => IsName(m.Groups[1].Value))
                && !Part.Replace(label, "").Any(c => c is '{' or '}'));

    /// <summary>The label of a lookup for the reader: the text, or the one of the reader's language of <c>{ fa, en }</c> (the other when that one is
    /// missing).</summary>
    public static string LabelFor(JsonNode? label, string? culture)
        => label is JsonObject byLanguage
            ? (IsPersian(culture) ? Str(byLanguage["fa"]) ?? Str(byLanguage["en"]) : Str(byLanguage["en"]) ?? Str(byLanguage["fa"])) ?? ""
            : Str(label) ?? "";

    /// <summary>The text of a template label over the values of a target row (the rule of <see cref="EntityLabel.Format"/>: an empty part drops itself and its
    /// joining text).</summary>
    public static string? Compose(string label, Func<string, object?> value)
    {
        // a slug is not a placeholder name of EntityLabel (a dash), so the placeholders are numbered for it
        var names = Names(label);
        var numbered = Part.Replace(label, m => "{n" + names.ToList().IndexOf(m.Groups[1].Value).ToString(CultureInfo.InvariantCulture) + "}");
        var text = EntityLabel.Format(numbered, n => EntityJson.Show(value(names[int.Parse(n.AsSpan(1), CultureInfo.InvariantCulture)])));
        return text.Length == 0 ? null : text;
    }

    /// <summary>The most distinct ids or words one read asks for; more of them take more reads, so no row stays without its label.</summary>
    public const int ReadSize = 500;

    /// <summary>The rows <paramref name="read"/> gives for all the <paramref name="keys"/>, read in parts of <see cref="ReadSize"/>.</summary>
    public static async Task<List<Dictionary<string, object?>>> InPartsAsync<T>(IEnumerable<T> keys, Func<T[], Task<List<Dictionary<string, object?>>>> read)
    {
        var rows = new List<Dictionary<string, object?>>();
        foreach (var part in keys.Distinct().Chunk(ReadSize)) rows.AddRange(await read(part));
        return rows;
    }

    /// <summary>Checks <c>parameters.lookups</c>: each names a field among <paramref name="fields"/> (<paramref name="among"/> says which list, for the
    /// message).</summary>
    public static void Check(JsonObject? parameters, IEnumerable<string> fields, string among, List<DefinitionFieldError> errors)
    {
        if (parameters?["lookups"] is not { } node) return;
        if (node is not JsonArray lookups) { errors.WrongType("/lookups", "lookups is a list."); return; }
        for (var i = 0; i < lookups.Count; i++) CheckOne(lookups, i, fields, among, errors);
    }

    private static void CheckOne(JsonArray lookups, int i, IEnumerable<string> fields, string among, List<DefinitionFieldError> errors)
    {
        var at = $"/lookups/{i}";
        // Label may be left out; a choice field then shows its option's title and a status field its stage name (a lookup field still needs it, checked
        // when it runs)
        if (lookups[i] is not JsonObject l || string.IsNullOrWhiteSpace(Str(l["name"]))
            || (l["from"] is null && !(RecordLookupVia.Check(l, fields) ?? fields.Contains(Str(l["field"]) ?? "")))
            || (l["label"] is { } lb && !IsLabelNode(lb)))   // a slug labels from a model; A template, or one per language
        {
            errors.Add(new(at, "wrong-lookup", "Def_Err_Type",
                $"A lookup is {{ name, field (a lookup, choice or status field among the {among}), label (a field of the target, or a readable property of "
                + $"a platform entity, or a template of them such as \"{{FirstName}} {{LastName}}\", or {{ fa, en }} of these; optional for a choice or "
                + $"status field) }}."));
            return;
        }
        errors.ExpectOnly(l, LookupProperties, at, "a property of a lookup");
        // a chained lookup, and the right a label is read with
        if (l["from"] is { } from) CheckFrom(l, from, lookups.Take(i), fields, at, errors);
        var namesTarget = Str(l["target"]) is { } target && RecordSql.IsTypeKey(target);
        if (l["from"] is null ? l["target"] is not null && !RecordLookupTree.Names(l) : !namesTarget)
            errors.WrongType(at + "/target",
                "target is a model (module.model), with from: what the value of from is the id of; "
                + "with field only next to path: the model of the tree.");
        errors.Expect(l["orId"], IsYesNo, at + "/orId", "orId is true or false.");
        if (l["labelAccess"] is { } access && Str(access) != GridAccess)
            errors.WrongType(at + "/labelAccess",
                "labelAccess is \"grid\": the label and the columns are read under the permission of the source.");
        // the target model is read under this permission
        RecordAccess.CheckPermission(l[RecordAccess.Permission], at + "/permission", errors);
        // more columns of the target row, and the yes/no column of a target the reader may not see
        var taken = lookups.OfType<JsonObject>().Select(x => Str(x["name"])).Concat(fields).ToList();
        if (l["columns"] is { } columns && (columns is not JsonObject map || map.Count is 0 or > MaxColumns
                || map.Any(c => !ColumnName.IsMatch(c.Key) || taken.Contains(c.Key, StringComparer.Ordinal) || !IsName(Str(c.Value)))))
            errors.Add(new(at + "/columns", "wrong-lookup", "Def_Err_Type",
                $"columns is {{ column name: a field of the target (or a readable property of a platform entity) }}, 1 to {MaxColumns}, each name a "
                + "new column of the rows."));
        if (l["visibleAs"] is { } visibleAs && (!ColumnName.IsMatch(Str(visibleAs) ?? "") || taken.Contains(Str(visibleAs), StringComparer.Ordinal)
                || (l["columns"] as JsonObject)?.ContainsKey(Str(visibleAs)!) == true))
            errors.Add(new(at + "/visibleAs", "wrong-lookup", "Def_Err_Type",
                "visibleAs is the name of a new column of the rows: false when the target row exists and the reader may not see it."));
        RecordLookupPaths.Check(l, i, errors);   // the path of a row of a tree model
    }

    // a lookup that starts from an earlier one, from the id of the row itself (another model or entity over the same table) or from a plain id field
    private static void CheckFrom(JsonObject l, JsonNode node, IEnumerable<JsonNode?> before, IEnumerable<string> fields, string at,
        List<DefinitionFieldError> errors)
    {
        var given = before.OfType<JsonObject>()
            .SelectMany(e => ((e["columns"] as JsonObject)?.Select(c => (string?)c.Key) ?? []).Append(Str(e["name"]))).Append("id");
        if (l["field"] is not null || Str(node) is not { } from || !given.Contains(from, StringComparer.Ordinal) && !fields.Contains(from))
            errors.UnknownField(at + "/from",
                "from names an earlier lookup of this list, one of its columns, id (the row itself), or a field among the fields, whose value is "
                + "the id of the row to label; it is given in place of field.");
        if (l["label"] is null) errors.Required(at + "/label", "A lookup with from names its label.");
    }

    private static bool IsLabelNode(JsonNode label)
        => label is JsonObject byLanguage
            ? byLanguage.Count is 1 or 2 && byLanguage.All(p => p.Key is "fa" or "en" && IsLabel(Str(p.Value)))
            : IsLabel(Str(label));

    /// <summary>The shown text of a choice or status value: its label, or the value itself when none is known (a chart never loses a group).</summary>
    public static object? Labelled(object? value, IReadOnlyDictionary<string, object?> labels)
    {
        if (value is null) return null;
        var text = EntityJson.Show(value);
        return text.Length == 0 ? null : labels.TryGetValue(text, out var label) && label is not null ? label : text;
    }

    /// <summary>The titles of the statuses of a model's workflow (key <c>m.x</c>, one per model) by status slug, in the reader's language: <c>{ "statuses": [ {
    /// "slug", "title": { fa, en } } ] }</c>. Pure, so it is tested without a database.</summary>
    public static Dictionary<string, object?> StatusLabels(string? workflowPayloadJson, string? culture)
    {
        var labels = new Dictionary<string, object?>(StringComparer.Ordinal);
        JsonNode? root;
        try { root = workflowPayloadJson is null ? null : JsonNode.Parse(workflowPayloadJson); }
        catch (System.Text.Json.JsonException) { return labels; }
        foreach (var status in ((root as JsonObject)?["statuses"] as JsonArray ?? []).OfType<JsonObject>())
            if (Str(status["slug"]) is { Length: > 0 } slug && status["title"] is JsonObject title)
                labels.TryAdd(slug, new RecordChoice(slug, Str(title["en"]), Str(title["fa"])).Title(culture));
        return labels;
    }

    /// <summary>The list name a value list keeps in the shared option model: the one <c>list</c> value all its shipped rows carry, or null when the model holds
    /// this list alone (its rows carry none, or several). Pure, so it is tested without a database.</summary>
    public static string? ListName(string? referencePayloadJson)
    {
        if (referencePayloadJson is null || JsonNode.Parse(referencePayloadJson) is not JsonObject payload || payload["rows"] is not JsonArray rows)
            return null;
        var names = rows.OfType<JsonObject>().Select(r => Str((r["values"] as JsonObject)?["list"])).Distinct().ToList();
        return names is [{ Length: > 0 } one] ? one : null;
    }

    /// <summary>The row id a read value holds: a whole number, also as text (a group value of an aggregate); otherwise null.</summary>
    public static int? Id(object? value) => value switch
    {
        int i => i,
        long l when l is > 0 and <= int.MaxValue => (int)l,
        short s => s,
        decimal d when d == decimal.Truncate(d) && d is > 0 and <= int.MaxValue => (int)d,
        string s when int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var n) => n,
        _ => null,
    };

    /// <summary>Adds the label columns of <paramref name="lookupsJson"/> (the JSON text of the lookups parameter) to <paramref name="rows"/>.</summary>
    public static async Task ApplyAsync(IServiceProvider services, PEMSDbContext db, RecordModel type, IReadOnlyList<Dictionary<string, object?>> rows,
        string? lookupsJson,
        IReadOnlyCollection<string> roles, string? userName, string culture, CancellationToken ct)
    {
        if (rows.Count == 0 || JsonNode.Parse(lookupsJson ?? "[]") is not JsonArray lookups) return;
        foreach (var l in lookups.OfType<JsonObject>())
        {
            await ApplyOneAsync(services, db, type, l, rows, roles, userName, culture, ct);
            if (On(l["orId"]) && l[RecordLookupVia.Property] is null) IdWhereEmpty(rows, Str(l["name"])!, SourceOf(type, l)!.Name);
        }
    }

    /// <summary><c>"orId": true</c>: a row whose label is empty, or not for this reader, shows the number its field holds. Pure.</summary>
    public static void IdWhereEmpty(IReadOnlyList<Dictionary<string, object?>> rows, string column, string field)
    {
        foreach (var row in rows)
            if (string.IsNullOrWhiteSpace(EntityJson.Show(row.GetValueOrDefault(column))) && Id(row.GetValueOrDefault(field)) is { } id)
                row[column] = id.ToString(CultureInfo.InvariantCulture);
    }

    // whether the rows the lookup points to belong to a module that is switched off: its columns are empty then
    private static bool IsOff(IServiceProvider services, RecordModel type, JsonObject l)
        => (l[RecordLookupVia.Property] is { } via ? type.Field(Str(via)) : SourceOf(type, l)) is { } first
            && (first.Target ?? RecordLinkTargets.Of(type, first.Name)?.Target) is { } target
            && services.GetRequiredService<RecordModelRegistry>().IsOff(target);

    private static async Task ApplyOneAsync(IServiceProvider services, PEMSDbContext db, RecordModel type, JsonObject l,
        IReadOnlyList<Dictionary<string, object?>> rows, IReadOnlyCollection<string> roles, string? userName, string culture, CancellationToken ct)
    {
        if (IsOff(services, type, l))
        {
            Fill(rows, "", Str(l["name"])!, "", (l["columns"] as JsonObject)?.ToDictionary(c => c.Key, c => Str(c.Value)!, StringComparer.Ordinal) ?? [],
                Str(l["visibleAs"]), null, null, null);
            return;
        }
        // a label two steps away
        if (l[RecordLookupVia.Property] is not null)
            { await RecordLookupVia.ApplyAsync(services, db, type, l, rows, roles, userName, culture, ct); return; }
        var column = Str(l["name"])!;
        var source = SourceOf(type, l);   // or the value an earlier lookup gave
        var label = LabelFor(l["label"], culture);   // one per language
        if (RecordLookupPaths.IsPath(l[RecordLookupPaths.Property]))
        {
            // the label of the target row and of its ancestors, root first (a tree model; field id = the grid's own rows)
            var (over, path) = RecordLookupTree.Over(type, l);   // target names the tree model of a field that points to its entity
            await RecordLookupPaths.ApplyAsync(services, db, over, path, column, label, rows, roles, userName, culture, ct);
            return;
        }
        if (source is { Type: "choice" or "status" })
        {
            var texts = await TitlesAsync(services, db, type, source, label, rows, roles, culture, ct);
            foreach (var row in rows) row[column] = Labelled(row.GetValueOrDefault(source.Name), texts);
            return;
        }
        // the names of the ids of a link list that names its target
        if (source is not null && RecordLinkTargets.Of(type, source.Name) is { } linkList)
        {
            await RecordLinkTargets.FillAsync(services, linkList, source.Name, column, rows, ct);
            return;
        }
        if (source?.Type != "lookup" || label.Length == 0) throw new GridQueryException($"The lookup '{column}' is not set up.");
        var ids = rows.Select(r => Id(r.GetValueOrDefault(source.Name))).OfType<int>().Distinct().ToList();
        if (EntityLabel.IsTemplate(label) || l["columns"] is JsonObject || l["visibleAs"] is not null)
        {
            await WideAsync(services, db, source, l, column, label, ids, rows, roles, userName, culture, ct);
            return;
        }
        await PlainAsync(services, db, source, l, column, label, ids, rows, roles, userName, culture, ct);
    }

    private static async Task PlainAsync(IServiceProvider services, PEMSDbContext db, RecordField source, JsonObject l, string column, string label,
        IReadOnlyList<int> ids,
        IReadOnlyList<Dictionary<string, object?>> rows, IReadOnlyCollection<string> roles, string? userName, string culture, CancellationToken ct)
    {
        var target = await services.GetRequiredService<RecordModelRegistry>().GetAsync(source.Target, ct);
        if (target is null || RecordFields.Of(target, label) is null) throw new GridQueryException($"The lookup '{column}' is not set up.");
        IReadOnlyList<string> asked = ModelLabelWith.Covers(source, target, [label]) ? [label] : RecordFieldGrants.LookupNames(l, target).ToList();
        var seen = await LookupTargets.SeenAsync(services, source, target, l, asked, roles, ct);
        var labels = seen is null || seen.Field(label)?.CanRead(roles) == false ? null : await LabelsAsync(db, seen, label, ids, roles, userName, culture, ct);
        foreach (var row in rows) row[column] = labels is not null && Id(row.GetValueOrDefault(source.Name)) is { } id ? labels.GetValueOrDefault(id) : null;
    }
}
