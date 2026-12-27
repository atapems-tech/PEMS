using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// Conversion of an existing customer database: the record type a model was converted from. Its table is moved to <c>[module].[model]</c> once, with every
/// row, when the model's table does not exist yet: the system columns take their slugs, the <see cref="Columns"/> (old field name to field slug) are renamed,
/// and each <see cref="Choices"/> fills a choice field from the row of a value list the old column pointed to. A column the model does not name stays.
/// </summary>
public sealed record ModelLegacy(string RecordType, IReadOnlyDictionary<string, string> Columns, IReadOnlyList<ModelLegacyChoice> Choices)
{
    /// <summary>The system columns of a record table and the slug each takes in the model table.</summary>
    public static IReadOnlyList<(string Old, string Slug)> SystemColumns { get; } =
    [
        ("Id", "id"), ("RecordKey", "record-key"), ("IsActive", "is-active"), ("CreatedAtUtc", "created-at"), ("CreatedBy", "created-by"),
            ("UpdatedAtUtc", "updated-at"), ("UpdatedBy", "updated-by"),
        ("RowVersion", "row-version"),
    ];

    /// <summary>The old table of a record type, <c>[mod].[key_with_underscores]</c>.</summary>
    public static string Table(string recordType) => $"[mod].[{TableName(recordType)}]";

    public static string TableName(string recordType) => RecordSql.TypeKey.IsMatch(recordType) && recordType.Length <= 100 ? recordType.Replace('-', '_')
        : throw new ArgumentException($"'{recordType}' is not a record type key.", nameof(recordType));

    private static bool IsSystem(string name) => SystemColumns.Any(c => string.Equals(c.Old, name, StringComparison.OrdinalIgnoreCase));

    private static readonly CatalogInputs LegacyProperties = CatalogInputs.Of("model.legacy");
    private static readonly CatalogInputs ViewProperties = CatalogInputs.Of("model.legacy.view");

    /// <summary>The shape of an old grid's views key and of an old grid column key.</summary>
    public static readonly System.Text.RegularExpressions.Regex ViewsKey = new("^[A-Za-z0-9][A-Za-z0-9._-]{0,99}$"),
        GridKey = new("^[A-Za-z_][A-Za-z0-9_]{0,99}$");

    /// <summary>The saved views of the old lists of the record type (their views keys), which move to the model's list; see
    /// <see cref="ModelLegacyViews"/>.</summary>
    public IReadOnlyList<ModelLegacyView> Views { get; init; } = [];
    private static readonly CatalogInputs ChoiceProperties = CatalogInputs.Of("model.legacy.choice");

