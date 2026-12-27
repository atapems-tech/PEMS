using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// The labels of lookup fields in read rows (SCRUM-34, SCRUM-1006; shared by the record grid and, SCRUM-1028, the record aggregate). A data source lists
/// <c>"lookups": [ { "name": "categoryName", "field": "categoryId", "label": "title" } ]</c>: every row gets a column <c>name</c> with the <c>label</c> of the row
/// its lookup field <c>field</c> points to. The target is a model (read with its own rights; a row of it the user may not see gives no label). A value that is not a row id gives no label. SCRUM-1203: a lookup may also name a
/// <c>choice</c> field (the title, or <c>label</c>, of the option row of its value list whose <c>code</c> is the value) or a <c>status</c> field (the stage name of its workflow); for these
/// <c>label</c> is optional and a value without a label shows itself.
/// SCRUM-1250 (wave 2, P6): the label of a lookup may be a template over the target (<c>"{first-name} {last-name}"</c>; <see cref="EntityLabel"/>'s
/// rule for an empty part) or one per language (<c>{ "fa": "{NameFa}", "en": "{NameEn}" }</c>); <c>"columns": { "statusCategory": "category" }</c> reads more columns of the target row (with the
/// target's rights), and <c>"visibleAs": "otherVisible"</c> adds a yes/no column that is false when the target row exists and the reader may not see it.
/// SCRUM-1250 (ERP round 1), the two words of the entity grid's lookups: <c>"labelAccess": "grid"</c> reads the label and the columns of a lookup (nothing else of the target) under the permission of the
/// source, not under the target's own rights and row access; <c>"from": "groupId", "target": "team.group"</c> in place of <c>field</c> labels a row two steps away: the id is the value an
/// earlier lookup of the list gave (its name or one of its <c>columns</c>), and <c>target</c> says of which model. SCRUM-1374: <c>from</c> may also name a field of the rows
/// that holds a plain id (a record of any kind, with the kind in another field): one lookup per kind, and the reader of the rows takes the one of its kind.
/// </summary>
public static class RecordLookups
{
    /// <summary>SCRUM-1250 (ERP round 1): the value of <c>labelAccess</c>: the label is read under the source's permission.</summary>
    public const string GridAccess = "grid";

    private static readonly CatalogInputs LookupProperties = CatalogInputs.Of("lookup");

    /// <summary>SCRUM-1250 (ERP round 1): true for a lookup that names the source's permission as the right of its label.</summary>
    public static bool UnderGrid(JsonObject lookup) => Str(lookup["labelAccess"]) == GridAccess;

    /// <summary>SCRUM-1250 (ERP round 1): the lookup field a row's label comes through: the record type's own <c>field</c>, or for a chained lookup one made of its <c>from</c> column and <c>target</c>.</summary>
    public static RecordField? SourceOf(RecordType type, JsonObject lookup)
        => Str(lookup["from"]) is { } from
            ? new RecordField(from, "lookup", null, false, 18, 2, false, false, Str(lookup["target"]), null, null, null, null, null)
            : type.Field(Str(lookup["field"]));

