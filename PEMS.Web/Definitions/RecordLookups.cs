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
/// its lookup field <c>field</c> points to. The target is a record type (read with its own rights; a row of it the user may not see gives no label, SCRUM-1005) or a
/// platform entity of the catalog (<c>entity:Employee</c>, read with the entity's read rights). A value that is not a row id gives no label. SCRUM-1203: a lookup may also name a
/// <c>choice</c> field (the title, or <c>label</c>, of the option row of its value list whose <c>code</c> is the value) or a <c>status</c> field (the stage name of its workflow); for these
/// <c>label</c> is optional and a value without a label shows itself.
/// SCRUM-1250 (wave 2, P6): the label of a lookup may be a template over the target (<c>"{FirstName} {LastName}"</c> of an entity, <c>"{key} - {title}"</c> of a model; <see cref="EntityLabel"/>'s
/// rule for an empty part) or one per language (<c>{ "fa": "{NameFa}", "en": "{NameEn}" }</c>); <c>"columns": { "statusCategory": "category" }</c> reads more columns of the target row (with the
/// target's rights), and <c>"visibleAs": "otherVisible"</c> adds a yes/no column that is false when the target row exists and the reader may not see it.
/// SCRUM-1250 (ERP round 1), the two words of the entity grid's lookups: <c>"labelAccess": "grid"</c> reads the label and the columns of a lookup (nothing else of the target) under the permission of the
/// source, not under the target's own rights and row access; <c>"from": "groupId", "target": "entity:Group"</c> in place of <c>field</c> labels a row two steps away: the id is the value an
/// earlier lookup of the list gave (its name or one of its <c>columns</c>), and <c>target</c> says of what (a model or a platform entity). SCRUM-1374: <c>from</c> may also name a field of the rows
/// that holds a plain id (a record of any kind, with the kind in another field): one lookup per kind, and the reader of the rows takes the one of its kind.
/// </summary>
public static class RecordLookups
{
    /// <summary>SCRUM-1250 (ERP round 1): the value of <c>labelAccess</c>: the label is read under the source's permission.</summary>
    public const string GridAccess = "grid";

    private static readonly CatalogInputs LookupProperties = CatalogInputs.Of("lookup");

    /// <summary>SCRUM-1250 (ERP round 1): true for a lookup that names the source's permission as the right of its label.</summary>
    public static bool UnderGrid(JsonObject lookup) => EntityJson.Str(lookup["labelAccess"]) == GridAccess;

    /// <summary>SCRUM-1250 (ERP round 1): the lookup field a row's label comes through: the record type's own <c>field</c>, or for a chained lookup one made of its <c>from</c> column and <c>target</c>.</summary>
    public static RecordField? SourceOf(RecordType type, JsonObject lookup)
        => EntityJson.Str(lookup["from"]) is { } from
            ? new RecordField(from, "lookup", null, false, 18, 2, false, false, EntityJson.Str(lookup["target"]), null, null, null, null, null)
            : type.Field(EntityJson.Str(lookup["field"]));

