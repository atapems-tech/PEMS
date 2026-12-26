using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Initialization;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1270 (W3 pilot of SCRUM-1250, design §4): the record type a model was converted from. Its table <c>[mod].[key_with_underscores]</c> is moved to <c>[module].[model]</c> once, when the model's
/// table does not exist yet, with every row: the system columns take their slugs (<c>Id</c> to <c>id</c> ...; <c>RecordKey</c> to <c>record-key</c>, kept for the shipped rows), the
/// <see cref="Columns"/> (old field name to field slug) are renamed, and each <see cref="Choices"/> fills a choice field from the row of a value list the old column pointed to. A column the
/// model does not name stays as it is. Nothing is dropped.
/// </summary>
public sealed record ModelLegacy(string RecordType, IReadOnlyDictionary<string, string> Columns, IReadOnlyList<ModelLegacyChoice> Choices)
{
    /// <summary>The system columns of a record table and the slug each takes in the model table.</summary>
    public static IReadOnlyList<(string Old, string Slug)> SystemColumns { get; } =
    [
        ("Id", "id"), ("RecordKey", "record-key"), ("IsActive", "is-active"), ("CreatedAtUtc", "created-at"), ("CreatedBy", "created-by"), ("UpdatedAtUtc", "updated-at"), ("UpdatedBy", "updated-by"),
        ("RowVersion", "row-version"),
    ];

    private static readonly CatalogInputs LegacyProperties = CatalogInputs.Of("model.legacy");
    private static readonly CatalogInputs ViewProperties = CatalogInputs.Of("model.legacy.view");

    /// <summary>SCRUM-1270: the shape of an old grid's views key and of an old grid column key.</summary>
    public static readonly System.Text.RegularExpressions.Regex ViewsKey = new("^[A-Za-z0-9][A-Za-z0-9._-]{0,99}$"), GridKey = new("^[A-Za-z_][A-Za-z0-9_]{0,99}$");

    /// <summary>SCRUM-1270: the saved views of the old lists of the record type (their views keys), which move to the model's list; see <see cref="ModelLegacyViews"/>.</summary>
    public IReadOnlyList<ModelLegacyView> Views { get; init; } = [];
    private static readonly CatalogInputs ChoiceProperties = CatalogInputs.Of("model.legacy.choice");