    /// <summary>A label of a lookup: a field of the target record type, or (SCRUM-1006) a readable property of a platform entity such as Name.</summary>
    public static readonly System.Text.RegularExpressions.Regex Label = new("^[A-Za-z][A-Za-z0-9]{0,63}$", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>SCRUM-1250 (wave 2, P6): the name of a column a lookup adds (<c>columns</c>, <c>visibleAs</c>).</summary>
    public static readonly System.Text.RegularExpressions.Regex ColumnName = new("^[A-Za-z][A-Za-z0-9]{0,63}$", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>SCRUM-1250 (wave 2, P6): the most columns of the target one lookup reads.</summary>
    public const int MaxColumns = 10;

    private static readonly System.Text.RegularExpressions.Regex Part = new(@"\{([^{}]*)\}", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>SCRUM-1250 (wave 2, P6): a name a label or a column reads: a property (<c>Name</c>) or a field slug (<c>name-fa</c>).</summary>
    public static bool IsName(string? name) => name is not null && (Label.IsMatch(name) || Slug.IsValid(name) || IsPath(name));

    /// <summary>SCRUM-1080: a field of the row a lookup of the target points to: <c>employee-id.position</c> (the user's employee, then its position). One step.</summary>
    public static bool IsPath(string name) => name.Split('.') is [var lookup, var field] && Slug.IsValid(lookup) && Slug.IsValid(field);

    /// <summary>SCRUM-1080: a label without its paths, for the choices of a lookup, which read the target's own properties only.</summary>
    public static string WithoutPaths(string label)
        => Names(label) is var names && names.Any(IsPath) ? string.Join(" ", names.Where(n => !IsPath(n)).Select(n => "{" + n + "}")) : label;

    /// <summary>SCRUM-1250 (wave 2, P6): the names a label reads: itself, or the placeholders of a template (property names or field slugs).</summary>
    public static IReadOnlyList<string> Names(string label)
        => EntityLabel.IsTemplate(label) ? Part.Matches(label).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal).ToList() : [label];

    /// <summary>SCRUM-1250 (wave 2, P6): a label is a name, or a template with at least one placeholder, every one a name, and no stray brace.</summary>
    public static bool IsLabel(string? label)
        => label is not null && (!EntityLabel.IsTemplate(label) ? IsName(label)
            : label.Length <= 200 && Part.IsMatch(label) && Part.Matches(label).All(m => IsName(m.Groups[1].Value)) && !Part.Replace(label, "").Any(c => c is '{' or '}'));

    /// <summary>SCRUM-1250 (wave 2, P6): the label of a lookup for the reader: the text, or the one of the reader's language of <c>{ fa, en }</c> (the other when that one is missing).</summary>
    public static string LabelFor(JsonNode? label, string? culture)
        => label is JsonObject byLanguage
            ? (IsPersian(culture) ? Str(byLanguage["fa"]) ?? Str(byLanguage["en"]) : Str(byLanguage["en"]) ?? Str(byLanguage["fa"])) ?? ""
            : Str(label) ?? "";

    /// <summary>SCRUM-1250 (wave 2, P6): the text of a template label over the values of a target row (the rule of <see cref="EntityLabel.Format"/>: an empty part drops itself and its joining text).</summary>
    public static string? Compose(string label, Func<string, object?> value)
    {
        // a slug is not a placeholder name of EntityLabel (a dash), so the placeholders are numbered for it
        var names = Names(label);
        var numbered = Part.Replace(label, m => "{n" + names.ToList().IndexOf(m.Groups[1].Value).ToString(CultureInfo.InvariantCulture) + "}");
        var text = EntityLabel.Format(numbered, n => EntityJson.Show(value(names[int.Parse(n.AsSpan(1), CultureInfo.InvariantCulture)])));
        return text.Length == 0 ? null : text;
    }

    /// <summary>The most distinct ids labelled in one read.</summary>
    public const int MaxIds = 500;

    /// <summary>Checks <c>parameters.lookups</c>: each names a field among <paramref name="fields"/> (<paramref name="among"/> says which list, for the message).</summary>
    public static void Check(JsonObject? parameters, IEnumerable<string> fields, string among, List<DefinitionFieldError> errors)
    {
        if (parameters?["lookups"] is not { } node) return;
        if (node is not JsonArray lookups) { errors.WrongType("/lookups", "lookups is a list."); return; }
        for (var i = 0; i < lookups.Count; i++)
            // SCRUM-1203: label may be left out; a choice field then shows its option's title and a status field its stage name (a lookup field still needs it, checked when it runs)
            if (lookups[i] is not JsonObject l || string.IsNullOrWhiteSpace(Str(l["name"])) || (l["from"] is null && !(RecordLookupVia.Check(l, fields) ?? fields.Contains(Str(l["field"]) ?? "")))
                || (l["label"] is { } lb && !IsLabelNode(lb)))   // SCRUM-1258: a slug labels from a model; SCRUM-1250 (wave 2, P6): a template, or one per language
                errors.Add(new($"/lookups/{i}", "wrong-lookup", "Def_Err_Type", $"A lookup is {{ name, field (a lookup, choice or status field among the {among}), label (a field of the target, or a readable property of a platform entity, or a template of them such as \"{{FirstName}} {{LastName}}\", or {{ fa, en }} of these; optional for a choice or status field) }}."));
            else
            {
                errors.ExpectOnly(l, LookupProperties, $"/lookups/{i}", "a property of a lookup");
                // SCRUM-1250 (ERP round 1): a chained lookup, and the right a label is read with
                if (l["from"] is { } fromNode)
                {
                    // SCRUM-1120: or the id of the row itself (another model or entity over the same table)
                    var given = lookups.Take(i).OfType<JsonObject>().SelectMany(e => ((e["columns"] as JsonObject)?.Select(c => (string?)c.Key) ?? []).Append(Str(e["name"]))).Append("id");
                    // SCRUM-1374: or a plain id field
                    if (l["field"] is not null || Str(fromNode) is not { } from || !given.Contains(from, StringComparer.Ordinal) && !fields.Contains(from))
                        errors.UnknownField($"/lookups/{i}/from", "from names an earlier lookup of this list, one of its columns, id (the row itself), or a field among the fields, whose value is the id of the row to label; it is given in place of field.");
                    if (l["label"] is null) errors.Required($"/lookups/{i}/label", "A lookup with from names its label.");
                }
                var namesTarget = Str(l["target"]) is { } target && RecordSql.IsTypeKey(target);
                if (l["from"] is null ? l["target"] is not null && !RecordLookupTree.Names(l) : !namesTarget)
                    errors.WrongType($"/lookups/{i}/target", "target is a model (module.model), with from: what the value of from is the id of; with field only next to path: the model of the tree.");
                if (l["labelAccess"] is { } access && Str(access) != GridAccess)
                    errors.WrongType($"/lookups/{i}/labelAccess", "labelAccess is \"grid\": the label and the columns are read under the permission of the source.");
                // SCRUM-1364: the target model is read under this permission
                RecordAccess.CheckPermission(l[RecordAccess.Permission], $"/lookups/{i}/permission", errors);
                // SCRUM-1250 (wave 2, P6): more columns of the target row, and the yes/no column of a target the reader may not see
                var taken = lookups.OfType<JsonObject>().Select(x => Str(x["name"])).Concat(fields).ToList();
                if (l["columns"] is { } columns && (columns is not JsonObject map || map.Count is 0 or > MaxColumns
                        || map.Any(c => !ColumnName.IsMatch(c.Key) || taken.Contains(c.Key, StringComparer.Ordinal) || !IsName(Str(c.Value)))))
                    errors.Add(new($"/lookups/{i}/columns", "wrong-lookup", "Def_Err_Type", $"columns is {{ column name: a field of the target (or a readable property of a platform entity) }}, 1 to {MaxColumns}, each name a new column of the rows."));
                if (l["visibleAs"] is { } visibleAs && (!ColumnName.IsMatch(Str(visibleAs) ?? "") || taken.Contains(Str(visibleAs), StringComparer.Ordinal)
                        || (l["columns"] as JsonObject)?.ContainsKey(Str(visibleAs)!) == true))
                    errors.Add(new($"/lookups/{i}/visibleAs", "wrong-lookup", "Def_Err_Type", "visibleAs is the name of a new column of the rows: false when the target row exists and the reader may not see it."));
                RecordLookupPaths.Check(l, i, errors);   // SCRUM-1250 (ERP round 1): the path of a row of a tree model
            }
    }

    private static bool IsLabelNode(JsonNode label)
        => label is JsonObject byLanguage
            ? byLanguage.Count is 1 or 2 && byLanguage.All(p => p.Key is "fa" or "en" && IsLabel(Str(p.Value)))
            : IsLabel(Str(label));

    /// <summary>SCRUM-1203: the shown text of a choice or status value: its label, or the value itself when none is known (a chart never loses a group).</summary>
    public static object? Labelled(object? value, IReadOnlyDictionary<string, object?> labels)
    {
        if (value is null) return null;
        var text = EntityJson.Show(value);
        return text.Length == 0 ? null : labels.TryGetValue(text, out var label) && label is not null ? label : text;
    }

    /// <summary>
    /// SCRUM-1258 (design §3.4d): the titles of the statuses of a model's workflow (key <c>m.x</c>, one per model) by status slug, in the reader's language: <c>{ "statuses": [ { "slug", "title": { fa, en } } ] }</c>.
    /// Pure, so it is tested without a database.
    /// </summary>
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

    /// <summary>SCRUM-1203: the list name a value list keeps in the shared option record type: the one <c>list</c> value all its shipped rows carry, or null when the record type
    /// holds this list alone (its rows carry none, or several). Pure, so it is tested without a database.</summary>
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
    public static async Task ApplyAsync(IServiceProvider services, PEMSDbContext db, RecordType type, IReadOnlyList<Dictionary<string, object?>> rows, string? lookupsJson,
        IReadOnlyCollection<string> roles, string? userName, string culture, CancellationToken ct)
    {
        if (rows.Count == 0 || JsonNode.Parse(lookupsJson ?? "[]") is not JsonArray lookups) return;
        foreach (var l in lookups.OfType<JsonObject>())
        {
            // SCRUM-1111 (ERP finish B3): a label two steps away
            if (l[RecordLookupVia.Property] is not null) { await RecordLookupVia.ApplyAsync(services, db, type, l, rows, roles, userName, culture, ct); continue; }
            var column = Str(l["name"])!;
            var source = SourceOf(type, l);   // SCRUM-1250 (ERP round 1): or the value an earlier lookup gave
            var label = LabelFor(l["label"], culture);   // SCRUM-1250 (wave 2, P6): one per language
            if (RecordLookupPaths.IsPath(l[RecordLookupPaths.Property]))
            {
                // SCRUM-1250 (ERP round 1): the label of the target row and of its ancestors, root first (a tree model; field id = the grid's own rows)
                var (over, path) = RecordLookupTree.Over(type, l);   // SCRUM-1350: target names the tree model of a field that points to its entity
                await RecordLookupPaths.ApplyAsync(services, db, over, path, column, label, rows, roles, userName, culture, ct);
                continue;
            }
            if (source is { Type: "choice" or "status" })
            {
                var texts = await TitlesAsync(services, db, type, source, label, rows, roles, culture, ct);
                foreach (var row in rows) row[column] = Labelled(row.GetValueOrDefault(source.Name), texts);
                continue;
            }
            if (source is { Type: ModelReferences.Type })
            {
                var texts = await ReferenceTextsAsync(services, db, source, rows, roles, userName, culture, ct);
                foreach (var row in rows) row[column] = row.GetValueOrDefault(source.Name) is string value ? texts.GetValueOrDefault(ModelReferences.Parse(value)?.ToString() ?? value) : null;
                continue;
            }
            // SCRUM-1080: the names of the ids of a link list that names its target
            if (source is not null && RecordLinkTargets.Of(type, source.Name) is { } linkList)
            {
                await RecordLinkTargets.FillAsync(services, linkList, source.Name, column, rows, ct);
                continue;
            }
            if (source?.Type != "lookup" || label.Length == 0) throw new GridQueryException($"The lookup '{column}' is not set up.");
            var ids = rows.Select(r => Id(r.GetValueOrDefault(source.Name))).OfType<int>().Distinct().Take(MaxIds).ToList();
            // SCRUM-1250 (wave 2, P6): a template label, more columns or the visible flag read the target rows once, by their own rule; a plain label reads as before
            if (EntityLabel.IsTemplate(label) || l["columns"] is JsonObject || l["visibleAs"] is not null)
            {
                await WideAsync(services, db, source, l, column, label, ids, rows, roles, userName, culture, ct);
                continue;
            }
            await PlainAsync(services, db, source, l, column, label, ids, rows, roles, userName, culture, ct);
        }
    }

    /// <summary>The label of a plain field of the target; a field the reader may not read gives none.</summary>
    private static async Task PlainAsync(IServiceProvider services, PEMSDbContext db, RecordField source, JsonObject l, string column, string label, IReadOnlyList<int> ids,
        IReadOnlyList<Dictionary<string, object?>> rows, IReadOnlyCollection<string> roles, string? userName, string culture, CancellationToken ct)
    {
        var target = await services.GetRequiredService<RecordTypeRegistry>().GetAsync(source.Target, ct);
        if (target is null || RecordFields.Of(target, label) is null) throw new GridQueryException($"The lookup '{column}' is not set up.");
        IReadOnlyList<string> asked = ModelLabelWith.Covers(source, target, [label]) ? [label] : RecordFieldGrants.LookupNames(l, target).ToList();
        var seen = await LookupTargets.SeenAsync(services, source, target, l, asked, roles, ct);
        var labels = seen is null || seen.Field(label)?.CanRead(roles) == false ? null : await LabelsAsync(db, seen, label, ids, roles, userName, culture, ct);
        foreach (var row in rows) row[column] = labels is not null && Id(row.GetValueOrDefault(source.Name)) is { } id ? labels.GetValueOrDefault(id) : null;
    }

    /// <summary>The titles of the rows a reference names, one read per target model, each with its own read rights and row access.</summary>
    private static async Task<Dictionary<string, object?>> ReferenceTextsAsync(IServiceProvider services, PEMSDbContext db, RecordField source, IReadOnlyList<Dictionary<string, object?>> rows,
        IReadOnlyCollection<string> roles, string? userName, string culture, CancellationToken ct)
    {
        var texts = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (target, targetIds) in ModelReferences.Group(rows.Select(r => r.GetValueOrDefault(source.Name))))
        {
            var readIds = targetIds.Take(MaxIds).ToList();
            Dictionary<int, object?>? found = null;
            if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(target, ct) is { } referenced && await RecordAccess.CanReadAsync(services, referenced, roles, ct))
            {
                var title = referenced.TitleField ?? "id";
                if (referenced.Field(title)?.CanRead(roles) != false) found = await LabelsAsync(db, referenced, title, readIds, roles, userName, culture, ct);
            }
            foreach (var (id, text) in found ?? new Dictionary<int, object?>()) texts[new ReferenceValue(target, id).ToString()] = text;
        }
        return texts;
    }

