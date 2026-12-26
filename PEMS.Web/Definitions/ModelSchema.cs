using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Initialization;

namespace PEMS.Web.Definitions;

// SCRUM-1252 (W1-A of SCRUM-1250, design §3.4 schema rule, §3.4c, §3.4d): the general schema applier. Every module has its own SQL schema named by its slug, every model its table
// [module-slug].[model-slug], every field its column [field-slug]; the system columns are slugs too. Every identifier comes from a valid slug and is bracketed. Additive only: a schema, a table,
// a nullable column, an index, a wider column. Narrowing or a type change makes a new column beside the old one, and only where the definition says what becomes of the values (storage.changed,
// FieldChange, FieldRetype); a drop is never done. Every change is written to [admin].[schema-ledger]. The record types of schema mod (RecordSchemaApplier) are not touched.
// SCRUM-1418: in the table a model adopts, only the model's own columns [x-slug] are added and changed; no old column is renamed, altered or dropped (compiled classes read them).

/// <summary>One field of a model: a nullable column named by its slug.</summary>
public sealed record ModelField(string Slug, string Type, int? MaxLength, bool Multiline, int Precision, int Scale)
{
    public string SqlType => RecordSql.SqlTypeOf(Type, MaxLength, Multiline, Precision, Scale);

    /// <summary>SCRUM-1270: the slugs of a choice field's choices (empty for other fields).</summary>
    public IReadOnlyList<string> Choices { get; init; } = [];

    /// <summary>SCRUM-1418: the choices with their titles, by which a text finds its choice when the type changes.</summary>
    public IReadOnlyList<(string Slug, string En, string Fa)> Titles { get; init; } = [];

    /// <summary>SCRUM-1418: the model or entity a lookup points to.</summary>
    public string? Target { get; init; }
}

/// <summary>An index of a model on field slugs (system columns included).</summary>
public sealed record ModelIndex(IReadOnlyList<string> Fields, bool Unique);

/// <summary>A model as the schema sees it: its module, its slug, its fields and indexes, and the published version (for the ledger).</summary>
public sealed record ModelTable(string Module, string Slug, IReadOnlyList<ModelField> Fields, IReadOnlyList<ModelIndex> Indexes, int Version = 0)
{
    /// <summary>The model of a published <c>model</c> definition (key <c>m.x</c>); null for a key that is not a slug address or a payload that is not an object.</summary>
    public static ModelTable? From(PublishedDefinition definition)
    {
        if (!PEMS.Application.Definitions.Slug.TryParseKey(SlugKinds.Model, definition.Key, out var module, out _, out var slug)) return null;
        JsonObject? root;
        try { root = JsonNode.Parse(definition.PayloadJson) as JsonObject; }
        catch (JsonException) { return null; }
        return root is null ? null : Parse(module, slug, root, definition.VersionNumber);
    }