    /// <summary>The <c>legacy</c> of a model payload; null when it has none or it is not well formed (the model kind reports why, <see cref="Validate"/>).</summary>
    public static ModelLegacy? Parse(JsonNode? node)
    {
        if (node is not JsonObject o || KindChecks.Str(o["recordType"]) is not { } recordType || !RecordSql.TypeKey.IsMatch(recordType)) return null;
        var columns = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (old, slug) in o["columns"] as JsonObject ?? [])
            if (RecordSql.FieldName.IsMatch(old) && KindChecks.Str(slug) is { } s && Slug.IsValid(s)) columns[old] = s;
        var choices = (o["choices"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(c => new ModelLegacyChoice(KindChecks.Str(c["column"]) ?? "", KindChecks.Str(c["field"]) ?? "", KindChecks.Str(c["recordType"]) ?? "", KindChecks.Str(c["value"]) ?? ""))
            .Where(c => RecordSql.FieldName.IsMatch(c.Column) && Slug.IsValid(c.Field) && RecordSql.TypeKey.IsMatch(c.RecordType) && RecordSql.FieldName.IsMatch(c.Value)).ToList();
        var views = (o["views"] as JsonArray ?? []).OfType<JsonObject>().Select(v =>
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (old, slug) in v["columns"] as JsonObject ?? [])
                if (GridKey.IsMatch(old) && KindChecks.Str(slug) is { } s && Slug.IsValid(s)) map[old] = s;
            return new ModelLegacyView(KindChecks.Str(v["key"]) ?? "", map);
        }).Where(v => ViewsKey.IsMatch(v.Key)).ToList();
        return new ModelLegacy(recordType, columns, choices) { Views = views };
    }

    /// <summary>The check of <c>legacy</c> in a model: the record type, old column names to field slugs of the model, and choice fills into choice fields.</summary>
    public static void Validate(JsonNode? node, IReadOnlyDictionary<string, string?> fieldTypes, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonObject o) { errors.Add(new("/legacy", "wrong-type", "Def_Err_Type", "legacy is an object { recordType, columns, choices }.")); return; }
        KindChecks.UnknownProperties(o, "/legacy", LegacyProperties, errors);
        if (KindChecks.Str(o["recordType"]) is not { } rt || !RecordSql.TypeKey.IsMatch(rt)) errors.Add(new("/legacy/recordType", "required", "Def_Err_Required", "recordType is the key of the record type the model was converted from."));
        if (o["columns"] is { } cols)
        {
            if (cols is not JsonObject map) errors.Add(new("/legacy/columns", "wrong-type", "Def_Err_Type", "columns maps an old field name to a field slug of the model."));
            else
            {
                var targets = new HashSet<string>(StringComparer.Ordinal);
                foreach (var (old, slug) in map)
                {
                    var at = "/legacy/columns/" + old;
                    if (!RecordSql.FieldName.IsMatch(old) || RecordSql.IsReserved(old)) errors.Add(new(at, "invalid-name", "Def_Err_Key", $"'{old}' is not a field name of a record type (system columns are renamed by themselves)."));
                    if (KindChecks.Str(slug) is not { } s || !fieldTypes.ContainsKey(s)) errors.Add(new(at, "unknown-field", "Def_Err_UnknownField", "A column is renamed to a field slug of the model."));
                    else if (!targets.Add(s)) errors.Add(new(at, "duplicate", "Def_Err_Duplicate", $"Two columns are renamed to '{s}'."));
                }
            }
        }
        if (o["views"] is { } vs)
        {
            if (vs is not JsonArray views) errors.Add(new("/legacy/views", "wrong-type", "Def_Err_Type", "views is a list of { key, columns }."));
            else for (var i = 0; i < views.Count; i++)
            {
                var at = $"/legacy/views/{i}";
                if (views[i] is not JsonObject v) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A view move is { key, columns }.")); continue; }
                KindChecks.UnknownProperties(v, at, ViewProperties, errors);
                if (KindChecks.Str(v["key"]) is not { } key || !ViewsKey.IsMatch(key)) errors.Add(new(at + "/key", "required", "Def_Err_Required", "key is the views key of the old list."));
                if (v["columns"] is null) continue;
                if (v["columns"] is not JsonObject map) { errors.Add(new(at + "/columns", "wrong-type", "Def_Err_Type", "columns maps an old grid column key to a field slug of the model.")); continue; }
                foreach (var (old, slug) in map)
                    if (!GridKey.IsMatch(old) || KindChecks.Str(slug) is not { } s || !fieldTypes.ContainsKey(s))
                        errors.Add(new(at + "/columns/" + old, "unknown-field", "Def_Err_UnknownField", "A grid column key is mapped to a field slug of the model."));
            }
        }
        if (o["choices"] is { } ch)
        {
            if (ch is not JsonArray list) { errors.Add(new("/legacy/choices", "wrong-type", "Def_Err_Type", "choices is a list.")); return; }
            for (var i = 0; i < list.Count; i++)
            {
                var at = $"/legacy/choices/{i}";
                if (list[i] is not JsonObject c) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A choice fill is { column, field, recordType, value }.")); continue; }
                KindChecks.UnknownProperties(c, at, ChoiceProperties, errors);
                if (KindChecks.Str(c["column"]) is not { } col || !RecordSql.FieldName.IsMatch(col)) errors.Add(new(at + "/column", "required", "Def_Err_Required", "column is the old field that held the id of a value list row."));
                if (KindChecks.Str(c["field"]) is not { } f || !fieldTypes.TryGetValue(f, out var type) || type != "choice") errors.Add(new(at + "/field", "unknown-field", "Def_Err_UnknownField", "field is a choice field of the model."));
                if (KindChecks.Str(c["recordType"]) is not { } source || !RecordSql.TypeKey.IsMatch(source)) errors.Add(new(at + "/recordType", "required", "Def_Err_Required", "recordType is the record type of the value list."));
                if (KindChecks.Str(c["value"]) is not { } v || !RecordSql.FieldName.IsMatch(v)) errors.Add(new(at + "/value", "required", "Def_Err_Required", "value is the field of the value list row whose text, in lower case, is the choice slug."));
            }
        }
    }
}

/// <summary>SCRUM-1270: the saved views of an old list (<see cref="Key"/>, its views key) and its grid column keys that are not old field names (a label column) to field slugs.</summary>
public sealed record ModelLegacyView(string Key, IReadOnlyDictionary<string, string> Columns);