    /// <summary>SCRUM-1203: the text of each value: a choice shows the title of its option row, a status the name of its workflow stage, in the reader's language.</summary>
    private static async Task<IReadOnlyDictionary<string, object?>> TitlesAsync(IServiceProvider services, PEMSDbContext db, RecordType type, RecordField source, string label,
        IReadOnlyList<Dictionary<string, object?>> rows, IReadOnlyCollection<string> roles, string culture, CancellationToken ct)
    {
        if (source.Type == "status")   // SCRUM-1258: the statuses of the flow of the record
        {
            var flow = await services.GetRequiredService<IDefinitionStore>().GetPublishedAsync(SlugKinds.Workflow, type.FlowKey, "core", ct);
            return StatusLabels(flow?.PayloadJson, culture);
        }
        if (source.Choices is { } own)   // SCRUM-1258: a model's choice field holds its own choices
            return own.GroupBy(c => c.Value, StringComparer.Ordinal).ToDictionary(g => g.Key, g => (object?)g.First().Title(culture), StringComparer.Ordinal);
        var values = rows.Select(r => r.GetValueOrDefault(source.Name)).Where(v => v is not null).Select(v => EntityJson.Show(v)).Where(v => v.Length > 0);
        return await ChoiceLabelsAsync(services, db, source, label, values.Distinct(StringComparer.Ordinal).Take(MaxIds).ToList(), roles, culture, ct);
    }