    public static ModelTable Parse(string module, string slug, JsonObject payload, int version = 0)
    {
        static int? Int(JsonNode? n) => n is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;
        var fields = (payload["fields"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(f => new ModelField(KindChecks.Str(f["slug"]) ?? "", KindChecks.Str(f["type"]) ?? "text", Int(f["maxLength"]), f["multiline"] is JsonValue m && m.TryGetValue<bool>(out var ml) && ml,
                Int(f["precision"]) ?? 18, Int(f["scale"]) ?? 2)
            {
                Choices = (f["choices"] as JsonArray ?? []).OfType<JsonObject>().Select(c => KindChecks.Str(c["slug"])).OfType<string>().ToList(),
                Titles = (f["choices"] as JsonArray ?? []).OfType<JsonObject>().Where(c => KindChecks.Str(c["slug"]) is not null)
                    .Select(c => (KindChecks.Str(c["slug"])!, KindChecks.Str((c["title"] as JsonObject)?["en"]) ?? "", KindChecks.Str((c["title"] as JsonObject)?["fa"]) ?? "")).ToList(),
                Target = KindChecks.Str(f["target"]),
            })
            .Where(f => PEMS.Application.Definitions.Slug.IsValid(f.Slug)).ToList();
        if (ModelAdoption.Parse(payload["adopt"]) is { } adopt) fields = fields.Where(f => adopt.IsOwn(f.Slug)).ToList();   // SCRUM-1418: the schema makes only the columns that are the model's own
        var indexes = (payload["indexes"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(i => new ModelIndex((i["fields"] as JsonArray ?? []).Select(KindChecks.Str).OfType<string>().ToList(), i["unique"] is JsonValue u && u.TryGetValue<bool>(out var uq) && uq))
            .Where(i => i.Fields.Count > 0).ToList();
        return new ModelTable(module, slug, fields, indexes, version)
        {
            Legacy = ModelLegacy.Parse(payload["legacy"]), Adopted = payload["adopt"] is JsonObject, Changed = FieldChange.Of(payload), Payload = payload,
        };
    }

    /// <summary>The document the model was read from.</summary>
    public JsonObject? Payload { get; init; }

    /// <summary>SCRUM-1418: the fields whose type changed, and what becomes of their values.</summary>
    public IReadOnlyDictionary<string, FieldChange> Changed { get; init; } = new Dictionary<string, FieldChange>(StringComparer.Ordinal);

    /// <summary>SCRUM-1418: the adopted table (<see cref="ModelAdoptions.Resolve"/>), with the old columns of the changed fields as they were read before; null for a model with its own table.</summary>
    public AdoptedTable? Store { get; init; }

    /// <summary>SCRUM-1418: the table and key of the target of each lookup whose type changed, where that table exists.</summary>
    public IReadOnlyDictionary<string, (string Table, string Key)> Targets { get; init; } = new Dictionary<string, (string Table, string Key)>(StringComparer.Ordinal);

    /// <summary>The bracketed table whose columns the schema makes: the model's own, or the adopted one (the child of a table-per-type pair).</summary>
    public string Table => Store is { } store ? store.Parts?.Child ?? store.Table : ModelSql.Table(Module, Slug);

    /// <summary>The bracketed key column of <see cref="Table"/>.</summary>
    public string Key => Store?.Columns["id"] ?? "[id]";

    /// <summary>The name (no brackets) of the column of a field: its slug, in an adopted table <see cref="ModelSql.OwnColumn"/>.</summary>
    public string ColumnOf(string field) => Adopted ? ModelSql.OwnColumn(field) : field;

    /// <summary>SCRUM-1270: the record type table this model takes over once (a converted module, design §4), or null.</summary>
    public ModelLegacy? Legacy { get; init; }

    /// <summary>SCRUM-1302 (A7): the model adopts a table that is not its own; SCRUM-1418: <see cref="Fields"/> then holds only the fields with a column of their own in it.</summary>
    public bool Adopted { get; init; }
}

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

/// <summary>The SQL of the model tables (SQL Server). Every name is a valid slug in brackets; anything else is refused.</summary>
public static class ModelSql
{
    /// <summary>The system columns of every model table, by slug, with their declaration (the names a model may not use for a field, <see cref="Slug.SystemColumns"/>).</summary>
    public static IReadOnlyList<(string Slug, string Type)> SystemColumns { get; } =
    [
        ("id", "int"), ("record-key", "nvarchar(100)"), ("is-active", "bit"), ("created-at", "datetime2"), ("created-by", "nvarchar(256)"), ("updated-at", "datetime2"), ("updated-by", "nvarchar(256)"), ("row-version", "timestamp"),
    ];

    /// <summary>A slug as a bracketed SQL name.</summary>
    public static string Name(string slug) => Slug.IsValid(slug) ? "[" + slug + "]" : throw new ArgumentException($"'{slug}' is not a slug.", nameof(slug));

    /// <summary>SCRUM-1418: the name of the column a field gets in a table the model adopts: <c>x-</c> and its slug, so it is never one of the old columns (names there differ by more than case).</summary>
    public static string OwnColumn(string slug) => "x-" + Slugged(slug);

    /// <summary>The table of a model: <c>[module].[model]</c>.</summary>
    public static string Table(string module, string model) => Name(module) + "." + Name(model);

    /// <summary>SCRUM-1256: what an administrator does when the login of the application may not create schemas (docs/deployment/CODE_FIRST_DATABASE.md, "Rights of the database login").</summary>
    public const string NoSchemaRight = "the database login may not create schemas; make it db_owner of this database (ALTER ROLE db_owner ADD MEMBER [login-user]) or GRANT CREATE SCHEMA TO [login-user]. The module's tables wait until then; nothing else is affected.";

    public static string EnsureSchema(string module) => $"IF SCHEMA_ID(N'{Slugged(module)}') IS NULL EXEC(N'CREATE SCHEMA {Name(module)}');";

    private static string Slugged(string slug) => Slug.IsValid(slug) ? slug : throw new ArgumentException($"'{slug}' is not a slug.", nameof(slug));

    public static string CreateTable(ModelTable t)
    {
        var x = Slugged(t.Slug);
        var sb = new StringBuilder();
        sb.Append("CREATE TABLE ").Append(Table(t.Module, t.Slug)).Append(" (")
          .Append("[id] int IDENTITY(1,1) NOT NULL CONSTRAINT [pk-").Append(x).Append("] PRIMARY KEY, ")
          .Append("[is-active] bit NOT NULL CONSTRAINT [df-").Append(x).Append("-is-active] DEFAULT (1), ")
          .Append("[created-at] datetime2 NOT NULL CONSTRAINT [df-").Append(x).Append("-created-at] DEFAULT (SYSUTCDATETIME()), [created-by] nvarchar(256) NULL, ")
          .Append("[updated-at] datetime2 NULL, [updated-by] nvarchar(256) NULL, [row-version] rowversion NOT NULL, [record-key] nvarchar(100) NULL");
        foreach (var f in t.Fields) sb.Append(", ").Append(Name(f.Slug)).Append(' ').Append(f.SqlType).Append(" NULL");
        sb.Append(");");
        foreach (var f in t.Fields.Where(f => t.Changed.ContainsKey(f.Slug))) sb.Append(' ').Append(MarkType(t.Table, t.ColumnOf(f.Slug), f.Type));
        return sb.ToString();
    }

    /// <summary>SCRUM-1303 (G-RD): the system column <c>record-key</c> on a table made before it (a moved record table has it from RecordKey).</summary>
    public static string AddRecordKey(ModelTable t) => $"ALTER TABLE {Table(t.Module, t.Slug)} ADD [record-key] nvarchar(100) NULL;";

    /// <summary>SCRUM-1303 (G-RD): a shipped row is found again by its stable key, unique where it is set (as a record type's <c>UX_..._RecordKey</c>).</summary>
    public const string RecordKeyIndex = "ux-record-key";

    public static string CreateRecordKeyIndex(ModelTable t) => $"CREATE UNIQUE INDEX [{RecordKeyIndex}] ON {Table(t.Module, t.Slug)} ([record-key]) WHERE [record-key] IS NOT NULL;";

    public static string AddColumn(ModelTable t, ModelField f)
        => $"ALTER TABLE {t.Table} ADD [{t.ColumnOf(Slugged(f.Slug))}] {f.SqlType} NULL;" + (t.Changed.ContainsKey(f.Slug) ? " " + MarkType(t.Table, t.ColumnOf(f.Slug), f.Type) : "");

    public static string WidenColumn(ModelTable t, ModelField f) => $"ALTER TABLE {t.Table} ALTER COLUMN [{t.ColumnOf(Slugged(f.Slug))}] {f.SqlType} NULL;";

    /// <summary>
    /// SCRUM-1418: the extended property that says which field type a column holds, set on the columns of changed fields only. Two types may share one SQL type (a text of 100 and a choice), and by it a
    /// change that was done is not done again, on any database, whatever the definition of the day says it came from.
    /// </summary>
    public const string TypeMark = "pems-type";

    /// <summary>Writes <see cref="TypeMark"/> on a column that has none; <paramref name="table"/> is <c>[schema].[table]</c>.</summary>
    public static string MarkType(string table, string column, string type)
    {
        var names = table[1..^1].Split("].[");
        string Literal(int part) => ModelAdoptions.Literal(names[part].Replace("]]", "]", StringComparison.Ordinal));
        return $"EXEC sys.sp_addextendedproperty N'{TypeMark}', {ModelAdoptions.Literal(type)}, N'SCHEMA', {Literal(0)}, N'TABLE', {Literal(1)}, N'COLUMN', {ModelAdoptions.Literal(column)};";
    }

    /// <summary>The marks of the columns of the table @p0.</summary>
    public const string TypeMarks = "SELECT c.name, CONVERT(nvarchar(40), p.value) FROM sys.extended_properties p INNER JOIN sys.columns c ON c.object_id = p.major_id AND c.column_id = p.minor_id "
        + "WHERE p.class = 1 AND p.name = N'" + TypeMark + "' AND p.major_id = OBJECT_ID(@p0, N'U');";

    /// <summary>The name of an index: <c>ux-</c> (unique) or <c>ix-</c> and its field slugs; a name longer than 128 is cut and ends in a short hash of the whole.</summary>
    public static string IndexName(ModelIndex index)
    {
        var name = (index.Unique ? "ux-" : "ix-") + string.Join("-", index.Fields.Select(Slugged));
        if (name.Length <= 128) return name;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(name)))[..8].ToLowerInvariant();
        return name[..119].TrimEnd('-') + "-" + hash;
    }

    public static string CreateIndex(ModelTable t, ModelIndex index)
        => $"CREATE {(index.Unique ? "UNIQUE " : "")}INDEX [{IndexName(index)}] ON {Table(t.Module, t.Slug)} ({string.Join(", ", index.Fields.Select(Name))});";

    public const string Columns = RecordSql.Columns;

    public const string IndexNames = "SELECT i.name FROM sys.indexes i WHERE i.object_id = OBJECT_ID(@p0, N'U') AND i.name IS NOT NULL;";

    /// <summary>SCRUM-1418: the SQL type of the one column of the query @p0, without running it.</summary>
    public const string ReadType = "SELECT TOP (1) system_type_name FROM sys.dm_exec_describe_first_result_set(@p0, NULL, 0) WHERE error_number IS NULL;";

    /// <summary>SCRUM-1418: a row when the column @p1 of the table @p0 takes no NULL and has no default: its type, and 1 when it is part of a foreign key or a unique index.</summary>
    public const string RequiredColumn = """
        SELECT TYPE_NAME(c.system_type_id), CASE WHEN EXISTS (SELECT 1 FROM sys.foreign_key_columns f WHERE f.parent_object_id = c.object_id AND f.parent_column_id = c.column_id)
            OR EXISTS (SELECT 1 FROM sys.index_columns k INNER JOIN sys.indexes i ON i.object_id = k.object_id AND i.index_id = k.index_id
                WHERE k.object_id = c.object_id AND k.column_id = c.column_id AND k.is_included_column = 0 AND i.is_unique = 1) THEN 1 ELSE 0 END
        FROM sys.columns c WHERE c.object_id = OBJECT_ID(@p0, N'U') AND c.name = @p1 AND c.is_nullable = 0 AND c.default_object_id = 0 AND c.is_identity = 0 AND c.is_computed = 0;
        """;

    /// <summary>SCRUM-1418: the login may not alter an adopted table: what it means and what an administrator does.</summary>
    public static string NoAlterRight(string table)
        => $"the database login may not alter {table}, so a new field has no column yet: the model works on without it, it reads empty and takes no value. GRANT ALTER ON {table} TO [login-user]; the next start adds it." + $" | کاربر پایگاه داده اجازه تغییر {table} را ندارد، پس فیلد تازه هنوز ستونی ندارد: مدل بدون آن کار می‌کند، فیلد خالی خوانده می‌شود و مقداری نمی‌گیرد. دستور GRANT ALTER ON {table} TO [login-user] را اجرا کنید؛ شروع بعدی آن را می‌افزاید.";

    /// <summary>SCRUM-1418: the indexes of the table @p0 and the columns each covers.</summary>
    public const string IndexColumns = "SELECT i.name, c.name FROM sys.indexes i INNER JOIN sys.index_columns k ON k.object_id = i.object_id AND k.index_id = i.index_id "
        + "INNER JOIN sys.columns c ON c.object_id = k.object_id AND c.column_id = k.column_id WHERE i.object_id = OBJECT_ID(@p0, N'U') AND i.name IS NOT NULL;";

    /// <summary>One row of <c>[admin].[schema-ledger]</c>, written only when the ledger table exists (it is itself made by this applier from the admin module); @p9 is the change set (SCRUM-1257) or null.</summary>
    public const string Ledger = """
        IF OBJECT_ID(N'[admin].[schema-ledger]', N'U') IS NOT NULL
        INSERT INTO [admin].[schema-ledger] ([module], [model], [version], [change], [target], [sql], [result], [error], [created-by], [change-set]) VALUES (@p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, @p9);
        """;
}

/// <summary>One planned schema change: create-schema, create-table, add-column, add-index or widen-column, with its SQL; SCRUM-1270: move-table, rename-table, rename-column and fill-choice of a converted model, and drop-empty-table (an empty model table made over a half move, only while it has no row); SCRUM-1418: drop-index, rename-column, add-default and fill-column of a changed type.</summary>
public sealed record SchemaChange(string Change, string Module, string? Model, string Target, string Sql)
{
    /// <summary>SCRUM-1418: a query run right after the change whose one text is noted with it in the ledger (the rows a conversion filled and left); null for none.</summary>
    public string? Count { get; init; }

    /// <summary>SCRUM-1418: why the change cannot be made (en | fa): it is not run and counts as failed, so a check blocks its set and a publish is refused as a whole; null when it can.</summary>
    public string? Refusal { get; init; }
}

/// <summary>SCRUM-1257: one schema change that was run: <c>applied</c> or <c>failed</c> (with the error).</summary>
public sealed record SchemaResult(SchemaChange Change, int Version, string Result, string? Error);

/// <summary>
/// SCRUM-1257: what a run of the applier planned (<see cref="Planned"/>, every change in order, also in a dry run) and did (<see cref="Done"/>, empty in a dry run); <see cref="Problems"/> are what may not
/// be done live (narrowing, a type change, a system column) and the failures.
/// </summary>
public sealed record SchemaRun(IReadOnlyList<SchemaChange> Planned, IReadOnlyList<SchemaResult> Done, IReadOnlyList<string> Problems)
{
    public bool Failed => Done.Any(d => d.Result == "failed");
}

/// <summary>What the database has of a model table: its columns (slug to declared type, in the words of <see cref="RecordSql.Declared"/>) and its index names.</summary>
public sealed record ExistingTable(IReadOnlyDictionary<string, string> Columns, IReadOnlySet<string> Indexes)
{
    /// <summary>SCRUM-1418: the field type each marked column holds (<see cref="ModelSql.TypeMark"/>); read only for a model with changed fields.</summary>
    public IReadOnlyDictionary<string, string> Types { get; init; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>SCRUM-1418: each index with a column it covers, read only for a model with changed fields.</summary>
    public IReadOnlyList<(string Index, string Column)> IndexColumns { get; init; } = [];

    /// <summary>SCRUM-1418: the SQL type a changed field reads its old column of an adopted table as (<see cref="FieldRetype.OldValues"/>).</summary>
    public IReadOnlyDictionary<string, string> OldTypes { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>SCRUM-1418: the old columns a changed field leaves that take no NULL and have no default, so a new row could not be saved without them.</summary>
    public IReadOnlyList<RequiredColumn> Required { get; init; } = [];
}

/// <summary>SCRUM-1418: an old column of an adopted table that must have a value: its table and name (bracketed), its SQL type, and whether an empty value would break a key (<see cref="Keyed"/>).</summary>
public sealed record RequiredColumn(string Field, string Table, string Column, string Declared, bool Keyed);

/// <summary>The planner: the additive changes from what the table has to what the model says, and what may not be done live. Pure.</summary>
public static class ModelSchemaPlanner
{
    public static (IReadOnlyList<SchemaChange> Changes, IReadOnlyList<string> Problems) Plan(ModelTable model, ExistingTable? existing)
    {
        if (model.Adopted && (model.Store is null || existing is null)) return ([], []);   // SCRUM-1302 (A7): the old table is never made here; its mapped columns are checked at start (ModelAdoptions.Register)
        var changes = new List<SchemaChange>();
        var problems = new List<string>();
        var where = $"model {model.Module}.{model.Slug}";
        var known = model.Fields.Select(f => f.Slug).Concat(Slug.SystemColumns).ToHashSet(StringComparer.Ordinal);
        if (model.Fields.FirstOrDefault(f => Slug.SystemColumns.Contains(f.Slug, StringComparer.Ordinal)) is { } clash)
        {
            problems.Add($"{where}: the field '{clash.Slug}' has the slug of a system column; the table is not touched.");
            return (changes, problems);
        }
        if (existing is null)
            changes.Add(new SchemaChange("create-table", model.Module, model.Slug, ModelSql.Table(model.Module, model.Slug), ModelSql.CreateTable(model)));
        else
        {
            if (!model.Adopted && !existing.Columns.ContainsKey("record-key"))   // SCRUM-1303 (G-RD): a table made before the column
                changes.Add(new SchemaChange("add-column", model.Module, model.Slug, ModelSql.Table(model.Module, model.Slug) + ".[record-key]", ModelSql.AddRecordKey(model)));
            foreach (var field in model.Fields)
            {
                if (FieldRetype.Plan(model, existing, field) is { } retype)   // SCRUM-1418
                    changes.AddRange(retype);
                else if (!existing.Columns.TryGetValue(model.ColumnOf(field.Slug), out var declared))
                    changes.Add(new SchemaChange("add-column", model.Module, model.Slug, $"{model.Table}.[{model.ColumnOf(field.Slug)}]", ModelSql.AddColumn(model, field)));
                else if (!string.Equals(declared, field.SqlType, StringComparison.OrdinalIgnoreCase))
                {
                    if (Widens(declared, field.SqlType))
                        changes.Add(new SchemaChange("widen-column", model.Module, model.Slug, $"{model.Table}.[{model.ColumnOf(field.Slug)}]", ModelSql.WidenColumn(model, field)));
                    else
                        problems.Add(InstallNote.Kept($"{where}: the column '{field.Slug}' is {declared}, the model says {field.SqlType}; narrowing or changing a type waits until storage.changed says what becomes of the values, the column is kept." + $" | {where}: ستون «{field.Slug}» از نوع {declared} است و مدل {field.SqlType} می‌گوید؛ کوچک‌کردن یا تغییر نوع تا وقتی storage.changed سرنوشت مقدارها را نگوید انجام نمی‌شود و ستون می‌ماند."));
                }
            }
        }
        if (model.Adopted) return (changes, problems);   // its indexes are the old table's
        var dropped = changes.Where(c => c.Change == "drop-index").Select(c => c.Target).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var index in model.Indexes)
        {
            if (index.Fields.FirstOrDefault(f => !known.Contains(f)) is { } unknown) { problems.Add($"{where}: the index names '{unknown}', which is not a field."); continue; }
            var target = ModelSql.Table(model.Module, model.Slug) + " " + ModelSql.IndexName(index);
            if (existing is not null && existing.Indexes.Contains(ModelSql.IndexName(index)) && !dropped.Contains(target)) continue;
            changes.Add(new SchemaChange("add-index", model.Module, model.Slug, target, ModelSql.CreateIndex(model, index)));
        }
        // SCRUM-1303 (G-RD): the unique index of record-key; a moved record table keeps its record type's UX_..._RecordKey
        if (existing is null || !existing.Indexes.Any(i => i == ModelSql.RecordKeyIndex || i.EndsWith("_RecordKey", StringComparison.OrdinalIgnoreCase)))
            changes.Add(new SchemaChange("add-index", model.Module, model.Slug, ModelSql.Table(model.Module, model.Slug) + " " + ModelSql.RecordKeyIndex, ModelSql.CreateRecordKeyIndex(model)));
        return (changes, problems);
    }

    /// <summary>
    /// SCRUM-1270: the move of the record table a model was converted from (<see cref="ModelLegacy"/>), planned when the model's table does not exist and the old table does: transfer to the module's
    /// schema, rename to the model slug, rename the system columns and the mapped field columns that exist (<paramref name="oldColumns"/>). Every name is checked and bracketed or quoted.
    /// </summary>
    /// <remarks>
    /// SCRUM-1270 (recovery): <paramref name="transferred"/> is a table already in the module's schema under its old name (a move that stopped after its transfer, before the move ran as one
    /// transaction): only the renames are planned. <paramref name="replaceEmpty"/> is a model table that exists but is empty (made over such a half move): it is dropped first, and only when it has
    /// no row (the statement refuses otherwise, so the move as a whole fails and nothing is lost). The applier runs the move in one transaction.
    /// </remarks>
    public static IReadOnlyList<SchemaChange> Move(ModelTable model, IReadOnlyCollection<string> oldColumns, bool transferred = false, bool replaceEmpty = false)
    {
        if (model.Legacy is not { } legacy) return [];
        var target = ModelSql.Table(model.Module, model.Slug);
        var moved = TransferredName(model.Module, legacy);
        var changes = new List<SchemaChange>();
        if (replaceEmpty)
            changes.Add(new("drop-empty-table", model.Module, model.Slug, target,
                $"IF EXISTS (SELECT 1 FROM {target}) THROW 50000, N'{target} has rows; the record table of {legacy.RecordType} is not moved over it.', 1; DROP TABLE {target};"));
        if (!transferred)
            changes.Add(new("move-table", model.Module, model.Slug, target, $"ALTER SCHEMA {ModelSql.Name(model.Module)} TRANSFER {RecordSql.Quoted(legacy.RecordType)};"));
        changes.Add(new("rename-table", model.Module, model.Slug, target, $"EXEC sp_rename N'{moved}', N'{model.Slug}';"));
        var has = oldColumns.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var renames = ModelLegacy.SystemColumns.Select(c => (c.Old, c.Slug)).Concat(legacy.Columns.Select(c => (Old: c.Key, Slug: c.Value)));
        foreach (var (column, slug) in renames)
        {
            if (!has.Contains(column) || (has.Contains(slug) && !string.Equals(column, slug, StringComparison.OrdinalIgnoreCase))) continue;   // Id to id is a change of case only
            changes.Add(new("rename-column", model.Module, model.Slug, target + "." + ModelSql.Name(slug), $"EXEC sp_rename N'{target}.[{column}]', N'{slug}', N'COLUMN';"));
        }
        return changes;
    }

    /// <summary>SCRUM-1270 (recovery): the name a record table has in the module's schema after its transfer and before its rename, <c>[module].[old_name]</c>.</summary>
    public static string TransferredName(string module, ModelLegacy legacy) => ModelSql.Name(module) + ".[" + RecordSql.TableName(legacy.RecordType) + "]";

    /// <summary>
    /// SCRUM-1270 (recovery): the column renames a moved table still lacks: a system or mapped column that still has its old name while the slug is missing (a rename that failed or did not run).
    /// Planned before the columns the model adds, so a field slug is never added empty next to the column that holds its data. A change of case only (Id to id) is not needed again.
    /// </summary>
    public static IReadOnlyList<SchemaChange> Resume(ModelTable model, ExistingTable existing)
    {
        if (model.Legacy is not { } legacy) return [];
        var target = ModelSql.Table(model.Module, model.Slug);
        var renames = ModelLegacy.SystemColumns.Select(c => (c.Old, c.Slug)).Concat(legacy.Columns.Select(c => (Old: c.Key, Slug: c.Value)));
        var actual = existing.Columns.Keys.ToDictionary(k => k, k => k, StringComparer.OrdinalIgnoreCase);
        return renames.Where(r => actual.ContainsKey(r.Old) && !actual.ContainsKey(r.Slug))
            .Select(r => new SchemaChange("rename-column", model.Module, model.Slug, target + "." + ModelSql.Name(r.Slug), $"EXEC sp_rename N'{target}.[{actual[r.Old]}]', N'{r.Slug}', N'COLUMN';"))
            .ToList();
    }

    /// <summary>
    /// SCRUM-1270: each choice field takes the lower-case value of the value list row its old column pointed to (rows still empty only, so it is safe to run again). With <paramref name="existing"/>,
    /// only the fills whose old column the table still has; the applier tells a fill that failed as a problem, so the next start runs it again (SCRUM-1397) and it is not lost.
    /// </summary>
    public static IReadOnlyList<SchemaChange> FillChoices(ModelTable model, ExistingTable? existing = null)
    {
        if (model.Legacy is null) return [];
        return Fills(model, existing).Select(c => FillChoice(model, c)).ToList();
    }

    /// <summary>SCRUM-1270 (recovery): the choice fills of a converted model into its choice fields; with <paramref name="existing"/>, those whose old column the table still has.</summary>
    public static IEnumerable<ModelLegacyChoice> Fills(ModelTable model, ExistingTable? existing = null)
        => (model.Legacy?.Choices ?? []).Where(c => model.Fields.Any(f => f.Slug == c.Field && f.Type == "choice") && (existing is null || existing.Columns.ContainsKey(c.Column)));

    /// <summary>SCRUM-1270: the fill of one choice field (rows still empty only); the value list code in lower case, with '_' and spaces as '-' (so a customer's code can be a choice slug).</summary>
    public static SchemaChange FillChoice(ModelTable model, ModelLegacyChoice c)
    {
        var target = ModelSql.Table(model.Module, model.Slug);
        return new SchemaChange("fill-choice", model.Module, model.Slug, target + "." + ModelSql.Name(c.Field),
            $"UPDATE t SET t.{ModelSql.Name(c.Field)} = LOWER(REPLACE(REPLACE(LTRIM(RTRIM(v.[{c.Value}])), N'_', N'-'), N' ', N'-')) FROM {target} t INNER JOIN {RecordSql.Quoted(c.RecordType)} v ON v.[Id] = t.[{c.Column}] WHERE t.{ModelSql.Name(c.Field)} IS NULL;");
    }

    /// <summary>SCRUM-1270: the distinct values a filled choice field holds (at most 100), to tell the ones that are not among its choices.</summary>
    public static string HeldChoices(ModelTable model, ModelLegacyChoice choice)
        => $"SELECT DISTINCT TOP (100) t.{ModelSql.Name(choice.Field)} FROM {ModelSql.Table(model.Module, model.Slug)} t WHERE t.{ModelSql.Name(choice.Field)} IS NOT NULL;";

    /// <summary>SCRUM-1270 (recovery): 1 when a row still waits for the fill of <paramref name="choice"/> (its old column points to a value list row, its choice is empty), else 0.</summary>
    public static string ChoicePending(ModelTable model, ModelLegacyChoice choice)
        => $"SELECT CASE WHEN EXISTS (SELECT 1 FROM {ModelSql.Table(model.Module, model.Slug)} t INNER JOIN {RecordSql.Quoted(choice.RecordType)} v ON v.[Id] = t.[{choice.Column}] WHERE t.{ModelSql.Name(choice.Field)} IS NULL) THEN 1 ELSE 0 END;";

    /// <summary>True when <paramref name="wanted"/> holds every value of <paramref name="declared"/>: a longer text, or a decimal with as many integer digits and as many decimals or more.</summary>
    public static bool Widens(string declared, string wanted)
    {
        if (TryText(declared, out var a) && TryText(wanted, out var b)) return b > a;
        if (TryDecimal(declared, out var p1, out var s1) && TryDecimal(wanted, out var p2, out var s2)) return (p2, s2) != (p1, s1) && s2 >= s1 && p2 - s2 >= p1 - s1;
        return false;
    }

    /// <summary>nvarchar(n) as n, nvarchar(max) as int.MaxValue.</summary>
    private static bool TryText(string type, out int length)
    {
        length = 0;
        if (!type.StartsWith("nvarchar(", StringComparison.OrdinalIgnoreCase) || !type.EndsWith(')')) return false;
        var inner = type[9..^1];
        if (inner.Equals("max", StringComparison.OrdinalIgnoreCase)) { length = int.MaxValue; return true; }
        return int.TryParse(inner, NumberStyles.None, CultureInfo.InvariantCulture, out length);
    }

    private static bool TryDecimal(string type, out int precision, out int scale)
    {
        precision = scale = 0;
        if (!type.StartsWith("decimal(", StringComparison.OrdinalIgnoreCase) || !type.EndsWith(')')) return false;
        var parts = type[8..^1].Split(',');
        return parts.Length == 2 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out precision) && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out scale);
    }
}

/// <summary>
/// Applies the models to the database (SQL Server only): the schema of each module that has models (or that is named), then each model's table, columns and indexes, as the planner says.
/// Runs at start and after a migrator package (<see cref="ModuleDataAppliers"/>), and when a module or a model is published (<see cref="ModelSchemaOnPublish"/>). Every change, applied or
/// failed, is written to <c>[admin].[schema-ledger]</c>; a failed statement is a problem, never a drop.
/// </summary>
public static class ModelSchemaApplier
{
    /// <summary>The admin module's own models, read from the shipped files before anything else (the bootstrap, design §3.4c, <see cref="AdminModule"/>); a test may replace it.</summary>
    public static Func<IServiceProvider, IReadOnlyList<PublishedDefinition>> Bootstrap { get; set; } = _ => AdminModule.ShippedModels();