/// <summary>
/// SCRUM-1270 (W3 pilot, loss fix): the saved grid views of a converted module's old lists move to the model's list (views key <c>m.x</c>): the views key changes and the column keys of the saved
/// state (columns, sort, filters) take the model's (old field name to field slug through <c>legacy.columns</c> and the view's own <c>columns</c>; a lookup, choice or status field is its label
/// column, which neither sorts nor filters, so its sort and filter are dropped). A view whose name the model's list already has for the same user or role stays where it is. Runs at start, after
/// the schema; once moved, nothing matches the old key any more.
/// </summary>
public static class ModelLegacyViews
{
    /// <summary>The camel-case grid keys of the system columns of a record type and their slugs.</summary>
    private static readonly IReadOnlyDictionary<string, string> SystemKeys = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["id"] = "id", ["recordKey"] = "record-key", ["isActive"] = "is-active", ["createdAtUtc"] = "created-at", ["createdBy"] = "created-by", ["updatedAtUtc"] = "updated-at", ["updatedBy"] = "updated-by",
    };

    /// <summary>Old grid key to new grid key, for a model with its legacy and the view.</summary>
    public static Dictionary<string, (string Key, bool Label)> KeyMap(ModelTable model, ModelLegacy legacy, ModelLegacyView view)
    {
        var map = new Dictionary<string, (string Key, bool Label)>(StringComparer.Ordinal);
        foreach (var (old, slug) in SystemKeys) map[old] = (slug, false);
        foreach (var (old, slug) in legacy.Columns.Concat(view.Columns))
        {
            var field = model.Fields.FirstOrDefault(f => f.Slug == slug);
            var label = field?.Type is "lookup" or "choice" or "status";
            map[old] = (label ? ModelDefaults.LabelColumn(slug) : slug, label);
        }
        foreach (var f in model.Fields)   // a field whose name did not change (title, note): a label column when it has one
            if (!map.ContainsKey(f.Slug) && f.Type is "lookup" or "choice" or "status") map[f.Slug] = (ModelDefaults.LabelColumn(f.Slug), true);
        return map;
    }

    /// <summary>The saved state of a grid view (<c>{ cols: [ { key, ... } ], sort: [ { key, desc } ], filters: { key: value }, search, density }</c>) with its column keys renamed; the text as it was when it does not parse.</summary>
    public static string Rename(string stateJson, IReadOnlyDictionary<string, (string Key, bool Label)> map)
    {
        JsonObject? state;
        try { state = JsonNode.Parse(stateJson) as JsonObject; }
        catch (JsonException) { return stateJson; }
        if (state is null) return stateJson;
        foreach (var col in (state["cols"] as JsonArray ?? []).OfType<JsonObject>())
            if (KindChecks.Str(col["key"]) is { } k && map.TryGetValue(k, out var to)) col["key"] = to.Key;
        if (state["sort"] is JsonArray sort)
        {
            foreach (var s in sort.OfType<JsonObject>().ToList())
            {
                if (KindChecks.Str(s["key"]) is not { } k || !map.TryGetValue(k, out var to)) continue;
                if (to.Label) sort.Remove(s); else s["key"] = to.Key;
            }
        }
        if (state["filters"] is JsonObject filters)
        {
            foreach (var (k, v) in filters.ToList())
            {
                if (!map.TryGetValue(k, out var to)) continue;
                filters.Remove(k);
                if (!to.Label) filters[to.Key] = v?.DeepClone();
            }
        }
        return state.ToJsonString();
    }

    public static async Task<IReadOnlyList<string>> ApplyAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var problems = new List<string>();
        var db = services.GetRequiredService<PEMSDbContext>();
        var moved = 0;
        foreach (var definition in await services.GetRequiredService<IDefinitionStore>().ListPublishedAsync(SlugKinds.Model, "core", ct))
        {
            if (ModelTable.From(definition) is not { Legacy: { Views.Count: > 0 } legacy } model) continue;
            foreach (var view in legacy.Views)
            {
                var rows = await db.GridSavedViews.Where(v => v.ViewsKey == view.Key).ToListAsync(ct);
                if (rows.Count == 0) continue;
                var map = KeyMap(model, legacy, view);
                foreach (var row in rows)
                {
                    if (await db.GridSavedViews.AnyAsync(v => v.ViewsKey == definition.Key && v.ScopeKind == row.ScopeKind && v.ScopeKey == row.ScopeKey && v.Name == row.Name, ct))
                    {
                        problems.Add(InstallNote.Kept($"model {definition.Key}: the saved view '{row.Name}' of {row.ScopeKind} {row.ScopeKey} on the old list {view.Key} is kept there; the model's list has a view of that name."));
                        continue;
                    }
                    row.ViewsKey = definition.Key;
                    row.StateJson = Rename(row.StateJson, map);
                    moved++;
                }
            }
        }
        if (moved > 0) await db.SaveChangesAsync(ct);
        if (moved > 0) services.GetService<ILoggerFactory>()?.CreateLogger("ModelLegacyViews").LogInformation("Saved grid views moved to the lists of the models: {Count}.", moved);
        return problems;
    }
}

/// <summary>SCRUM-1270: a choice field filled from a value list: the old <see cref="Column"/> held the id of a row of <see cref="RecordType"/>, whose <see cref="Value"/> in lower case is the choice slug.</summary>
public sealed record ModelLegacyChoice(string Column, string Field, string RecordType, string Value);