    private static bool IsPersian(string? culture) => culture is not null && culture.StartsWith("fa", StringComparison.OrdinalIgnoreCase);

    /// <summary>SCRUM-1203: the labels of choice values. The field's value list (a reference-data definition) names the option record type; the option whose <c>code</c> is the value
    /// gives its <paramref name="label"/> field (by default the title field, the Persian twin for a Persian reader). A record type shared by several lists is narrowed by its <c>list</c> field.
    /// Inactive options still label old values; a reader without the read right of the options gets the values themselves.</summary>
    private static async Task<Dictionary<string, object?>> ChoiceLabelsAsync(IServiceProvider services, PEMSDbContext db, RecordField source, string label, IReadOnlyList<string> values,
        IReadOnlyCollection<string> roles, string culture, CancellationToken ct)
    {
        var labels = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (values.Count == 0 || source.List is null) return labels;
        // SCRUM-1230: the list may sit in a module bundle; it is found by its own key either way
        var listJson = await ReferenceDataKind.FindAsync(services.GetRequiredService<IDefinitionStore>(), source.List, "core", ct);
        if (listJson is null || JsonNode.Parse(listJson) is not JsonObject payload) return labels;
        var options = await services.GetRequiredService<RecordTypeRegistry>().GetAsync(Str(payload["recordType"]), ct);
        if (options is null || options.Field("code") is null) return labels;
        var shown = label.Length > 0 ? label : options.TitleField ?? "code";
        if (RecordFields.Of(options, shown) is null) throw new GridQueryException($"'{shown}' is not a field of {options.Key}.");
        if (!await RecordAccess.CanReadAsync(services, options, roles, ct)) return labels;
        var p = values.Cast<object?>().ToList();
        var where = $"{RecordSql.Column(options, "code")} IN ({RecordDb.Marks(values)})";
        if (options.Field("list") is not null && ListName(listJson) is { } name)
        {
            p.Add(name);
            where += $" AND {RecordSql.Column(options, "list")} = @p{(p.Count - 1).ToString(CultureInfo.InvariantCulture)}";
        }
        var found = await RecordDb.RowsAsync(db, $"SELECT {RecordSql.Column(options, "code")}, {RecordFields.Shown(options, shown, culture)} FROM {RecordSql.Quoted(options.Key)} WHERE {where} ORDER BY [IsActive] DESC, [Id];", p, ["code", "label"], ct);
        foreach (var f in found) labels.TryAdd(EntityJson.Show(f["code"]), RecordValues.Shown(f["label"]));
        return labels;
    }