    /// <summary>Every module with models.</summary>
    public static async Task<IReadOnlyList<string>> ApplyAsync(IServiceProvider services, CancellationToken ct = default) => (await RunCoreAsync(services, null, [], "system", null, false, ct)).Problems;

    /// <summary>One module: its schema (created even when it has no model yet, as on publishing the module) and its models.</summary>
    public static async Task<IReadOnlyList<string>> ApplyModuleAsync(IServiceProvider services, string module, string actor, CancellationToken ct = default)
    {
        if (!Slug.IsValid(module)) return [];
        return (await RunCoreAsync(services, [module], [], actor, null, false, ct)).Problems;
    }

    /// <summary>
    /// SCRUM-1257: the modules a change set touches, after its versions are published (inside its transaction): their schemas, tables, columns and indexes, every change written to the ledger with
    /// the change set. The caller fails the whole set when <see cref="SchemaRun.Failed"/>.
    /// </summary>
    public static Task<SchemaRun> ApplyModulesAsync(IServiceProvider services, IReadOnlyCollection<string> modules, string actor, int? changeSet, CancellationToken ct = default)
        => RunCoreAsync(services, modules.Where(Slug.IsValid).Distinct(StringComparer.Ordinal).ToList(), [], actor, changeSet, false, ct);

    /// <summary>
    /// SCRUM-1257 (design §3.4a, Check): the plan only, nothing is run and nothing is written: the SQL the publish of <paramref name="drafts"/> would run for <paramref name="modules"/>. A draft model
    /// stands in for the published model of the same key; a module or model that does not exist yet is planned from nothing.
    /// </summary>
    public static Task<SchemaRun> PlanAsync(IServiceProvider services, IReadOnlyCollection<string> modules, IReadOnlyList<PublishedDefinition> drafts, CancellationToken ct = default)
        => RunCoreAsync(services, modules.Where(Slug.IsValid).Distinct(StringComparer.Ordinal).ToList(), drafts, "system", null, true, ct);