    /// <summary>A label of a lookup: a field of the target record type, or (SCRUM-1006) a readable property of a platform entity such as Name.</summary>
    public static readonly System.Text.RegularExpressions.Regex Label = new("^[A-Za-z][A-Za-z0-9]{0,63}$", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>SCRUM-1250 (wave 2, P6): the name of a column a lookup adds (<c>columns</c>, <c>visibleAs</c>).</summary>
    public static readonly System.Text.RegularExpressions.Regex ColumnName = new("^[A-Za-z][A-Za-z0-9]{0,63}$", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>SCRUM-1250 (wave 2, P6): the most columns of the target one lookup reads.</summary>
    public const int MaxColumns = 10;

    private static readonly System.Text.RegularExpressions.Regex Part = new(@"\{([^{}]*)\}", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>SCRUM-1250 (wave 2, P6): a name a label or a column reads: a property (<c>Name</c>) or a field slug (<c>name-fa</c>).</summary>
    public static bool IsName(string? name) => name is not null && (Label.IsMatch(name) || Slug.IsValid(name) || IsPath(name));

    /// <summary>SCRUM-1080: a property of the row a key property of the target points to: <c>EmployeeId.Position</c> (the user's employee, then its position). One step, platform entities only.</summary>
    public static bool IsPath(string name) => name.Split('.') is [{ Length: > 2 } key, var property] && key.EndsWith("Id", StringComparison.Ordinal) && Label.IsMatch(key) && Label.IsMatch(property);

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
            ? (IsPersian(culture) ? EntityJson.Str(byLanguage["fa"]) ?? EntityJson.Str(byLanguage["en"]) : EntityJson.Str(byLanguage["en"]) ?? EntityJson.Str(byLanguage["fa"])) ?? ""
            : EntityJson.Str(label) ?? "";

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
        if (node is not JsonArray lookups) { errors.Add(new("/lookups", "wrong-type", "Def_Err_Type", "lookups is a list.")); return; }
        for (var i = 0; i < lookups.Count; i++)
            // SCRUM-1203: label may be left out; a choice field then shows its option's title and a status field its stage name (a lookup field still needs it, checked when it runs)
            if (lookups[i] is not JsonObject l || string.IsNullOrWhiteSpace(EntityJson.Str(l["name"])) || (l["from"] is null && !(RecordLookupVia.Check(l, fields) ?? fields.Contains(EntityJson.Str(l["field"]) ?? "")))
                || (l["label"] is { } lb && !IsLabelNode(lb)))   // SCRUM-1258: a slug labels from a model; SCRUM-1250 (wave 2, P6): a template, or one per language
                errors.Add(new($"/lookups/{i}", "wrong-lookup", "Def_Err_Type", $"A lookup is {{ name, field (a lookup, choice or status field among the {among}), label (a field of the target, or a readable property of a platform entity, or a template of them such as \"{{FirstName}} {{LastName}}\", or {{ fa, en }} of these; optional for a choice or status field) }}."));
            else
            {
                foreach (var name in LookupProperties.Unknown(l)) errors.Add(new($"/lookups/{i}/{name}", "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a property of a lookup."));
                // SCRUM-1250 (ERP round 1): a chained lookup, and the right a label is read with
                if (l["from"] is { } fromNode)
                {
                    var given = lookups.Take(i).OfType<JsonObject>().SelectMany(e => ((e["columns"] as JsonObject)?.Select(c => (string?)c.Key) ?? []).Append(EntityJson.Str(e["name"]))).Append("id");   // SCRUM-1120: or the id of the row itself (another model or entity over the same table)
                    if (l["field"] is not null || EntityJson.Str(fromNode) is not { } from || !given.Contains(from, StringComparer.Ordinal) && !fields.Contains(from))   // SCRUM-1374: or a plain id field
                        errors.Add(new($"/lookups/{i}/from", "unknown-field", "Def_Err_UnknownField", "from names an earlier lookup of this list, one of its columns, id (the row itself), or a field among the fields, whose value is the id of the row to label; it is given in place of field."));
                    if (l["label"] is null) errors.Add(new($"/lookups/{i}/label", "required", "Def_Err_Required", "A lookup with from names its label."));
                }
                if (l["from"] is null ? l["target"] is not null && !RecordLookupTree.Names(l) : EntityJson.Str(l["target"]) is not { } target || !(RecordEntityLookups.EntityTarget.IsMatch(target) || RecordSql.IsTypeKey(target)))
                    errors.Add(new($"/lookups/{i}/target", "wrong-type", "Def_Err_Type", "target is a model (module.model) or a platform entity (entity:Name), with from: what the value of from is the id of; with field only next to path: the model of the tree."));
                if (l["labelAccess"] is { } access && EntityJson.Str(access) != GridAccess)
                    errors.Add(new($"/lookups/{i}/labelAccess", "wrong-type", "Def_Err_Type", "labelAccess is \"grid\": the label and the columns are read under the permission of the source."));
                RecordAccess.CheckPermission(l[RecordAccess.Permission], $"/lookups/{i}/permission", errors);   // SCRUM-1364: the target model is read under this permission
                // SCRUM-1250 (wave 2, P6): more columns of the target row, and the yes/no column of a target the reader may not see
                var taken = lookups.OfType<JsonObject>().Select(x => EntityJson.Str(x["name"])).Concat(fields).ToList();
                if (l["columns"] is { } columns && (columns is not JsonObject map || map.Count is 0 or > MaxColumns
                        || map.Any(c => !ColumnName.IsMatch(c.Key) || taken.Contains(c.Key, StringComparer.Ordinal) || !IsName(EntityJson.Str(c.Value)))))
                    errors.Add(new($"/lookups/{i}/columns", "wrong-lookup", "Def_Err_Type", $"columns is {{ column name: a field of the target (or a readable property of a platform entity) }}, 1 to {MaxColumns}, each name a new column of the rows."));
                if (l["visibleAs"] is { } visibleAs && (!ColumnName.IsMatch(EntityJson.Str(visibleAs) ?? "") || taken.Contains(EntityJson.Str(visibleAs), StringComparer.Ordinal)
                        || (l["columns"] as JsonObject)?.ContainsKey(EntityJson.Str(visibleAs)!) == true))
                    errors.Add(new($"/lookups/{i}/visibleAs", "wrong-lookup", "Def_Err_Type", "visibleAs is the name of a new column of the rows: false when the target row exists and the reader may not see it."));
                RecordLookupPaths.Check(l, i, errors);   // SCRUM-1250 (ERP round 1): the path of a row of a tree model
            }
    }

    private static bool IsLabelNode(JsonNode label)
        => label is JsonObject byLanguage
            ? byLanguage.Count is 1 or 2 && byLanguage.All(p => p.Key is "fa" or "en" && IsLabel(EntityJson.Str(p.Value)))
            : IsLabel(EntityJson.Str(label));

    /// <summary>SCRUM-1203: the shown text of a choice or status value: its label, or the value itself when none is known (a chart never loses a group).</summary>
    public static object? Labelled(object? value, IReadOnlyDictionary<string, object?> labels)
    {
        if (value is null) return null;
        var text = EntityJson.Show(value);
        return text.Length == 0 ? null : labels.TryGetValue(text, out var label) && label is not null ? label : text;
    }

    /// <summary>SCRUM-1203: the stage names of a workflow definition by status value (the stage <c>key</c> and its <c>businessStatus</c>), in the reader's language; the end values
    /// <c>completed</c> and <c>rejected</c> have engine texts. Pure, so it is tested without a database.</summary>
    public static Dictionary<string, object?> StageLabels(string? workflowPayloadJson, bool persian)
    {
        string End(params (string Language, string? Text)[] texts) => TranslatableText.Of(texts).Resolve(CultureInfo.GetCultureInfo(persian ? "fa" : "en"));
        var labels = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["completed"] = End(("en", "Completed"), ("fa", "تکمیل‌شده")),
            ["rejected"] = End(("en", "Rejected"), ("fa", "ردشده")),
        };
        if (workflowPayloadJson is null || JsonNode.Parse(workflowPayloadJson) is not JsonObject payload || payload["stages"] is not JsonArray stages) return labels;
        foreach (var s in stages.OfType<JsonObject>())
        {
            var name = persian && EntityJson.Str(s["nameFa"]) is { Length: > 0 } fa ? fa : EntityJson.Str(s["name"]);
            if (string.IsNullOrWhiteSpace(name)) continue;
            foreach (var k in new[] { EntityJson.Str(s["key"]), EntityJson.Str(s["businessStatus"]) })
                if (!string.IsNullOrWhiteSpace(k)) labels[k] = name;
        }
        return labels;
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
            if (EntityJson.Str(status["slug"]) is { Length: > 0 } slug && status["title"] is JsonObject title)
                labels.TryAdd(slug, new RecordChoice(slug, EntityJson.Str(title["en"]), EntityJson.Str(title["fa"])).Title(culture));
        return labels;
    }

    /// <summary>SCRUM-1203: the list name a value list keeps in the shared option record type: the one <c>list</c> value all its shipped rows carry, or null when the record type
    /// holds this list alone (its rows carry none, or several). Pure, so it is tested without a database.</summary>
    public static string? ListName(string? referencePayloadJson)
    {
        if (referencePayloadJson is null || JsonNode.Parse(referencePayloadJson) is not JsonObject payload || payload["rows"] is not JsonArray rows) return null;
        var names = rows.OfType<JsonObject>().Select(r => EntityJson.Str((r["values"] as JsonObject)?["list"])).Distinct().ToList();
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
            if (l[RecordLookupVia.Property] is not null) { await RecordLookupVia.ApplyAsync(services, db, type, l, rows, roles, userName, culture, ct); continue; }   // SCRUM-1111 (ERP finish B3): a label two steps away
            var column = EntityJson.Str(l["name"])!;
            var source = SourceOf(type, l);   // SCRUM-1250 (ERP round 1): or the value an earlier lookup gave
            var underGrid = UnderGrid(l);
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
                // SCRUM-1203: a choice shows the title of its option row, a status the name of its workflow stage, in the reader's language
                var texts = source.Type == "choice" && source.Choices is { } own
                    ? own.GroupBy(c => c.Slug, StringComparer.Ordinal).ToDictionary(g => g.Key, g => (object?)g.First().Title(culture), StringComparer.Ordinal)   // SCRUM-1258: a model's choice field holds its own choices
                    : source.Type == "status" && type.IsModel
                    ? StatusLabels((await services.GetRequiredService<IDefinitionStore>().GetPublishedAsync("workflow", type.Key, "core", ct))?.PayloadJson, culture)   // SCRUM-1258: the statuses of the model's workflow m.x
                    : source.Type == "choice"
                    ? await ChoiceLabelsAsync(services, db, source, label, rows.Select(r => r.GetValueOrDefault(source.Name)).Where(v => v is not null).Select(v => EntityJson.Show(v)).Where(v => v.Length > 0).Distinct(StringComparer.Ordinal).Take(MaxIds).ToList(), roles, culture, ct)
                    : StageLabels(source.Workflow is null ? null : (await services.GetRequiredService<IDefinitionStore>().GetPublishedAsync("workflow", source.Workflow, "core", ct))?.PayloadJson, IsPersian(culture));
                foreach (var row in rows) row[column] = Labelled(row.GetValueOrDefault(source.Name), texts);
                continue;
            }
            if (source is { Type: ModelReferences.Type })
            {
                // SCRUM-1302 (A8): a polymorphic reference, one read per target: a model by its title field (its own read rights and row access), a platform entity by label (the catalog's rights)
                var texts = new Dictionary<string, object?>(StringComparer.Ordinal);
                foreach (var (target, targetIds) in ModelReferences.Group(rows.Select(r => r.GetValueOrDefault(source.Name))))
                {
                    var readIds = targetIds.Take(MaxIds).ToList();
                    Dictionary<int, object?>? found = null;
                    if (RecordEntityLookups.EntityName(target) is { } referencedEntity)
                    {
                        if (label.Length > 0) found = await RecordEntityLookups.LabelsAsync(services, referencedEntity, label, readIds, roles, ct);
                    }
                    else if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(target, ct) is { } referenced && await RecordAccess.CanReadAsync(services, referenced, roles, ct))
                    {
                        var title = referenced.TitleField ?? "id";
                        if (referenced.Field(title)?.CanRead(roles) != false) found = await LabelsAsync(db, referenced, title, readIds, roles, userName, culture, ct);
                    }
                    foreach (var (id, text) in found ?? new Dictionary<int, object?>()) texts[new ReferenceValue(target, id).ToString()] = text;
                }
                foreach (var row in rows) row[column] = row.GetValueOrDefault(source.Name) is string value ? texts.GetValueOrDefault(value) : null;
                continue;
            }
            // SCRUM-1080: the names of the ids of a link list that names its target
            if (source is not null && RecordLinkTargets.Of(type, source.Name) is { } linkList) { await RecordLinkTargets.FillAsync(services, linkList, source.Name, column, rows, roles, ct); continue; }
            if (source?.Type != "lookup" || label.Length == 0) throw new GridQueryException($"The lookup '{column}' is not set up.");
            var ids = rows.Select(r => Id(r.GetValueOrDefault(source.Name))).OfType<int>().Distinct().Take(MaxIds).ToList();
            // SCRUM-1250 (wave 2, P6): a template label, more columns or the visible flag read the target rows once, by their own rule; a plain label reads as before
            if (EntityLabel.IsTemplate(label) || l["columns"] is JsonObject || l["visibleAs"] is not null)
            {
                await WideAsync(services, db, source, l, column, label, ids, rows, roles, userName, culture, ct);
                continue;
            }
            Dictionary<int, object?>? labels;
            if (RecordEntityLookups.EntityName(source.Target) is { } entityName)
                // SCRUM-1006: the label of a platform entity, read through the catalog with the entity's own read rights
                labels = await RecordEntityLookups.LabelsAsync(services, entityName, label, ids, roles, ct, byModel: underGrid || ModelLabelWith.Covers(source, entityName, label) || await NamedAsync(services, l, roles, ct));   // SCRUM-1250 (E6b): or the model's; SCRUM-1364: or the lookup's permission
            else
            {
                var target = await services.GetRequiredService<RecordTypeRegistry>().GetAsync(source.Target, ct);
                if (target is null || RecordFields.Of(target, label) is null) throw new GridQueryException($"The lookup '{column}' is not set up.");
                // SCRUM-1310: the row grant of the reader; SCRUM-1364: or the permission the lookup names
                // SCRUM-1263: a label field of the target the reader may not read gives no label
                labels = await SeenAsync(services, target, l, underGrid, roles, ct) is { } seen && seen.Field(label)?.CanRead(roles) != false ? await LabelsAsync(db, seen, label, ids, roles, userName, culture, ct) : null;
            }
            foreach (var row in rows) row[column] = labels is not null && Id(row.GetValueOrDefault(source.Name)) is { } id ? labels.GetValueOrDefault(id) : null;
        }
    }

    /// <summary>SCRUM-1364: whether the lookup names a <c>permission</c> and the reader holds it: the named label and columns of a platform entity are then read without the entity's own right.</summary>
    private static async Task<bool> NamedAsync(IServiceProvider services, JsonObject lookup, IReadOnlyCollection<string> roles, CancellationToken ct)
        => EntityJson.Str(lookup[RecordAccess.Permission]) is { Length: > 0 } named && await services.GetRequiredService<IDefinitionAccess>().CanOpenAsync(named, roles, ct);

    /// <summary>The target of a lookup as the reader sees it: every row under the permission of the source (<c>labelAccess: "grid"</c>), else under the lookup's own <c>permission</c> or the model's read right; null when the reader may not read it.</summary>
    private static async Task<RecordType?> SeenAsync(IServiceProvider services, RecordType target, JsonObject lookup, bool underGrid, IReadOnlyCollection<string> roles, CancellationToken ct)
        => underGrid && !target.Fixed
            ? await RecordRowAccess.BindAsync(services, RecordAccess.EveryRow(target), roles, ct)
            : await RecordFieldGrants.ReaderAsync(services, target, lookup, RecordFieldGrants.LookupNames(lookup, target), roles, ct);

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
        var options = await services.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(payload["recordType"]), ct);
        if (options is null || options.Field("code") is null) return labels;
        var shown = label.Length > 0 ? label : options.TitleField ?? "code";
        if (RecordFields.Of(options, shown) is null) throw new GridQueryException($"'{shown}' is not a field of {options.Key}.");
        if (!await RecordAccess.CanReadAsync(services, options, roles, ct)) return labels;
        var p = values.Cast<object?>().ToList();
        var where = $"{RecordSql.Column(options, "code")} IN ({string.Join(", ", values.Select((_, i) => "@p" + i.ToString(CultureInfo.InvariantCulture)))})";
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
        var columns = (lookup["columns"] as JsonObject)?.ToDictionary(c => c.Key, c => EntityJson.Str(c.Value)!, StringComparer.Ordinal) ?? [];
        var visibleAs = EntityJson.Str(lookup["visibleAs"]);
        var labelNames = Names(label);
        var underGrid = UnderGrid(lookup);   // SCRUM-1250 (ERP round 1): the label and the columns under the source's permission
        Dictionary<int, Dictionary<string, object?>>? labelRows, columnRows;   // null: the reader may not read them
        HashSet<int>? existing = null;                                        // the target rows that exist, visible or not (only for the flag)
        if (RecordEntityLookups.EntityName(source.Target) is { } entityName)
        {
            // the label under the entity's rights, or the model's when the lookup's own targetLabel covers what it reads; the columns under the entity's rights (both under the source's with labelAccess)
            var named = await NamedAsync(services, lookup, roles, ct);   // SCRUM-1364
            labelRows = await RecordEntityLookups.ValuesAsync(services, entityName, labelNames, ids, roles, ct, byModel: underGrid || named || ModelLabelWith.Covers(source, entityName, labelNames));
            columnRows = columns.Count == 0 ? [] : await RecordEntityLookups.ValuesAsync(services, entityName, columns.Values.Distinct(StringComparer.Ordinal).ToList(), ids, roles, ct, byModel: underGrid || named);
            if (visibleAs is not null) existing = labelRows is null ? [.. ids] : [.. labelRows.Keys];   // an entity has no row rule here: what the reader may not read is not visible
        }
        else
        {
            var target = await services.GetRequiredService<RecordTypeRegistry>().GetAsync(source.Target, ct);
            if (target is null || labelNames.Concat(columns.Values).Any(n => RecordFields.Of(target, n) is null)) throw new GridQueryException($"The lookup '{column}' is not set up.");
            var seen = await SeenAsync(services, target, lookup, underGrid, roles, ct);   // SCRUM-1364: or under the permission the lookup names
            var readable = seen is not null;
            target = seen ?? target;
            bool Can(string name) => target.Field(name)?.CanRead(roles) != false;
            var all = readable ? await ValuesAsync(db, target, labelNames.Concat(columns.Values).Where(Can).Distinct(StringComparer.Ordinal).ToList(), ids, roles, userName, culture, ct) : null;
            labelRows = all is not null && labelNames.All(Can) ? all : null;
            columnRows = all;
            if (visibleAs is not null) existing = await ExistingAsync(db, target, ids, ct);
        }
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
        var inList = string.Join(", ", ids.Select((_, i) => "@p" + i.ToString(CultureInfo.InvariantCulture)));
        var visible = RecordRowAccess.Condition(target, roles, userName, v => { p.Add(v); return "@p" + (p.Count - 1).ToString(CultureInfo.InvariantCulture); }) is { } rc ? " AND " + rc : "";
        var id = RecordSql.Sys(target, "id");
        return ($"SELECT {string.Join(", ", names.Select(n => RecordFields.Shown(target, n, culture)).Prepend(id))} FROM {RecordSql.Quoted(target.Key)} WHERE {id} IN ({inList}){visible};", p);
    }

    private static async Task<Dictionary<int, Dictionary<string, object?>>> ValuesAsync(PEMSDbContext db, RecordType target, IReadOnlyList<string> names, IReadOnlyList<int> ids,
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
        var found = await RecordDb.RowsAsync(db, $"SELECT {id} FROM {RecordSql.Quoted(target.Key)} WHERE {id} IN ({string.Join(", ", ids.Select((_, i) => "@p" + i.ToString(CultureInfo.InvariantCulture)))});", ids.Cast<object?>().ToList(), ["id"], ct);
        return [.. found.Select(f => (int)f["id"]!)];
    }

    internal static async Task<Dictionary<int, object?>> LabelsAsync(PEMSDbContext db, RecordType target, string label, IReadOnlyList<int> ids, IReadOnlyCollection<string> roles, string? userName, string culture, CancellationToken ct)
    {
        var labels = new Dictionary<int, object?>();
        if (ids.Count == 0) return labels;
        var p = ids.Cast<object?>().ToList();
        var inList = string.Join(", ", ids.Select((_, i) => "@p" + i.ToString(CultureInfo.InvariantCulture)));
        // SCRUM-1005: a row of the target the user may not see gives no label
        var visible = RecordRowAccess.Condition(target, roles, userName, v => { p.Add(v); return "@p" + (p.Count - 1).ToString(CultureInfo.InvariantCulture); }) is { } rc ? " AND " + rc : "";
        var id = RecordSql.Sys(target, "id");   // SCRUM-1258: [id] in a model
        var found = await RecordDb.RowsAsync(db, $"SELECT {id}, {RecordFields.Shown(target, label, culture)} FROM {RecordSql.Quoted(target.Key)} WHERE {id} IN ({inList}){visible};", p, ["id", "label"], ct);
        foreach (var f in found) labels[(int)f["id"]!] = RecordValues.Shown(f["label"]);
        return labels;
    }
}