    // SCRUM-1250 (wave 2, P6): the label (a template or a name), the extra columns and the visible flag of one lookup, from one read of the target rows
    private static async Task WideAsync(IServiceProvider services, PEMSDbContext db, RecordField source, JsonObject lookup, string column, string label, IReadOnlyList<int> ids,
        IReadOnlyList<Dictionary<string, object?>> rows, IReadOnlyCollection<string> roles, string? userName, string culture, CancellationToken ct)
    {
        var columns = (lookup["columns"] as JsonObject)?.ToDictionary(c => c.Key, c => Str(c.Value)!, StringComparer.Ordinal) ?? [];
        var visibleAs = Str(lookup["visibleAs"]);
        var labelNames = Names(label);
        var target = await services.GetRequiredService<RecordTypeRegistry>().GetAsync(source.Target, ct);
        if (target is null || labelNames.Concat(columns.Values).Any(n => !IsPath(n) && RecordFields.Of(target, n) is null)) throw new GridQueryException($"The lookup '{column}' is not set up.");
        // null: the reader may not read them. The columns may need a right the label does not (labelWith: model)
        async Task<Dictionary<int, Dictionary<string, object?>>?> ReadAsync(IReadOnlyList<string> names, IReadOnlyList<string> asked)
        {
            if (await LookupTargets.SeenAsync(services, source, target, lookup, asked, roles, ct) is not { } seen) return null;
            var open = names.Where(n => seen.Field(n)?.CanRead(roles) != false).Distinct(StringComparer.Ordinal).ToList();
            return await ValuesAsync(db, seen, open, ids, roles, userName, culture, ct);
        }
        var all = RecordFieldGrants.LookupNames(lookup, target).ToList();
        var labelRows = await ReadAsync(labelNames, ModelLabelWith.Covers(source, target, labelNames) ? labelNames : all);
        if (labelNames.Any(n => target.Field(n)?.CanRead(roles) == false)) labelRows = null;
        var columnRows = columns.Count == 0 ? [] : await ReadAsync([.. columns.Values], all);
        var existing = visibleAs is null ? null : await ExistingAsync(db, target, ids, ct);   // the target rows that exist, visible or not
        Fill(rows, source.Name, column, label, columns, visibleAs, labelRows, columnRows, existing);
    }