    private static async Task<SchemaRun> RunCoreAsync(IServiceProvider services, IReadOnlyCollection<string>? onlyModules, IReadOnlyList<PublishedDefinition> drafts, string actor, int? changeSet,
        bool dryRun, CancellationToken ct)
    {
        var log = services.GetService<ILoggerFactory>()?.CreateLogger("ModelSchemaApplier");
        var problems = new List<string>();
        var planned = new List<SchemaChange>();
        var done = new List<SchemaResult>();
        var db = services.GetRequiredService<PEMSDbContext>();
        if (!db.Database.IsSqlServer()) { log?.LogInformation("Models: skipped, the database is not SQL Server."); return new SchemaRun(planned, done, problems); }
        if (onlyModules is { Count: 0 }) return new SchemaRun(planned, done, problems);

        // the bootstrap first: the admin module's own models from the shipped files win over a stored copy of the same key, so the ledger exists before anything else is written;
        // SCRUM-1257: a draft model (the plan of a change set) stands in for the published model of its key
        var bootstrap = Bootstrap(services);
        var draftModels = drafts.Where(d => d.Kind == SlugKinds.Model && bootstrap.All(b => b.Key != d.Key)).ToList();
        var stored = await services.GetRequiredService<IDefinitionStore>().ListPublishedAsync(SlugKinds.Model, "core", ct);
        var models = bootstrap.Concat(draftModels).Concat(stored.Where(s => bootstrap.All(b => b.Key != s.Key) && draftModels.All(d => d.Key != s.Key)))
            .Select(ModelTable.From).OfType<ModelTable>()
            .Where(m => onlyModules is null || onlyModules.Contains(m.Module))
            .GroupBy(m => m.Module, StringComparer.Ordinal)
            .OrderBy(g => g.Key == Slug.AdminModule ? 0 : 1).ThenBy(g => g.Key, StringComparer.Ordinal)
            .ToList();
        var modules = models.Select(g => g.Key).ToList();
        if (onlyModules is not null) modules.AddRange(onlyModules.Where(m => !modules.Contains(m)).OrderBy(m => m, StringComparer.Ordinal));
        var ledger = new List<SchemaResult>();
        int applied = 0;
        bool? canCreateSchema = null;   // SCRUM-1256: asked once, only when a schema is missing
        foreach (var module in modules)
        {
            var schema = new SchemaChange("create-schema", module, null, ModelSql.Name(module), ModelSql.EnsureSchema(module));
            var exists = Convert.ToInt32(await RecordDb.ScalarAsync(db, "SELECT CASE WHEN SCHEMA_ID(@p0) IS NULL THEN 0 ELSE 1 END;", [module], ct), CultureInfo.InvariantCulture) == 1;
            if (!exists)
            {
                canCreateSchema ??= await CanCreateSchemaAsync(db, ct);
                if (canCreateSchema == false)
                {
                    problems.Add($"create-schema {ModelSql.Name(module)}: {ModelSql.NoSchemaRight}");
                    continue;
                }
                planned.Add(schema);
                if (!dryRun && !await RunAsync(db, schema, 0, ledger, problems, ct)) continue;
                if (!dryRun) applied++;
            }
            foreach (var read in models.FirstOrDefault(g => g.Key == module) ?? Enumerable.Empty<ModelTable>())
            {
                if (read.Adopted && read.Fields.Count == 0) continue;   // SCRUM-1302 (A7): no table of its own; SCRUM-1418: and no column of its own in the old one
                var model = read;
                ExistingTable? existing;
                try
                {
                    model = await PlacedAsync(services, db, read, ct);
                    if (model.Adopted && model.Store is null && services.GetService<EntityCatalog>() is not null)
                    {
                        problems.Add($"model {model.Module}.{model.Slug}: its table or an old column it names is not found, so its new fields have no column." + $" | مدل {model.Module}.{model.Slug}: جدول یا ستون پیشینی که نام می‌برد پیدا نشد، پس فیلدهای تازه‌اش ستونی ندارند.");
                        continue;
                    }
                    existing = exists || model.Adopted ? await ReadAsync(db, model, ct) : null;
                }
                catch (DbException ex) { problems.Add($"model {model.Module}.{model.Slug}: {ex.Message}"); continue; }
                // SCRUM-1270: a converted model takes over its record table once, with every row, instead of a new empty table: at start, after a migrator package and when a change set publishes
                // the model (the release step); a plan (dry run) lists the move and leaves the columns the model adds for after it. Recovery: the move runs as one transaction (all or nothing);
                // a move that stopped halfway before that (the table transferred but not renamed, an empty model table made over it, a column not renamed, a choice not filled) is finished
                if (model.Legacy is { } legacy)
                {
                    var where = $"model {model.Module}.{model.Slug}";
                    LegacySource? source;
                    try { source = await LegacySourceAsync(db, model, legacy, existing is not null, ct); }
                    catch (DbException ex) { problems.Add($"{where}: {ex.Message}"); continue; }
                    if (source is { Blocked: true }) { problems.Add($"{where}: both its table and the record table of {legacy.RecordType} have rows; the record table is not moved over it, merge them by hand."); source = null; }
                    if (source is not null)
                    {
                        var move = ModelSchemaPlanner.Move(model, source.Columns, source.Transferred, replaceEmpty: existing is not null);
                        planned.AddRange(move);
                        if (dryRun) { planned.AddRange(ModelSchemaPlanner.FillChoices(model)); continue; }
                        var (ok, count) = await RunAllAsync(db, move, model.Version, ledger, problems, ct);
                        applied += count;
                        if (!ok) { problems.Add($"{where}: the table of {legacy.RecordType} was not moved (the move was rolled back as a whole); the model's table waits, the move runs again at the next start."); continue; }
                        try { existing = await ReadAsync(db, model, ct); }
                        catch (DbException ex) { problems.Add($"{where}: {ex.Message}"); continue; }
                        if (existing is null) { problems.Add($"{where}: the moved table of {legacy.RecordType} is not found; the model's table waits."); continue; }
                    }
                    if (existing is not null && ModelSchemaPlanner.Resume(model, existing) is { Count: > 0 } resume)
                    {
                        planned.AddRange(resume);
                        if (!dryRun)
                        {
                            var (ok, count) = await RunAllAsync(db, resume, model.Version, ledger, problems, ct);
                            applied += count;
                            // the slugs are not added empty next to the columns that hold their data
                            if (!ok) { problems.Add($"{where}: the columns of the moved table were not renamed; the columns the model adds wait for the next start."); continue; }
                            try { existing = await ReadAsync(db, model, ct); }
                            catch (DbException ex) { problems.Add($"{where}: {ex.Message}"); continue; }
                        }
                    }
                }
                var (changes, refused) = ModelSchemaPlanner.Plan(model, existing);
                problems.AddRange(refused);
                // SCRUM-1418: without the right to alter the old table a new field waits and the model works on without it; a type change is refused with its publish
                if (model.Adopted && changes.Count > 0 && !await MayAlterAsync(db, model.Table, ct))
                {
                    if (changes.All(c => c.Change == "add-column" && c.Refusal is null)) { problems.Add($"model {model.Module}.{model.Slug}: {ModelSql.NoAlterRight(model.Table)}"); continue; }
                    changes = [changes[0] with { Refusal = ModelSql.NoAlterRight(model.Table) }];
                }
                planned.AddRange(changes);
                if (!dryRun && changes.Any(c => c.Change == "rename-column" || c.Change == "fill-column" || c.Change == "add-default" || c.Refusal is not null))   // SCRUM-1418: a type change is done whole or not at all
                    applied += (await RunAllAsync(db, changes, model.Version, ledger, problems, ct)).Applied;
                else if (!dryRun)
                    foreach (var change in changes)
                        if (await RunAsync(db, change, model.Version, ledger, problems, ct)) applied++;
                        else if (change.Change == "create-table") break;
                // SCRUM-1270 (recovery): a choice fill runs while a row waits for it, not only right after the move, so a fill that failed is done at the next start
                if (existing is not null)
                    foreach (var choice in ModelSchemaPlanner.Fills(model, existing))
                    {
                        var fill = ModelSchemaPlanner.FillChoice(model, choice);
                        bool pending;
                        try { pending = await ChoicePendingAsync(db, model, choice, existing, ct); }
                        catch (DbException ex) { problems.Add($"{fill.Change} {fill.Target}: {ex.Message}"); continue; }
                        if (!pending) continue;
                        planned.Add(fill);
                        if (!dryRun && await RunAsync(db, fill, model.Version, ledger, problems, ct)) applied++;
                    }
                // SCRUM-1270: a value a customer added to the value list is kept in the rows (the engine keeps a choice a row holds); it is reported until it is one of the field's choices
                if (existing is not null && !dryRun)
                    foreach (var choice in ModelSchemaPlanner.Fills(model, existing))
                    {
                        List<string> held;
                        try { held = (await RecordDb.RowsAsync(db, ModelSchemaPlanner.HeldChoices(model, choice), [], ["value"], ct)).Select(r => Convert.ToString(r["value"], CultureInfo.InvariantCulture) ?? "").ToList(); }
                        catch (DbException) { continue; }   // the choice column is not there yet: the next start tells
                        var choices = model.Fields.First(f => f.Slug == choice.Field).Choices;
                        if (held.Where(v => v.Length > 0 && !choices.Contains(v, StringComparer.Ordinal)).ToList() is { Count: > 0 } extra)
                            problems.Add($"model {model.Module}.{model.Slug}: the field '{choice.Field}' holds values that are not among its choices: {string.Join(", ", extra)} (rows of the value list {choice.RecordType}, whose titles stay in {RecordSql.Quoted(choice.RecordType)}). The rows keep them; add them as choices of the model in the model designer.");
                    }
            }
            done.AddRange(ledger);
            if (!dryRun) await WriteLedgerAsync(db, ledger, actor, changeSet, problems, ct);   // per module: the admin module's ledger table exists after its own first pass
        }
        if (applied > 0) log?.LogInformation("Models: {Modules} modules, {Changes} schema changes applied.", modules.Count, applied);
        if (!dryRun) foreach (var p in problems) log?.LogError("Model schema problem: {Problem}", p);
        return new SchemaRun(planned, done, problems);
    }