    /// <summary>The <c>legacy</c> of a model payload; null when it has none or it is not well formed (the model kind reports why,
    /// <see cref="Validate"/>).</summary>
    public static ModelLegacy? Parse(JsonNode? node)
    {
        if (node is not JsonObject o || Str(o["recordType"]) is not { } recordType || !RecordSql.TypeKey.IsMatch(recordType)) return null;
        var columns = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (old, slug) in o["columns"] as JsonObject ?? [])
            if (RecordSql.FieldName.IsMatch(old) && Str(slug) is { } s && Slug.IsValid(s)) columns[old] = s;
        var choices = Objects(o["choices"])
            .Select(c => new ModelLegacyChoice(Str(c["column"]) ?? "", Str(c["field"]) ?? "", Str(c["recordType"]) ?? "", Str(c["value"]) ?? ""))
            .Where(c => RecordSql.FieldName.IsMatch(c.Column) && Slug.IsValid(c.Field) && RecordSql.TypeKey.IsMatch(c.RecordType)
                && RecordSql.FieldName.IsMatch(c.Value)).ToList();
        var views = Objects(o["views"]).Select(v =>
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (old, slug) in v["columns"] as JsonObject ?? [])
                if (GridKey.IsMatch(old) && Str(slug) is { } s && Slug.IsValid(s)) map[old] = s;
            return new ModelLegacyView(Str(v["key"]) ?? "", map);
        }).Where(v => ViewsKey.IsMatch(v.Key)).ToList();
        return new ModelLegacy(recordType, columns, choices) { Views = views };
    }

    /// <summary>The check of <c>legacy</c> in a model: the record type, old column names to field slugs of the model, and choice fills into choice
    /// fields.</summary>
    public static void Validate(JsonNode? node, IReadOnlyDictionary<string, string?> fieldTypes, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonObject o) { errors.WrongType("/legacy", "legacy is an object { recordType, columns, choices }."); return; }
        KindChecks.UnknownProperties(o, "/legacy", LegacyProperties, errors);
        if (Str(o["recordType"]) is not { } rt || !RecordSql.TypeKey.IsMatch(rt))
            errors.Required("/legacy/recordType", "recordType is the key of the record type the model was converted from.");
        if (o["columns"] is { } cols)
        {
            if (cols is not JsonObject map) errors.WrongType("/legacy/columns", "columns maps an old field name to a field slug of the model.");
            else
            {
                var targets = new HashSet<string>(StringComparer.Ordinal);
                foreach (var (old, slug) in map)
                {
                    var at = "/legacy/columns/" + old;
                    if (!RecordSql.FieldName.IsMatch(old) || IsSystem(old))
                        errors.InvalidName(at, $"'{old}' is not a field name of a record type (system columns are renamed by themselves).");
                    if (Str(slug) is not { } s || !fieldTypes.ContainsKey(s)) errors.UnknownField(at, "A column is renamed to a field slug of the model.");
                    else if (!targets.Add(s)) errors.Duplicate(at, $"Two columns are renamed to '{s}'.");
                }
            }
        }
        if (o["views"] is { } vs)
        {
            if (vs is not JsonArray views) errors.WrongType("/legacy/views", "views is a list of { key, columns }.");
            else foreach (var (v, at) in errors.EachObject(views, "/legacy/views", "A view move is { key, columns }."))
            {
                KindChecks.UnknownProperties(v, at, ViewProperties, errors);
                if (Str(v["key"]) is not { } key || !ViewsKey.IsMatch(key)) errors.Required(at + "/key", "key is the views key of the old list.");
                if (v["columns"] is null) continue;
                if (v["columns"] is not JsonObject map)
                    { errors.WrongType(at + "/columns", "columns maps an old grid column key to a field slug of the model."); continue; }
                foreach (var (old, slug) in map)
                    if (!GridKey.IsMatch(old) || Str(slug) is not { } s || !fieldTypes.ContainsKey(s))
                        errors.UnknownField(at + "/columns/" + old, "A grid column key is mapped to a field slug of the model.");
            }
        }
        if (o["choices"] is { } ch)
        {
            if (ch is not JsonArray list) { errors.WrongType("/legacy/choices", "choices is a list."); return; }
            foreach (var (c, at) in errors.EachObject(list, "/legacy/choices", "A choice fill is { column, field, recordType, value }."))
            {
                KindChecks.UnknownProperties(c, at, ChoiceProperties, errors);
                if (Str(c["column"]) is not { } col || !RecordSql.FieldName.IsMatch(col))
                    errors.Required(at + "/column", "column is the old field that held the id of a value list row.");
                if (Str(c["field"]) is not { } f || !fieldTypes.TryGetValue(f, out var type) || type != "choice")
                    errors.UnknownField(at + "/field", "field is a choice field of the model.");
                if (Str(c["recordType"]) is not { } source || !RecordSql.TypeKey.IsMatch(source))
                    errors.Required(at + "/recordType", "recordType is the record type of the value list.");
                if (Str(c["value"]) is not { } v || !RecordSql.FieldName.IsMatch(v))
                    errors.Required(at + "/value", "value is the field of the value list row whose text, in lower case, is the choice slug.");
            }
        }
    }
}

/// <summary>The saved views of an old list (<see cref="Key"/>, its views key) and its grid column keys that are not old field names (a label column) to field
/// slugs.</summary>
public sealed record ModelLegacyView(string Key, IReadOnlyDictionary<string, string> Columns);

/// <summary>A choice field filled from a value list: the old <see cref="Column"/> held the id of a row of <see cref="RecordType"/>, whose <see cref="Value"/>
/// in lower case is the choice slug.</summary>
public sealed record ModelLegacyChoice(string Column, string Field, string RecordType, string Value);