    /// <summary>
    /// SCRUM-1250 (wave 2, P6): writes the columns of one lookup into the rows. <paramref name="labelRows"/> and <paramref name="columnRows"/> hold the target rows the reader may see (null: the
    /// reader may not read them at all), <paramref name="existing"/> the target rows that exist. A target the reader may not see gives no label and no column, and false in the visible column;
    /// a row without a target, or with one that does not exist, has nothing hidden (true). Pure.
    /// </summary>
    public static void Fill(IReadOnlyList<Dictionary<string, object?>> rows, string field, string column, string label, IReadOnlyDictionary<string, string> columns, string? visibleAs,
        IReadOnlyDictionary<int, Dictionary<string, object?>>? labelRows, IReadOnlyDictionary<int, Dictionary<string, object?>>? columnRows, IReadOnlySet<int>? existing)
    {
        foreach (var row in rows)
        {
            var id = Id(row.GetValueOrDefault(field));
            var found = id is { } key ? labelRows?.GetValueOrDefault(key) : null;
            row[column] = found is null ? null : EntityLabel.IsTemplate(label) ? Compose(label, n => found.GetValueOrDefault(n)) : found.GetValueOrDefault(label);
            var extra = id is { } columnKey ? columnRows?.GetValueOrDefault(columnKey) : null;
            foreach (var (name, from) in columns) row[name] = extra?.GetValueOrDefault(from);
            if (visibleAs is not null) row[visibleAs] = !(id is { } seen && existing?.Contains(seen) == true && labelRows?.ContainsKey(seen) != true);
        }
    }