    /// <summary>SCRUM-1256: whether the login of the application may create a schema in this database (HAS_PERMS_BY_NAME; db_owner, or CREATE SCHEMA granted). An unknown answer counts as yes, so the statement itself reports its error.</summary>
    private static async Task<bool> CanCreateSchemaAsync(PEMSDbContext db, CancellationToken ct)
    {
        try { return Convert.ToInt32(await RecordDb.ScalarAsync(db, "SELECT ISNULL(HAS_PERMS_BY_NAME(NULL, N'DATABASE', N'CREATE SCHEMA'), 1);", [], ct), CultureInfo.InvariantCulture) == 1; }
        catch (DbException) { return true; }
    }

    /// <summary>SCRUM-1418: whether the login may alter the table; an unknown answer counts as yes, as <see cref="CanCreateSchemaAsync"/>.</summary>
    internal static async Task<bool> MayAlterAsync(PEMSDbContext db, string table, CancellationToken ct)
    {
        try { return Convert.ToInt32(await RecordDb.ScalarAsync(db, "SELECT ISNULL(HAS_PERMS_BY_NAME(@p0, N'OBJECT', N'ALTER'), 1);", [table], ct), CultureInfo.InvariantCulture) == 1; }
        catch (DbException) { return true; }
    }

    /// <summary>
    /// SCRUM-1418: the model with what only the database context knows: the adopted table its own columns stand in (with the old columns of the changed fields as they were read), and the tables the
    /// changed lookups point to. An adoption that is refused has no <see cref="ModelTable.Store"/>, so nothing is planned (its registration says why).
    /// </summary>
    internal static async Task<ModelTable> PlacedAsync(IServiceProvider services, PEMSDbContext db, ModelTable model, CancellationToken ct)
    {
        if (model.Adopted && services.GetService<EntityCatalog>() is { } catalog && model.Payload is { } payload)
        {
            var type = ModelRecords.Parse(model.Module, model.Slug, payload);
            model = model with { Store = ModelAdoptions.Resolve(type with { Adopt = type.Adopt?.Earlier ?? type.Adopt }, catalog, db.Model, new HashSet<string>()).Table };
        }
        var targets = new Dictionary<string, (string Table, string Key)>(StringComparer.Ordinal);
        foreach (var field in model.Fields.Where(f => f.Type == "lookup" && f.Target is not null && model.Changed.GetValueOrDefault(f.Slug) is { Convert: true }))
        {
            var adopted = ModelAdoptions.TableOf(field.Target);
            (string Table, string Key)? target = RecordEntityLookups.EntityName(field.Target) is { } entity ? RecordWhere.EntityKeyTable(entity) is { } e ? (e.Table, e.Key) : null
                : RecordSql.IsModelKey(field.Target, out _, out _) ? (RecordSql.Quoted(field.Target!), adopted?.Columns["id"] ?? "[id]") : null;
            if (target is { } to && await ExistsAsync(db, to.Table, ct)) targets[field.Slug] = to;
        }
        return targets.Count == 0 ? model : model with { Targets = targets };
    }

    /// <summary>Whether the table, or the view of a table-per-type model, is in the database.</summary>
    private static async Task<bool> ExistsAsync(PEMSDbContext db, string table, CancellationToken ct)
        => await RecordDb.ScalarAsync(db, "SELECT OBJECT_ID(@p0);", [table], ct) is not null;

    private static async Task<bool> RunAsync(PEMSDbContext db, SchemaChange change, int version, List<SchemaResult> ledger, List<string> problems, CancellationToken ct)
    {
        if (change.Refusal is { } refusal)
        {
            ledger.Add(new SchemaResult(change, version, "failed", refusal));
            problems.Add($"{change.Change} {change.Target}: {refusal}");
            return false;
        }
        try
        {
            // SCRUM-1418: the values of a large table take longer than a page may
            await RecordDb.RunAsync(db, change.Sql, [], c => { c.CommandTimeout = Math.Max(c.CommandTimeout, 600); return c.ExecuteNonQueryAsync(ct); }, ct);
            if (change.Count is { } count && (await RecordDb.RowsAsync(db, count, [], ["rows", "converted", "left"], ct)) is [var row])
                change = change with { Sql = $"{change.Sql} -- rows: {row["rows"]}, converted: {row["converted"]}, not converted: {row["left"]}" };
            ledger.Add(new SchemaResult(change, version, "applied", null));
            return true;
        }
        catch (DbException ex)
        {
            ledger.Add(new SchemaResult(change, version, "failed", ex.Message));
            problems.Add($"{change.Change} {change.Target}: {ex.Message}");
            return false;
        }
    }