    /// <summary>SCRUM-1250 (wave 2, P6): the read of several fields of the target rows the reader may see (the row access of the target, as a plain label).</summary>
    public static (string Sql, List<object?> Parameters) ValuesSql(RecordType target, IReadOnlyList<string> names, IReadOnlyList<int> ids, IReadOnlyCollection<string> roles, string? userName, string culture)
    {
        var p = ids.Cast<object?>().ToList();
        var visible = RecordRowAccess.AndCondition(target, roles, userName, p);
        var id = RecordSql.Sys(target, "id");
        var columns = names.Select(n => IsPath(n) ? LookupTargets.Sql(target, n.Split('.')[0], n.Split('.')[1]) ?? "NULL" : RecordFields.Shown(target, n, culture)).Prepend(id);
        return ($"SELECT {string.Join(", ", columns)} FROM {RecordSql.Quoted(target.Key)} WHERE {id} IN ({RecordDb.Marks(ids)}){visible};", p);
    }

    internal static async Task<Dictionary<int, Dictionary<string, object?>>> ValuesAsync(PEMSDbContext db, RecordType target, IReadOnlyList<string> names, IReadOnlyList<int> ids,
        IReadOnlyCollection<string> roles, string? userName, string culture, CancellationToken ct)
    {
        var values = new Dictionary<int, Dictionary<string, object?>>();
        if (ids.Count == 0) return values;
        var (sql, p) = ValuesSql(target, names, ids, roles, userName, culture);
        foreach (var f in await RecordDb.RowsAsync(db, sql, p, [.. names.Prepend("\u0001id")], ct))
            values[(int)f["\u0001id"]!] = names.ToDictionary(n => n, n => RecordValues.Shown(f[n]), StringComparer.Ordinal);
        return values;
    }

    private static async Task<HashSet<int>> ExistingAsync(PEMSDbContext db, RecordType target, IReadOnlyList<int> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return [];
        var id = RecordSql.Sys(target, "id");
        var found = await RecordDb.RowsAsync(db, $"SELECT {id} FROM {RecordSql.Quoted(target.Key)} WHERE {id} IN ({RecordDb.Marks(ids)});", ids.Cast<object?>().ToList(), ["id"], ct);
        return [.. found.Select(f => (int)f["id"]!)];
    }

    internal static async Task<Dictionary<int, object?>> LabelsAsync(PEMSDbContext db, RecordType target, string label, IReadOnlyList<int> ids, IReadOnlyCollection<string> roles, string? userName, string culture, CancellationToken ct)
    {
        var labels = new Dictionary<int, object?>();
        if (ids.Count == 0) return labels;
        var (sql, p) = ValuesSql(target, [label], ids, roles, userName, culture);   // SCRUM-1005: a row of the target the user may not see gives no label
        var found = await RecordDb.RowsAsync(db, sql, p, ["id", "label"], ct);
        foreach (var f in found) labels[(int)f["id"]!] = RecordValues.Shown(f["label"]);
        return labels;
    }
}