    /// <summary>SCRUM-1257: writes the ledger rows of changes that were rolled back with their change set (the transaction took the ledger rows with it), so a failed publish stays on record.</summary>
    public static async Task WriteFailedAsync(IServiceProvider services, IReadOnlyList<SchemaResult> results, string actor, int? changeSet, CancellationToken ct = default)
    {
        var db = services.GetRequiredService<PEMSDbContext>();
        if (results.Count == 0 || !db.Database.IsSqlServer()) return;
        var ledger = results.Select(r => r with { Result = "failed", Error = r.Error ?? "rolled back with its change set" }).ToList();
        await WriteLedgerAsync(db, ledger, actor, changeSet, [], ct);
    }

    /// <summary>
    /// SCRUM-1270: the record table a model takes over: its columns and whether it is already in the module's schema under its old name (a half move); null when there is none to take (never
    /// there, already moved, or, when the model's table exists, empty). <see cref="LegacySource.Blocked"/>: the model's table exists and both have rows, so nothing is moved.
    /// </summary>
    private sealed record LegacySource(IReadOnlyCollection<string> Columns, bool Transferred, bool Blocked = false);

    private static async Task<LegacySource?> LegacySourceAsync(PEMSDbContext db, ModelTable model, ModelLegacy legacy, bool targetExists, CancellationToken ct)
    {
        var transferred = ModelSchemaPlanner.TransferredName(model.Module, legacy);
        var columns = await ColumnsOfAsync(db, transferred, ct);
        var table = transferred;
        if (columns.Count == 0) { table = RecordSql.Quoted(legacy.RecordType); columns = await ColumnsOfAsync(db, table, ct); }
        if (columns.Count == 0) return null;
        var source = new LegacySource(columns, table == transferred);
        if (!targetExists) return source;
        // the model's table exists too: an empty one made over a half move gives way to the old rows; an empty old table (made again by the record schema) is left alone
        if (!await HasRowsAsync(db, table, ct)) return null;
        return await HasRowsAsync(db, ModelSql.Table(model.Module, model.Slug), ct) ? source with { Blocked = true } : source;
    }

    /// <summary>The columns of a table (a bracketed two-part name built from checked keys); empty when the table does not exist.</summary>
    private static async Task<List<string>> ColumnsOfAsync(PEMSDbContext db, string table, CancellationToken ct)
    {
        if (Convert.ToInt32(await RecordDb.ScalarAsync(db, RecordSql.TableExists.Replace("@table", "@p0"), [table], ct), CultureInfo.InvariantCulture) == 0) return [];
        return (await RecordDb.RowsAsync(db, ModelSql.Columns.Replace("@table", "@p0"), [table], ["name", "type", "max", "precision", "scale"], ct)).Select(r => (string)r["name"]!).ToList();
    }

    private static async Task<bool> HasRowsAsync(PEMSDbContext db, string table, CancellationToken ct)
        => Convert.ToInt32(await RecordDb.ScalarAsync(db, $"SELECT CASE WHEN EXISTS (SELECT 1 FROM {table}) THEN 1 ELSE 0 END;", [], ct), CultureInfo.InvariantCulture) == 1;

    /// <summary>SCRUM-1270 (recovery): whether a row still waits for a choice fill; never when the value list's table is gone; always when the choice column is not there yet (a plan, or just added).</summary>
    private static async Task<bool> ChoicePendingAsync(PEMSDbContext db, ModelTable model, ModelLegacyChoice choice, ExistingTable existing, CancellationToken ct)
    {
        if (Convert.ToInt32(await RecordDb.ScalarAsync(db, RecordSql.TableExists.Replace("@table", "@p0"), [RecordSql.Quoted(choice.RecordType)], ct), CultureInfo.InvariantCulture) == 0) return false;
        if (!existing.Columns.ContainsKey(choice.Field)) return true;
        return Convert.ToInt32(await RecordDb.ScalarAsync(db, ModelSchemaPlanner.ChoicePending(model, choice), [], ct), CultureInfo.InvariantCulture) == 1;
    }

    /// <summary>
    /// SCRUM-1270 (recovery): runs <paramref name="changes"/> as one: in a transaction of its own, or in the running one (a change set's, which fails as a whole). On a failure nothing of them stays:
    /// the ones that ran are rolled back and written to the ledger as failed. Returns whether all ran and how many were applied.
    /// </summary>
    private static async Task<(bool Ok, int Applied)> RunAllAsync(PEMSDbContext db, IReadOnlyList<SchemaChange> changes, int version, List<SchemaResult> ledger, List<string> problems, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is not null)
            return await RunAllBodyAsync(db, changes, version, ledger, problems, ownsTransaction: false, ct);

        return await db.Database.CreateExecutionStrategy().ExecuteAsync(
            () => RunAllBodyAsync(db, changes, version, ledger, problems, ownsTransaction: true, ct));
    }

    private static async Task<(bool Ok, int Applied)> RunAllBodyAsync(PEMSDbContext db, IReadOnlyList<SchemaChange> changes, int version, List<SchemaResult> ledger, List<string> problems, bool ownsTransaction, CancellationToken ct)
    {
        var results = new List<SchemaResult>();
        var ok = true;
        await using (var own = ownsTransaction ? await db.Database.BeginTransactionAsync(ct) : null)
        {
            foreach (var change in changes)
                if (!await RunAsync(db, change, version, results, problems, ct)) { ok = false; break; }
            if (own is not null)
            {
                try
                {
                    if (ok) await own.CommitAsync(ct);
                    else await own.RollbackAsync(ct);
                }
                catch (Exception ex) when (ex is DbException or InvalidOperationException)
                {
                    if (ok) problems.Add($"model schema: the move could not be committed: {ex.Message}");
                    ok = false;   // a failed rollback: the server has already rolled the transaction back
                }
            }
        }
        if (!ok) results = results.Select(r => r.Result == "applied" ? r with { Result = "failed", Error = "rolled back: another step of the same move failed" } : r).ToList();
        ledger.AddRange(results);
        return (ok, ok ? results.Count : 0);
    }

    internal static async Task<ExistingTable?> ReadAsync(PEMSDbContext db, ModelTable model, CancellationToken ct)
    {
        var name = model.Table;
        if (Convert.ToInt32(await RecordDb.ScalarAsync(db, RecordSql.TableExists.Replace("@table", "@p0"), [name], ct), CultureInfo.InvariantCulture) == 0) return null;
        var columns = await RecordDb.RowsAsync(db, ModelSql.Columns.Replace("@table", "@p0"), [name], ["name", "type", "max", "precision", "scale"], ct);
        var declared = columns.ToDictionary(c => (string)c["name"]!, c => RecordSql.Declared((string)c["type"]!, Convert.ToInt32(c["max"], CultureInfo.InvariantCulture), Convert.ToInt32(c["precision"], CultureInfo.InvariantCulture), Convert.ToInt32(c["scale"], CultureInfo.InvariantCulture)), StringComparer.OrdinalIgnoreCase);
        var indexes = (await RecordDb.RowsAsync(db, ModelSql.IndexNames, [name], ["name"], ct)).Select(r => (string)r["name"]!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var existing = new ExistingTable(declared, indexes);
        if (model.Changed.Count == 0) return existing;
        // SCRUM-1418: what a type change asks besides; no model without one pays for it
        async Task<List<Dictionary<string, object?>>> Rows(string sql, IReadOnlyList<object?> of, params string[] names) => await RecordDb.RowsAsync(db, sql, of, names, ct);
        var oldTypes = new Dictionary<string, string>(StringComparer.Ordinal);
        var required = new List<RequiredColumn>();
        foreach (var field in model.Fields.Where(f => model.Store is not null && model.Changed.GetValueOrDefault(f.Slug)?.Column is not null))
        {
            if ((await RecordDb.ScalarAsync(db, ModelSql.ReadType, [$"SELECT o.[value] FROM ({FieldRetype.OldValues(model.Store!, field.Slug)}) o"], ct)) is string read) oldTypes[field.Slug] = read;
            var payload = model.Payload!["adopt"] as JsonObject;
            if (payload?["write"] is not JsonValue w || !w.TryGetValue<bool>(out var write) || !write) continue;   // the engine adds no rows there
            foreach (var (table, column) in OldColumns(model.Store!, field.Slug))
                foreach (var row in await Rows(ModelSql.RequiredColumn, [table, column[1..^1].Replace("]]", "]", StringComparison.Ordinal)], "type", "keyed"))
                    required.Add(new(field.Slug, table, column, (string)row["type"]!, Convert.ToInt32(row["keyed"], CultureInfo.InvariantCulture) == 1));
        }
        return existing with
        {
            Types = (await Rows(ModelSql.TypeMarks, [name], "name", "type")).ToDictionary(r => (string)r["name"]!, r => (string)r["type"]!, StringComparer.OrdinalIgnoreCase),
            IndexColumns = (await Rows(ModelSql.IndexColumns, [name], "index", "column")).Select(r => ((string)r["index"]!, (string)r["column"]!)).ToList(),
            OldTypes = oldTypes, Required = required,
        };
    }

    /// <summary>SCRUM-1418: the plain columns of the record's own row (its table with it) an old mapping writes; none for a side row or a link list.</summary>
    private static IEnumerable<(string Table, string Column)> OldColumns(AdoptedTable store, string field)
    {
        if (store.Children.ContainsKey(field) || store.Links.ContainsKey(field)) return [];
        string?[] columns = store.References.TryGetValue(field, out var reference) ? [reference.Id, reference.Type]
            : [store.Values.TryGetValue(field, out var stored) ? stored.Column : store.Columns[field]];
        return columns.OfType<string>().Select(c => (store.Parts is not { } parts ? store.Table : store.BaseColumns.Contains(c) ? parts.Base : parts.Child, c));
    }

    private static async Task WriteLedgerAsync(PEMSDbContext db, List<SchemaResult> ledger, string actor, int? changeSet, List<string> problems, CancellationToken ct)
    {
        foreach (var (change, version, result, error) in ledger)
        {
            try { await RecordDb.ExecuteAsync(db, ModelSql.Ledger, [change.Module, change.Model, version == 0 ? null : version, change.Change, change.Target, change.Sql, result, error, actor, changeSet], ct); }
            catch (DbException ex) { problems.Add($"schema ledger: {ex.Message}"); break; }
        }
        ledger.Clear();
    }
}

/// <summary>When a module or a model is published, its module's schema and tables are applied at once (additive only; problems are logged, kept in the ledger and returned).</summary>
public sealed class ModelSchemaOnPublish(IServiceProvider services) : IDefinitionPublished
{
    public async Task<IReadOnlyList<string>> PublishedAsync(string kind, string key, string appKey, string actor, CancellationToken ct = default)
    {
        if (appKey != "core") return [];
        if (DefinitionPublishScope.Current is not null) return [];   // SCRUM-1257: a change set applies the schema of every module it touches once, after all its versions, and fails as a whole
        string module;
        if (kind == SlugKinds.Module && Slug.TryParseKey(kind, key, out var m, out _, out _)) module = m;
        else if (kind == SlugKinds.Model && Slug.TryParseKey(kind, key, out var mm, out _, out _)) module = mm;
        else return [];
        return await ModelSchemaApplier.ApplyModuleAsync(services, module, actor, ct);
    }
}
