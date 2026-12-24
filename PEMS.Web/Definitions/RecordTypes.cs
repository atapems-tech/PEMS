using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-34 (#10) and SCRUM-38 (#14), ADR-0001 and ADR-0017: the records of a module are a definition. A record type is a real table mod.{key} (the key with '-' as '_') with the system columns and one
// column per field. The table is created and extended (additive only) at start by RecordSchemaApplier; rows are read by the record providers (record, record-options, record-aggregate) and written by the
// record handlers (record.create, record.update, record.delete, record.toggle). No entity class, DbSet, EF migration or catalog line is written for a module: what differs between modules is data.

/// <summary>One field of a record type: a column of its table.</summary>
public sealed record RecordField(string Name, string Type, int? MaxLength, bool Multiline, int Precision, int Scale, bool Required, bool Unique, string? Target, string? List, string? Workflow,
    JsonNode? Default, decimal? Min, decimal? Max)
{
    /// <summary>The CLR type a posted value is converted to (the same conversion as the entity handlers).</summary>
    public System.Type ClrType => Type switch
    {
        "number" or "lookup" => typeof(int?),
        "decimal" => typeof(decimal?),
        "date" or "datetime" => typeof(DateTime?),
        "bool" => typeof(bool?),
        _ => typeof(string),
    };

    public bool IsText => ClrType == typeof(string);

    /// <summary>SCRUM-35: an expression (ADR-0015, root <c>values</c>: the record's fields) the engine works out on every create and update; a posted value is replaced.</summary>
    public string? Compute { get; init; }

    /// <summary>SCRUM-1027: the settings record type a computed field reads as <c>settings.x</c> (its newest active row); null = the expression reads values only.</summary>
    public string? ComputeSettings { get; init; }

    /// <summary>SCRUM-35: the number pattern of a text field (<c>RSK-{jyyyy}-{seq:4}</c>) the engine fills on create when the value is empty; see <see cref="RecordNumbering"/>.</summary>
    public string? Numbering { get; init; }

    /// <summary>SCRUM-1130: <c>"numberingWhen": [ { "when": { "letter-type": "Incoming" }, "numbering": "..." } ]</c>: the pattern of the first case whose fields hold the given values (<c>"*"</c>: any value) takes the place of <see cref="Numbering"/>.</summary>
    public IReadOnlyList<(IReadOnlyDictionary<string, string> When, string Numbering)>? NumberingCases { get; init; }

    /// <summary>The pattern of this field for <paramref name="row"/>.</summary>
    public string? NumberingOf(IReadOnlyDictionary<string, object?> row)
    {
        foreach (var (when, pattern) in NumberingCases ?? [])
            if (when.All(w => EntityJson.Show(RecordValues.Shown(row.GetValueOrDefault(w.Key))) is var held && (w.Value == "*" ? held.Trim().Length > 0 : string.Equals(held, w.Value, StringComparison.OrdinalIgnoreCase)))) return pattern;
        return Numbering;
    }

    /// <summary>SCRUM-1250 (review finding 11): the other fields whose values a numbered field counts within (<c>numberingScope</c>): the <c>{seq:N}</c> number is the next one among the rows with the same values there (<c>C-001</c> for each document), not among the whole table. Null: the whole prefix.</summary>
    public IReadOnlyList<string>? NumberingScope { get; init; }

    /// <summary>SCRUM-1250 (ERP round 1): the admin numbering scheme (a named document type, with the row's project and discipline) that numbers the field on create (<c>numberingScheme</c>); see <see cref="RecordNumberScheme"/>.</summary>
    public NumberScheme? Scheme { get; init; }

    /// <summary>SCRUM-35: the total of child records this field keeps (null = an ordinary field); the engine writes it, see <see cref="RecordRollups"/>.</summary>
    public RecordRollup? Rollup { get; init; }

    /// <summary>SCRUM-1233: a hint for the derived grid of the record type: the field is in the grid's search list (false = not searched).</summary>
    public bool Searchable { get; init; }

    /// <summary>SCRUM-1233: a hint for the derived grid of the record type: the grid's default sort, "asc" or "desc" (null = not the default sort; at most one field has it).</summary>
    public string? Sortable { get; init; }

    /// <summary>The SQL Server column type; every field column allows null (a column added later has no value in the old rows; required is the handlers' rule).</summary>
    public string SqlType => RecordSql.SqlTypeOf(Type, MaxLength, Multiline, Precision, Scale);

    /// <summary>SCRUM-1258: the choices of a choice field of a model, kept in the model itself (design §3.1: the model owns its list of choices); null for a record type, whose choice field names a value list.</summary>
    public IReadOnlyList<RecordChoice>? Choices { get; init; }

    /// <summary>
    /// SCRUM-1263 (design §3.1a: the model owns who may read or write a field): the roles that may read the field (null = everyone who may read the record). A reader without one gets no value
    /// for it: the grids, the detail, the export and the API read it as empty, and it cannot be filtered, sorted or searched by.
    /// </summary>
    public IReadOnlyCollection<string>? ReadRoles { get; init; }

    /// <summary>SCRUM-1263: the roles that may write the field (null = everyone who may write the record). A write that changes it without one is refused; writing also needs reading.</summary>
    public IReadOnlyCollection<string>? WriteRoles { get; init; }

    /// <summary>
    /// SCRUM-1302 (E1-A8): a cascading lookup of a model: field slug of the target model to field slug of this model (null = not filtered). The row the lookup points to must hold the
    /// record's own values in those fields; <see cref="ModelRecords.Parse(string, string, JsonObject)"/> turns it into a save rule (<see cref="ModelRecords.FilterRule"/>).
    /// </summary>
    public IReadOnlyDictionary<string, string>? Filter { get; init; }

    /// <summary>
    /// SCRUM-1302 (E1-A9 part a): the property of the platform entity a model lookup points to (<c>"target": "entity:Order"</c>) that labels its rows in the lists, the detail and the options
    /// (<c>Title</c>); null for a lookup to a model or a record type (a record type names the label in its data source).
    /// </summary>
    public string? TargetLabel { get; init; }

    /// <summary>SCRUM-1250 (E6b): a model's lookup to a platform entity whose <see cref="TargetLabel"/> and choices are read with the model's read right (<c>"labelWith": "model"</c>, <see cref="ModelLabelWith"/>).</summary>
    public bool LabelByModel { get; init; }

    /// <summary>
    /// SCRUM-1302 (E1-A1, "parent exists and is active"): a model lookup with <c>"requireActive": true</c> must point to a row that exists and is active when its value is set or changed
    /// (<see cref="RecordWrites.LookupProblem"/>); a value left as it is keeps a parent deactivated later. Record types do not have it.
    /// </summary>
    public bool RequireActive { get; init; }
    /// <summary>SCRUM-1250 (wave 2): <c>"mustExist": { "where": { "IsActive": true }, "message": { "fa": "...", "en": "..." } }</c> on a lookup to an entity: the row a new or changed value
    /// points to must exist and hold the where values, else the save is refused with the message (<see cref="RecordWrites.EntityLookupProblemAsync"/>). A value left as it is is kept.</summary>
    public System.Text.Json.Nodes.JsonObject? MustExist { get; init; }

    /// <summary>SCRUM-1302 (A8): the targets of a polymorphic reference (models m.x and platform entities entity:Name; <see cref="ModelReferences"/>); null for every other field.</summary>
    public IReadOnlyList<string>? Targets { get; init; }

    /// <summary>SCRUM-1302 (A11): the most levels of a <c>tree</c> lookup (its parent field; <see cref="RecordTrees"/>); null for every other field.</summary>
    public int? TreeDepth { get; init; }

    /// <summary>SCRUM-1302 (A13, E2 IB7): the format of a text field; <c>html</c> (<see cref="RecordHtml.Format"/>) is rich text, cleaned on every write (<see cref="RecordHtml.Clean(PEMS.Application.Interfaces.IRichTextSanitizerService, string?)"/>).</summary>
    public string? Format { get; init; }

    /// <summary>SCRUM-1302 (A13, E2 IB7): a rich-text field whose editor may embed pictures (the derived form's <c>uploadUrl</c>).</summary>
    public bool Images { get; init; }

    /// <summary>SCRUM-1302 (A13, E2 IB4): the upload profile of a file field (<see cref="RecordFiles.DefaultProfile"/> when it names none) and its own size limit in MB (null: the setting's).</summary>
    public string? Profile { get; init; }

    /// <inheritdoc cref="Profile"/>
    public int? MaxFileMb { get; init; }

    /// <summary>SCRUM-1302 (A13, E2 IB3): the rank of a decimal field (<see cref="RecordRanks"/>): a new row, or one moved to another scope, goes last in its scope.</summary>
    public RankSpec? Rank { get; init; }

    /// <summary>SCRUM-1250 (wave 2, P6): the Persian twin a model's text field names (<c>"twin": "name-fa"</c>, <see cref="RecordType.Twin"/>); null when it names none.</summary>
    public string? TwinField { get; init; }

    /// <summary>SCRUM-1250 (wave 2, P16): the steps a posted text goes through before its size is checked (<see cref="FieldNormalize"/>); null = stored as posted.</summary>
    public IReadOnlyList<NormalizeStep>? Normalize { get; init; }

    /// <summary>SCRUM-1250 (wave 2, P16): <c>rich-text</c> = the text is cleaned by the rich-text sanitizer on every write; null = not cleaned.</summary>
    public string? Sanitize { get; init; }

    /// <summary>SCRUM-1250 (wave 2, P15): the key of the codec that stores another form of the edited text (<see cref="IFieldCodec"/>); null = none.</summary>
    public string? Codec { get; init; }

    /// <summary>SCRUM-1250 (wave 2, P13): a number outside <c>min</c> and <c>max</c> is stored as the nearest limit, not refused.</summary>
    public bool ClampToRange { get; init; }

    /// <summary>SCRUM-1385: a posted value that does not fit the field (a word that is no choice, a number outside its limits) is stored as the default of the field, not refused.</summary>
    public bool DefaultForInvalid { get; init; }

    /// <summary>SCRUM-1250 (wave 2, P13): the scope fields of a <c>default: { next }</c> (the next order number among the rows with the same scope values); null = no such default.</summary>
    public IReadOnlyList<string>? NextScope { get; init; }

    public bool CanRead(IReadOnlyCollection<string> roles) => ReadRoles is null || ReadRoles.Any(r => roles.Contains(r, StringComparer.OrdinalIgnoreCase));

    public bool CanWrite(IReadOnlyCollection<string> roles) => CanRead(roles) && (WriteRoles is null || WriteRoles.Any(r => roles.Contains(r, StringComparer.OrdinalIgnoreCase)));
}

/// <summary>SCRUM-1258: one choice of a model's choice field: its slug (the stored value) and its title in both languages.</summary>
public sealed record RecordChoice(string Slug, string? En, string? Fa)
{
    /// <summary>The title in the reader's language, the other language when it is missing, else the slug.</summary>
    public string Title(string? culture) => (culture is not null && culture.StartsWith("fa", StringComparison.OrdinalIgnoreCase) ? Fa ?? En : En ?? Fa) ?? Slug;
}

/// <summary>A record type as the engines use it: its key, table, fields, title field and who may read and write it.</summary>
public sealed record RecordType(string Key, IReadOnlyList<RecordField> Fields, string? TitleField, string? ReadPermission, string? CreatePermission, string? EditPermission, string? DeletePermission,
    IReadOnlyCollection<string>? ReadRoles, IReadOnlyCollection<string>? WriteRoles)
{
    public string Table => RecordSql.TableName(Key);

    /// <summary>SCRUM-1005: the row access rules (null = the table-wide read and write roles only); see <see cref="RecordRowAccess"/>.</summary>
    public IReadOnlyList<RowAccessRule>? RowAccess { get; init; }

    /// <summary>SCRUM-1032: a role that no row access rule names sees every row ("default": "all"); false = it sees none.</summary>
    public bool RowAccessDefaultAll { get; init; }

    /// <summary>SCRUM-1310: the grant of the row access (null = none); see <see cref="RecordRowAccess"/>.</summary>
    public RowAccessGrant? RowGrant { get; init; }

    /// <summary>SCRUM-1310: the grant bound to one user (<see cref="RecordRowAccess.BindAsync"/>); null on the shared type, which then sees no granted row.</summary>
    public RowAccessGranted? RowGranted { get; init; }

    /// <summary>SCRUM-1324 (G-RA): the permission rules and entity memberships of the row access bound to one reader (<see cref="RecordRowAccess.BindRulesAsync"/>); null on the shared type, whose permission rules and entity memberships then let nothing through.</summary>
    public RowAccessBound? RowBound { get; init; }

    /// <summary>SCRUM-1250 (wave 2, P19): the named row gates and conditions of a model (null = none); see <see cref="RecordGates"/>.</summary>
    public RecordGateSet? Gates { get; init; }

    /// <summary>SCRUM-1250 (ERP round 1): what each phase of a record lets a user do with its parts (null = none); see <see cref="RecordPhaseAccess"/>.</summary>
    public RecordPhaseAccess? PhaseAccess { get; init; }

    /// <summary>SCRUM-1007: the save rules over values, settings and counts (null = none); see <see cref="RecordRules"/>.</summary>
    public IReadOnlyList<RecordRule>? Rules { get; init; }

    /// <summary>SCRUM-1014: how the rows are found by the global search (null = not searched); see <see cref="RecordSearch"/>.</summary>
    public RecordSearchSpec? Search { get; init; }

    /// <summary>SCRUM-1130: the platform table whose rows this model follows (null = none); see <see cref="RecordFollows"/>.</summary>
    public RecordFollow? Follows { get; init; }

    /// <summary>SCRUM-1210: the daily reminders of the rows (null = none); see <see cref="RecordReminders"/>.</summary>
    public IReadOnlyList<RecordReminder>? Reminders { get; init; }

    /// <summary>SCRUM-1250 (wave 2f): the entry a written row leaves in the knowledge base (null = none); see <see cref="RecordIndex"/>.</summary>
    public RecordIndexSpec? Index { get; init; }

    /// <summary>SCRUM-1233: the address of the list page of the record type (a path of this site, e.g. <c>/p/km-category-list</c>); null = <c>/p/{key}</c>.</summary>
    public string? ListPage { get; init; }

    /// <summary>SCRUM-1250 (T3): the page a model names as its detail page (<c>detailPage</c>, a path of this site with <c>{id}</c>, e.g. <c>/p/x-details?id={id}</c>); null = <c>/m/x/{id}</c>.</summary>
    public string? DetailPage { get; init; }

    /// <summary>SCRUM-1250 (T3): the address of one record: the model's detail page with its id, else null (the caller's own address).</summary>
    public string? DetailOf(int id) => DetailPage?.Replace(ModelAddresses.IdSlot, id.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);

    /// <summary>SCRUM-1233: unique rules of the record type, the shape of an action's <c>unique</c> (<c>{ fields, message, ignoreEmpty, where }</c>); every record write checks them, after the field-level unique.</summary>
    public IReadOnlyList<JsonObject>? UniqueRules { get; init; }

    /// <summary>SCRUM-1233: defaults of the record type (field to value: a literal, "$now", "$utcnow" or "$user") for what a create leaves empty, after the action's own defaults and before the field defaults.</summary>
    public JsonObject? Defaults { get; init; }

    /// <summary>
    /// SCRUM-1258 (design §3.4d): the module slug when this is a model of the redesign, read and written by the same engine: its key is the slug address <c>m.x</c>, its table <c>[m].[x]</c>, its columns
    /// the field slugs and the system columns the slugs <c>id</c>, <c>is-active</c>, <c>created-at</c>, <c>created-by</c>, <c>updated-at</c>, <c>updated-by</c>. Null for a record type of schema <c>mod</c>.
    /// </summary>
    public string? Module { get; init; }

    /// <summary>SCRUM-1250 (E6): the verbs of a model any signed-in user may use without a permission (<see cref="ModelOpenAccess"/>); empty for a record type and most models.</summary>
    public IReadOnlySet<string> Everyone { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>SCRUM-1302 (A7): the dbo table of a platform entity a model adopts (<see cref="ModelAdoption"/>); null for a model with a table of its own and for a record type.</summary>
    public ModelAdoption? Adopt { get; init; }

    /// <summary>SCRUM-1383: the title of the model; null for a record type.</summary>
    public TranslatableText? Title { get; init; }

    /// <summary>SCRUM-1302 (A12): a singleton settings model (<see cref="ModelSingletons"/>): one active row.</summary>
    public bool Singleton { get; init; }

    /// <summary>SCRUM-1302 (SCRUM-1292): a model the engine keeps (<see cref="ModelSystemTables"/>): users only read it.</summary>
    public bool System { get; init; }

    /// <summary>SCRUM-1258: a model of the redesign (see <see cref="Module"/>).</summary>
    public bool IsModel => Module is not null;

    public RecordField? Field(string? name) => name is null ? null : Fields.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.Ordinal));

    /// <summary>SCRUM-1263: the fields a user with <paramref name="roles"/> may not read (empty when no field names read roles).</summary>
    public IReadOnlySet<string> HiddenFrom(IReadOnlyCollection<string> roles)
        => Fields.Where(f => !f.CanRead(roles)).Select(f => f.Name).ToHashSet(StringComparer.Ordinal);

    /// <summary>SCRUM-1003 (bilingual rule): the Persian twin of a text field: the text field <c>{name}Fa</c> next to the text field <c>{name}</c> (English). The record engines show the twin to a
    /// Persian reader when it is not empty; a shipped row that fills one fills both.</summary>
    public RecordField? Twin(string? name)
        // SCRUM-1250 (wave 2, P6): a model's text field names its twin (a slug never ends with "Fa"); a record type keeps the {name}Fa rule
        => Field(name) is { Type: "text", TwinField: { } named } ? (Field(named) is { Type: "text" } namedTwin ? namedTwin : null)
        : name is null || name.EndsWith("Fa", StringComparison.Ordinal) || Field(name) is not { Type: "text" } || Field(name + "Fa") is not { Type: "text" } twin ? null : twin;

    /// <summary>A name a definition may read: a field or a system column (by its camel-case name; SCRUM-1258: by its slug for a model).</summary>
    public bool Readable(string? name) => name is not null && (Field(name) is not null || (IsModel ? RecordSql.ModelSystemColumns.Contains(name, StringComparer.Ordinal) : RecordSql.SystemColumns.ContainsKey(name)));
}

/// <summary>The <c>record-type</c> definition kind (ADR-0017): <c>{ "titleField": "name", "fields": [ { "name": "code", "type": "text", "maxLength": 30, "required": true, "unique": true, "title": { "fa", "en" } } ],
/// "permissions": { "read", "create", "edit", "delete" }, "roles": { "read": [], "write": [] } }</c>.</summary>
public sealed class RecordTypeKind : IDefinitionKind
{
    public const int MaxFields = 200;
    public static readonly IReadOnlySet<string> FieldTypes = new HashSet<string>(StringComparer.Ordinal) { "text", "number", "decimal", "date", "datetime", "bool", "choice", "lookup", "user", "file", "status" };
    private static readonly CatalogInputs FieldProperties = CatalogInputs.Of("record-type.field");

    public string Key => "record-type";

    public IReadOnlyList<DefinitionFieldError> Validate(string payloadJson, DefinitionLimits limits)
    {
        var errors = new List<DefinitionFieldError>();
        if (JsonNode.Parse(payloadJson) is not JsonObject root) return [new("", "wrong-type", "Def_Err_Type", "A record type is an object.")];
        foreach (var p in root)
            if (!CatalogInputs.Of("record-type").Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a record type."));
        if (root["fields"] is not JsonArray fields || fields.Count == 0) { errors.Add(new("/fields", "required", "Def_Err_Required", "A record type has at least one field.")); return errors; }
        if (fields.Count > MaxFields) errors.Add(new("/fields", "too-many", "Def_Err_Range", $"A record type has at most {MaxFields} fields."));
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var model = Parse("record", root);
        for (var i = 0; i < fields.Count; i++)
        {
            var at = $"/fields/{i}";
            if (fields[i] is not JsonObject f) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A field is an object.")); continue; }
            foreach (var p in f) if (!FieldProperties.Contains(p.Key)) errors.Add(new($"{at}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a field."));
            var name = EntityJson.Str(f["name"]);
            if (name is null || !RecordSql.FieldName.IsMatch(name)) errors.Add(new($"{at}/name", "invalid-name", "Def_Err_Key", "A field name starts with a small letter and has letters and digits only (at most 64)."));
            else if (RecordSql.IsReserved(name)) errors.Add(new($"{at}/name", "reserved", "Def_Err_Key", $"'{name}' is a system column of every record type."));
            else if (!names.Add(name)) errors.Add(new($"{at}/name", "duplicate", "Def_Err_Duplicate", $"The field '{name}' is declared twice (names are compared without case)."));
            var type = EntityJson.Str(f["type"]);
            if (type is null || !FieldTypes.Contains(type)) { errors.Add(new($"{at}/type", "unknown-type", "Def_Err_Type", $"type is one of: {string.Join(", ", FieldTypes)}.")); continue; }
            DataSourceDefinitionKind.CheckLabel(f["title"], $"{at}/title", errors);
            if (f["maxLength"] is { } ml && (type != "text" || !(ml is JsonValue mv && mv.TryGetValue<int>(out var n) && n is >= 1 and <= 4000))) errors.Add(new($"{at}/maxLength", "range", "Def_Err_Range", "maxLength is a whole number from 1 to 4000, for a text field."));
            if (f["multiline"] is { } mlFlag && (type != "text" || !Bool(mlFlag).HasValue)) errors.Add(new($"{at}/multiline", "wrong-type", "Def_Err_Type", "multiline is true or false, for a text field."));
            if (f["precision"] is not null || f["scale"] is not null)
            {
                var precision = Int(f["precision"]) ?? 18; var scale = Int(f["scale"]) ?? 2;
                if (type != "decimal" || precision is < 1 or > 38 || scale < 0 || scale > precision) errors.Add(new($"{at}/precision", "range", "Def_Err_Range", "precision (1 to 38) and scale (0 to precision) are for a decimal field."));
            }
            if (f["required"] is { } req && !Bool(req).HasValue) errors.Add(new($"{at}/required", "wrong-type", "Def_Err_Type", "required is true or false."));
            ValidateUniqueField(f, at, errors);   // SCRUM-1284: shared with the model kind
            // SCRUM-1006: or a platform entity of the catalog, "entity:Department"
            // SCRUM-1302 (G-LK): or a model (m.x), read by the same engine through the registry
            if (type == "lookup" && (EntityJson.Str(f["target"]) is not { } target || !(RecordSql.IsTypeKey(target) || RecordEntityLookups.EntityTarget.IsMatch(target)))) errors.Add(new($"{at}/target", "required", "Def_Err_Required", "A lookup field names the record type or model (module.model) it points to, or entity:{Name} for a platform entity (target)."));
            if (type != "lookup" && f["target"] is not null) errors.Add(new($"{at}/target", "wrong-type", "Def_Err_Type", "target is for a lookup field."));
            if (type == "choice" && (EntityJson.Str(f["list"]) is not { } list || list.Length is 0 or > 80)) errors.Add(new($"{at}/list", "required", "Def_Err_Required", "A choice field names its value list (list)."));
            if (type != "choice" && f["list"] is not null) errors.Add(new($"{at}/list", "wrong-type", "Def_Err_Type", "list is for a choice field."));
            if (f["workflow"] is not null && (type != "status" || EntityJson.Str(f["workflow"]) is null)) errors.Add(new($"{at}/workflow", "wrong-type", "Def_Err_Type", "workflow is the key of a workflow, for a status field."));
            // SCRUM-35: a computed field (an expression over values) and a numbered text field
            if (f["compute"] is { } compute)
            {
                if (type is "lookup" or "file" or "status" or "user") errors.Add(new($"{at}/compute", "wrong-type", "Def_Err_Type", "compute is for a text, number, decimal, date, datetime, bool or choice field."));
                else if (EntityJson.Str(compute) is not { } source || !ExpressionCompiler.TryCompile(source, out _, out _, RecordComputed.Roots)) errors.Add(new($"{at}/compute", "invalid-expression", "Def_Err_Type", $"compute is an expression over values and settings: {(EntityJson.Str(compute) is null ? "a text" : "it does not compile")}."));
                else if (source.Contains("settings.", StringComparison.Ordinal) && f["settings"] is null) errors.Add(new($"{at}/settings", "required", "Def_Err_Required", "The computed field reads settings, so it names the settings record type (settings)."));
            }
            // SCRUM-1027: the settings record type of a computed field
            if (f["settings"] is { } fieldSettings && (f["compute"] is null || EntityJson.Str(fieldSettings) is not { } settingsKey || !RecordSql.TypeKey.IsMatch(settingsKey)))
                errors.Add(new($"{at}/settings", "wrong-type", "Def_Err_Type", "settings is the key of the settings record type, for a computed field."));
            ValidateNumbering(f, type, at, "compute", errors);   // SCRUM-1284: shared with the model kind
            RecordRollups.Validate(f, type, at, errors);   // SCRUM-35
            foreach (var bound in new[] { "min", "max" })
                if (f[bound] is { } b && (type is not ("number" or "decimal") || !(b is JsonValue bv && bv.TryGetValue<decimal>(out _)))) errors.Add(new($"{at}/{bound}", "wrong-type", "Def_Err_Type", $"{bound} is a number, for a number or decimal field."));
            if (f["default"] is { } d && name is not null && model.Field(name) is { } parsed && d is JsonValue dv && dv.GetValueKind() != JsonValueKind.Null
                && (EntityJson.Str(d) is not ("$now" or "$utcnow" or "$user")) && EntityJson.Convert(parsed.ClrType, d) is EntityJson.NotConvertible)
                errors.Add(new($"{at}/default", "wrong-type", "Def_Err_Type", "The default does not fit the type of the field."));
            if (f["searchable"] is { } sr && !Bool(sr).HasValue) errors.Add(new($"{at}/searchable", "wrong-type", "Def_Err_Type", "searchable is true or false."));   // SCRUM-1233
            if (f["sortable"] is { } so && EntityJson.Str(so) is not ("asc" or "desc")) errors.Add(new($"{at}/sortable", "wrong-type", "Def_Err_Type", "sortable is \"asc\" or \"desc\": the default sort of the grid."));
        }
        if (fields.OfType<JsonObject>().Count(f => f["sortable"] is not null) > 1) errors.Add(new("/fields", "duplicate", "Def_Err_Duplicate", "At most one field has sortable (the default sort of the grid)."));   // SCRUM-1233
        ValidateWriteRules(root, model, errors);   // SCRUM-1233
        // SCRUM-1003 (bilingual rule): a Persian text field {x}Fa has its English text field {x}, so every user-visible text of a record exists in fa and en
        for (var i = 0; i < fields.Count; i++)
            if (fields[i] is JsonObject tw && EntityJson.Str(tw["name"]) is { Length: > 2 } twinName && twinName.EndsWith("Fa", StringComparison.Ordinal) && EntityJson.Str(tw["type"]) == "text"
                && !fields.OfType<JsonObject>().Any(o => EntityJson.Str(o["name"]) == twinName[..^2] && EntityJson.Str(o["type"]) == "text"))
                errors.Add(new($"/fields/{i}/name", "missing-translation", "Def_Err_Translation", $"'{twinName}' is the Persian twin of the text field '{twinName[..^2]}', which is missing."));
        RecordRowAccess.Validate(root["rowAccess"], model, errors);   // SCRUM-1005
        RecordRules.Validate(root["rules"], model, errors);   // SCRUM-1007
        RecordSearch.Validate(root["search"], model, errors);   // SCRUM-1014
        RecordReminders.Validate(root["reminders"], model, errors);   // SCRUM-1210
        if (root["titleField"] is { } tf && (EntityJson.Str(tf) is not { } title || !names.Contains(title))) errors.Add(new("/titleField", "unknown-field", "Def_Err_UnknownField", "titleField is one of the fields."));
        if (root["permissions"] is { } perms)
        {
            if (perms is not JsonObject po) errors.Add(new("/permissions", "wrong-type", "Def_Err_Type", "permissions is an object { read, create, edit, delete }."));
            else foreach (var p in po)
                if (!CatalogInputs.Of("record-type.permissions").Contains(p.Key) || EntityJson.Str(p.Value) is not { } perm || !RecordSql.Permission.IsMatch(perm))
                    errors.Add(new($"/permissions/{p.Key}", "wrong-permission", "Def_Err_Type", "read, create, edit and delete each name a permission Module.Action."));
        }
        if (root["roles"] is { } roles)
        {
            if (roles is not JsonObject ro) errors.Add(new("/roles", "wrong-type", "Def_Err_Type", "roles is an object { read: [], write: [] }."));
            else foreach (var r in ro)
                if (!CatalogInputs.Of("record-type.roles").Contains(r.Key) || r.Value is not JsonArray list || list.Any(x => string.IsNullOrWhiteSpace(EntityJson.Str(x))))
                    errors.Add(new($"/roles/{r.Key}", "wrong-type", "Def_Err_Type", "roles.read and roles.write are lists of role names."));
        }
        return errors;
    }

    public IReadOnlyList<DefinitionRef> References(string payloadJson)
    {
        if (JsonNode.Parse(payloadJson) is not JsonObject root || root["fields"] is not JsonArray fields) return [];
        var refs = new List<DefinitionRef>();
        foreach (var f in fields.OfType<JsonObject>())
        {
            if (EntityJson.Str(f["target"]) is { } target && RecordEntityLookups.EntityName(target) is null) refs.Add(new(RecordSql.IsModelKey(target, out _, out _) ? SlugKinds.Model : "record-type", target, "lookup"));   // SCRUM-1302 (G-LK): a model target
            if (EntityJson.Str(f["workflow"]) is { } workflow) refs.Add(new("workflow", workflow, "status"));
            if (EntityJson.Str(f["list"]) is { } list) refs.Add(new("reference-data", list, "choice"));
        }
        return refs.Distinct().ToList();
    }

    /// <summary>The record type of a valid payload.</summary>
    public static RecordType Parse(string key, string payloadJson) => Parse(key, JsonNode.Parse(payloadJson) as JsonObject ?? []);

    private static RecordType Parse(string key, JsonObject root)
    {
        var fields = (root["fields"] as JsonArray ?? []).OfType<JsonObject>().Where(f => EntityJson.Str(f["name"]) is not null && EntityJson.Str(f["type"]) is not null).Select(f => new RecordField(
            EntityJson.Str(f["name"])!, EntityJson.Str(f["type"])!, Int(f["maxLength"]), Bool(f["multiline"]) ?? false, Int(f["precision"]) ?? 18, Int(f["scale"]) ?? 2,
            Bool(f["required"]) ?? false, Bool(f["unique"]) ?? false, EntityJson.Str(f["target"]), EntityJson.Str(f["list"]), EntityJson.Str(f["workflow"]), f["default"]?.DeepClone(),
            Dec(f["min"]), Dec(f["max"])) { Compute = EntityJson.Str(f["compute"]), ComputeSettings = EntityJson.Str(f["settings"]), Numbering = EntityJson.Str(f["numbering"]), Rollup = RecordRollups.Parse(f["rollup"]),
            Searchable = Bool(f["searchable"]) ?? false, Sortable = EntityJson.Str(f["sortable"]) }).ToList();
        var perms = root["permissions"] as JsonObject;
        var roles = root["roles"] as JsonObject;
        IReadOnlyCollection<string>? Roles(string k) => roles?[k] is JsonArray a ? a.Select(EntityJson.Str).OfType<string>().ToList() : null;
        return new RecordType(key, fields, EntityJson.Str(root["titleField"]), EntityJson.Str(perms?["read"]), EntityJson.Str(perms?["create"]), EntityJson.Str(perms?["edit"]), EntityJson.Str(perms?["delete"]), Roles("read"), Roles("write"))
            { RowAccess = RecordRowAccess.Parse(root["rowAccess"]), RowAccessDefaultAll = RecordRowAccess.DefaultAll(root["rowAccess"]), RowGrant = RecordRowAccess.ParseGrant(root["rowAccess"]), Rules = RecordRules.Parse(root["rules"]), Search = RecordSearch.Parse(root["search"], EntityJson.Str(root["titleField"])),
              Reminders = RecordReminders.Parse(root["reminders"]),
              ListPage = EntityJson.Str(root["listPage"]), UniqueRules = ParseUnique(root["unique"]), Defaults = root["defaults"]?.DeepClone() as JsonObject };   // SCRUM-1233
    }

    /// <summary>SCRUM-1233: listPage is a path of this site; unique and defaults have the shape of an action's and name fields of the record type.</summary>
    private static void ValidateWriteRules(JsonObject root, RecordType model, List<DefinitionFieldError> errors)
    {
        if (root["listPage"] is { } lp && (EntityJson.Str(lp) is not { } path || !path.StartsWith('/') || path.StartsWith("//"))) errors.Add(new("/listPage", "invalid-redirect", "Def_Err_Redirect", "listPage is a path of this site."));
        void Known(IEnumerable<string> names, string at) { foreach (var n in names) if (RecordFields.Of(model, n) is null) errors.Add(new(at, "unknown-field", "Def_Err_UnknownField", $"'{n}' is not a field of the record type.")); }
        if (root["defaults"] is { } d)
        {
            if (d is not JsonObject defaults) errors.Add(new("/defaults", "wrong-type", "Def_Err_Type", "defaults is an object: field to value."));
            else Known(defaults.Select(x => x.Key), "/defaults");
        }
        ValidateUnique(root["unique"], model, errors);
    }

    /// <summary>
    /// SCRUM-1233: the unique rules of a record type, <c>[ { fields, message, ignoreEmpty, where } ]</c>, each over fields (system columns included) of <paramref name="type"/>. SCRUM-1284: the model
    /// kind checks its root <c>unique</c> with the same rule, and a message names a model or a record type, in en and fa.
    /// </summary>
    internal static void ValidateUnique(JsonNode? node, RecordType type, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        var (en, fa) = type.IsModel ? ("model", "مدل") : ("record type", "نوع رکورد");
        if (node is not JsonArray unique) { errors.Add(new("/unique", "wrong-type", "Def_Err_Type", Both("unique is a list of rules.", "unique فهرستی از قاعده‌هاست."))); return; }
        for (var i = 0; i < unique.Count; i++)
        {
            if (unique[i] is not JsonObject rule || EntityJson.Names(rule["fields"]).Count == 0)
            {
                errors.Add(new($"/unique/{i}", "wrong-type", "Def_Err_Type", Both("A unique rule is { fields, message, ignoreEmpty, where }, with one field or more.", "قاعده‌ی یکتایی { fields, message, ignoreEmpty, where } است، با یک فیلد یا بیشتر.")));
                continue;
            }
            foreach (var n in EntityJson.Names(rule["fields"]))
                if (RecordFields.Of(type, n) is null) errors.Add(new($"/unique/{i}/fields", "unknown-field", "Def_Err_UnknownField", Both($"'{n}' is not a field of the {en}.", $"«{n}» فیلدی از این {fa} نیست.")));
            if (rule["where"] is { } w && w is not JsonObject) errors.Add(new($"/unique/{i}/where", "wrong-type", "Def_Err_Type", Both("where is an object: field to value.", "where یک شیء است: فیلد به مقدار.")));
            if (rule["message"] is { } msg) RefusalTexts.Check(msg, $"/unique/{i}/message", ["values"], errors);
            if (rule["ignoreEmpty"] is { } ie && !Bool(ie).HasValue) errors.Add(new($"/unique/{i}/ignoreEmpty", "wrong-type", "Def_Err_Type", Both("ignoreEmpty is true or false.", "ignoreEmpty درست یا نادرست است.")));
            // SCRUM-1250 (wave 2, P22): (A, B) is the same pair as (B, A)
            if (rule["symmetric"] is { } sym && (!Bool(sym).HasValue || EntityJson.Names(rule["fields"]).Count != 2))
                errors.Add(new($"/unique/{i}/symmetric", "wrong-fields", "Def_Err_Type", Both("symmetric is true or false, on a rule of exactly two fields.", "symmetric درست یا نادرست است، روی قاعده‌ای با دقیقاً دو فیلد.")));
        }
    }

    /// <summary>SCRUM-1284: a field's own <c>unique</c> (one field, empty values not compared) is true or false; the record type and the model kind check it alike.</summary>
    internal static void ValidateUniqueField(JsonObject field, string at, List<DefinitionFieldError> errors)
    {
        if (field["unique"] is { } u && !Bool(u).HasValue) errors.Add(new($"{at}/unique", "wrong-type", "Def_Err_Type", Both("unique is true or false.", "unique درست یا نادرست است.")));
    }

    /// <summary>The unique rules as the engine reads them (<see cref="RecordType.UniqueRules"/>): every rule object, copied. SCRUM-1284: a model's root <c>unique</c> too.</summary>
    internal static IReadOnlyList<JsonObject>? ParseUnique(JsonNode? node) => (node as JsonArray)?.OfType<JsonObject>().Select(r => (JsonObject)r.DeepClone()).ToList();

    /// <summary>
    /// SCRUM-35: a numbered field is a text field with a <see cref="RecordNumbering.Pattern"/>, and is not also worked out by an expression (<paramref name="computedBy"/>: a record type's
    /// <c>compute</c>, a model's <c>formula</c>). SCRUM-1284: shared with the model kind.
    /// </summary>
    internal static void ValidateNumbering(JsonObject field, string? type, string at, string computedBy, List<DefinitionFieldError> errors, bool tokens = false)
    {
        if (field["numbering"] is not { } numbering) return;
        // SCRUM-1250 (wave 2, P11): a model's pattern may also be a composed one (NumberTokens: {counter:..}, {tail:..}, {code:..}, {field:x:int}), checked against the fields by the model kind
        if (type != "text" || EntityJson.Str(numbering) is not { } pattern || !((tokens ? RecordNumbering.ModelPattern : RecordNumbering.Pattern).IsMatch(pattern) || tokens && RecordNumbers.IsComposed(pattern)))
            errors.Add(new($"{at}/numbering", "invalid-pattern", "Def_Err_Pattern", Both("numbering is for a text field: fixed letters, digits and - / . _ with {yyyy} {jyyyy} {mm} {jmm}, ending with {seq:N} (N 1 to 9).", "numbering برای فیلد متنی است: حرف، رقم و - / . _ ثابت با {yyyy} {jyyyy} {mm} {jmm}، و در پایان {seq:N} (N از 1 تا 9).")));
        else if (field[computedBy] is not null) errors.Add(new($"{at}/numbering", "overlap", "Def_Err_Overlap", Both("A field is computed or numbered, not both.", "یک فیلد یا محاسبه می‌شود یا شماره می‌گیرد، نه هر دو.")));
    }

    /// <summary>SCRUM-1284: a definition message in en and then fa (every user-visible text is in both).</summary>
    private static string Both(string en, string fa) => en + " | " + fa;

    private static bool? Bool(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
    private static int? Int(JsonNode? n) => n is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;
    private static decimal? Dec(JsonNode? n) => n is JsonValue v && v.TryGetValue<decimal>(out var d) ? d : null;
}

/// <summary>
/// SCRUM-35: computed fields of a record type: expressions (ADR-0015) over <c>values</c>, the record's fields as the deny rules see them (dates as ISO text, numbers), and (SCRUM-1027)
/// <c>settings</c>, the newest active row of the settings record type the field names (<c>"settings": "x-settings"</c>); while that row is missing the field is left empty.
/// </summary>
public static class RecordComputed
{
    public static readonly IReadOnlyCollection<string> Roots = ["values", "settings"];

    /// <summary>Works out the computed fields of <paramref name="type"/> in declaration order (a later one sees the earlier results) into <paramref name="row"/>; the name of the first field whose result does not fit, else null.
    /// <paramref name="settings"/> holds the settings rows by record type key (<see cref="RecordRules.SettingsAsync"/>).</summary>
    public static string? Apply(RecordType type, Dictionary<string, object?> row, string? userName, DateTime now, IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>? settings = null)
    {
        foreach (var field in type.Fields.Where(f => f.Compute is not null))
        {
            object? result;
            IReadOnlyDictionary<string, object?>? settingsRow = null;
            if (field.ComputeSettings is { } settingsKey && (settings is null || !settings.TryGetValue(settingsKey, out settingsRow))) { row[field.Name] = null; continue; }
            try
            {
                var values = row.ToDictionary(r => r.Key, r => r.Value is DateTime d ? (object?)d.ToString("s", CultureInfo.InvariantCulture) : r.Value, StringComparer.Ordinal);
                result = ExpressionCompiler.Compile(field.Compute!, Roots).Evaluate(new ExpressionContext(new Dictionary<string, object?>
                    { ["values"] = values, ["settings"] = settingsRow is null ? new Dictionary<string, object?>() : RecordRules.Shown(settingsRow) }, now));
            }
            catch (ExpressionException) { return field.Name; }
            var text = result switch
            {
                null => null,
                double n => n.ToString("R", CultureInfo.InvariantCulture),
                bool b => b ? "true" : "false",
                string s => s,
                _ => null,
            };
            var value = RecordValues.Convert(field, text, userName);
            if (value is EntityJson.NotConvertible) return field.Name;
            row[field.Name] = value;
        }
        return null;
    }
}

/// <summary>
/// SCRUM-35: number patterns of text fields. A pattern is fixed text (letters, digits, <c>- / . _</c>) with the date parts <c>{yyyy}</c> <c>{mm}</c> (Gregorian) and <c>{jyyyy}</c> <c>{jmm}</c> (Jalali), ending with
/// <c>{seq:N}</c>: the next number among the rows that share the same prefix (so <c>{jyyyy}</c> restarts every Jalali year), at least N digits. The record engine works the number out inside the insert,
/// under an update lock, so two users never get the same number.
/// </summary>
public static class RecordNumbering
{
    public static readonly Regex Pattern = new(@"^([A-Za-z0-9/._-]|\{(yyyy|mm|jyyyy|jmm)\})*\{seq:[1-9]\}$", RegexOptions.Compiled);

    /// <summary>
    /// SCRUM-1302 (E1-A6 part b, A9): a model's pattern may also hold lookup tokens <c>{field:space.key}</c> (the field <c>key</c> of the row the lookup <c>space</c> points to); since the
    /// counter counts by prefix, a token gives a sequence of its own per value (per space) with no table of its own.
    /// </summary>
    public static readonly Regex ModelPattern = new(@"^([A-Za-z0-9/._-]|\{(yyyy|mm|jyyyy|jmm)\}|\{field:[a-z][a-z0-9]*(-[a-z0-9]+)*\.[a-z][a-z0-9]*(-[a-z0-9]+)*\})*\{seq:[1-9]\}$", RegexOptions.Compiled);

    private static readonly Regex Token = new(@"\{field:([a-z0-9.-]+)\}", RegexOptions.Compiled);

    /// <summary>
    /// SCRUM-1250 (E10 of the MOC pilot): the token <c>{field:x.id}</c> is the id of the row the lookup <c>x</c> points to, that is the lookup's own value, so it works for a lookup to a model
    /// and to a platform entity alike (<c>MOC-{field:project.id}-{seq:4}</c>: a sequence per project).
    /// </summary>
    public const string IdToken = "id";

    /// <summary>SCRUM-1302 (A9): the token paths of a pattern (<c>space.key</c>), in order.</summary>
    public static IReadOnlyList<string> Tokens(string? pattern) => pattern is null ? [] : Token.Matches(pattern).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>SCRUM-1302 (A9): the prefix with the token values of <paramref name="tokens"/> filled in (by path).</summary>
    public static string Prefix(string pattern, DateTime now, IReadOnlyDictionary<string, string> tokens)
        => Prefix(Token.Replace(pattern, m => tokens.GetValueOrDefault(m.Groups[1].Value) ?? ""), now);
    private static readonly System.Globalization.PersianCalendar Jalali = new();

    /// <summary>The prefix of a pattern on <paramref name="now"/> (everything before {seq:N}).</summary>
    public static string Prefix(string pattern, DateTime now)
        => pattern[..pattern.LastIndexOf("{seq:", StringComparison.Ordinal)]
            .Replace("{yyyy}", now.Year.ToString("0000", CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{mm}", now.Month.ToString("00", CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{jyyyy}", Jalali.GetYear(now).ToString("0000", CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{jmm}", Jalali.GetMonth(now).ToString("00", CultureInfo.InvariantCulture), StringComparison.Ordinal);

    /// <summary>
    /// SCRUM-1250 (review finding 11): the extra condition of the sequence for a field with <c>numberingScope</c>: each scope field equals the value <paramref name="row"/> holds (<c>IS NULL</c> for an empty one); the values are
    /// added to <paramref name="parameters"/> as the next parameters. Empty for a field without a scope.
    /// </summary>
    public static string ScopeWhere(RecordType type, RecordField field, IReadOnlyDictionary<string, object?> row, List<object?> parameters)
    {
        if (field.NumberingScope is not { Count: > 0 } scope) return "";
        return string.Concat(scope.Select(s =>
        {
            if (row.GetValueOrDefault(s) is null or "") return $" AND {RecordSql.Column(type, s)} IS NULL";
            parameters.Add(row[s]);
            return $" AND {RecordSql.Column(type, s)} = @p{(parameters.Count - 1).ToString(CultureInfo.InvariantCulture)}";
        }));
    }

    /// <summary>The least number of digits of the sequence.</summary>
    public static int Width(string pattern) => pattern[^2] - '0';

    /// <summary>The SQL expression of the next number (prefix in parameter <paramref name="prefixParam"/>), read under an update lock; used inside the INSERT of record.create.</summary>
    public static string NextSql(RecordType type, RecordField field, string prefixParam, int prefixLength, string scopeWhere = "")
    {
        var column = RecordSql.Column(type, field.Name);
        var seq = $"CAST((SELECT ISNULL(MAX(TRY_CONVERT(bigint, SUBSTRING({column}, {prefixLength + 1}, 18))), 0) + 1 FROM {RecordSql.Quoted(type.Key)} WITH (UPDLOCK, HOLDLOCK) WHERE LEFT({column}, {prefixLength}) = {prefixParam} AND LEN({column}) > {prefixLength}{scopeWhere}) AS nvarchar(20))";
        var width = Width(field.Numbering!);
        return $"{prefixParam} + RIGHT(REPLICATE(N'0', {width}) + {seq}, CASE WHEN LEN({seq}) > {width} THEN LEN({seq}) ELSE {width} END)";
    }
}

/// <summary>The SQL of the record engine (SQL Server). Every identifier comes from a validated record type and is bracket-quoted; every value is a parameter.</summary>
public static class RecordSql
{
    public const string Schema = "mod";
    public static readonly Regex TypeKey = new("^[a-z][a-z0-9]*(-[a-z0-9]+)*$", RegexOptions.Compiled);
    public static readonly Regex FieldName = new("^[a-z][A-Za-z0-9]{0,63}$", RegexOptions.Compiled);
    public static readonly Regex Permission = new("^[A-Za-z][A-Za-z0-9]*(\\.[A-Za-z][A-Za-z0-9]*)+$", RegexOptions.Compiled);

    /// <summary>The system columns of every record table, by the camel-case name a definition uses.</summary>
    public static readonly IReadOnlyDictionary<string, string> SystemColumns = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["id"] = "Id", ["recordKey"] = "RecordKey", ["isActive"] = "IsActive", ["createdAtUtc"] = "CreatedAtUtc", ["createdBy"] = "CreatedBy", ["updatedAtUtc"] = "UpdatedAtUtc", ["updatedBy"] = "UpdatedBy",
    };

    public static bool IsReserved(string name) => SystemColumns.Keys.Any(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase)) || string.Equals(name, "rowVersion", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// SCRUM-1258 (design §3.4d): the system columns of a model table, by the slug a definition uses (the column has the same name); <c>row-version</c> is never read. SCRUM-1303 (G-RD):
    /// <c>record-key</c> is a model's <c>recordKey</c>, the stable key of a shipped row.
    /// </summary>
    public static readonly IReadOnlyList<string> ModelSystemColumns = ["id", "record-key", "is-active", "created-at", "created-by", "updated-at", "updated-by"];

    /// <summary>SCRUM-1258: the engine's own name of a system column (the camel-case name of a record type) to the slug of the same column in a model table.</summary>
    private static readonly IReadOnlyDictionary<string, string> ModelSystemNames = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["id"] = "id", ["recordKey"] = "record-key", ["isActive"] = "is-active", ["createdAtUtc"] = "created-at", ["createdBy"] = "created-by", ["updatedAtUtc"] = "updated-at", ["updatedBy"] = "updated-by",
    };

    public static string TableName(string key)
    {
        if (!TypeKey.IsMatch(key) || key.Length > 100) throw new ArgumentException($"'{key}' is not a record type key.", nameof(key));
        return key.Replace('-', '_');
    }

    /// <summary>The table of a record type key: <c>[mod].[key_with_underscores]</c>; SCRUM-1258: of a model address <c>m.x</c>, its table <c>[m].[x]</c> (<see cref="ModelSql.Table"/>).</summary>
    public static string Quoted(string key) => IsModelKey(key, out var module, out var model)
        ? ModelAdoptions.TableOf(key)?.Table ?? ModelSql.Table(module, model)   // SCRUM-1302 (A7): an adopted model reads the entity's dbo table
        : $"[{Schema}].[{TableName(key)}]";

    /// <summary>SCRUM-1258: true when <paramref name="key"/> is the slug address of a model, <c>m.x</c> (two valid slugs); a record type key never has a dot.</summary>
    public static bool IsModelKey(string? key, out string module, out string model)
    {
        module = model = "";
        if (key is null || !key.Contains('.') || !Slug.TryParseKey(SlugKinds.Model, key, out var m, out _, out var x)) return false;
        module = m; model = x;
        return true;
    }

    /// <summary>SCRUM-1258: a key a data source or action may name as its <c>recordType</c>: a record type key or the slug address of a model.</summary>
    public static bool IsTypeKey(string? key) => key is not null && (TypeKey.IsMatch(key) || IsModelKey(key, out _, out _));

    /// <summary>SCRUM-1258: a name a definition may use for a field: a record field name (camel case) or a slug (a field of a model).</summary>
    public static bool IsName(string? name) => name is not null && (FieldName.IsMatch(name) || Slug.IsValid(name));

    /// <summary>The column of a name a definition uses: a field keeps its name, a system column its Pascal-case name; anything else is refused. SCRUM-1258: in a model every name is a slug and so is its column.</summary>
    public static string Column(RecordType type, string name)
    {
        if (type.Adopt is not null)   // SCRUM-1302 (A7): the column of the entity's property, as resolved from the EF metadata at start; unresolved or unmapped is refused (fail closed)
            return ModelAdoptions.TableOf(type.Key)?.Columns.GetValueOrDefault(name) ?? throw new ArgumentException($"'{name}' is not a mapped column of the adopted model {type.Key}.", nameof(name));
        if (type.IsModel)
        {
            if (ModelSystemColumns.Contains(name, StringComparer.Ordinal) || (type.Field(name) is not null && Slug.IsValid(name))) return $"[{name}]";
            throw new ArgumentException($"'{name}' is not a field of {type.Key}.", nameof(name));
        }
        if (SystemColumns.TryGetValue(name, out var system)) return $"[{system}]";
        if (type.Field(name) is not null && FieldName.IsMatch(name)) return $"[{name}]";
        throw new ArgumentException($"'{name}' is not a field of {type.Key}.", nameof(name));
    }

    /// <summary>
    /// SCRUM-1258: the name a definition uses for a system column the engine names in camel case (<c>id</c>, <c>isActive</c>, <c>createdAtUtc</c>, <c>createdBy</c>, <c>updatedAtUtc</c>, <c>updatedBy</c>):
    /// the same name for a record type, the slug (<c>is-active</c> ...) for a model. A model has no <c>recordKey</c>.
    /// </summary>
    public static string SystemName(RecordType type, string name)
        => !type.IsModel ? name : ModelSystemNames.TryGetValue(name, out var slug) ? slug : throw new ArgumentException($"A model has no system column '{name}'.", nameof(name));

    /// <summary>SCRUM-1258: the bracketed column of a system column the engine names in camel case (<see cref="SystemName"/>): <c>[IsActive]</c> in a record type, <c>[is-active]</c> in a model.</summary>
    public static string Sys(RecordType type, string name) => Column(type, SystemName(type, name));

    public static string EnsureSchema => $"IF SCHEMA_ID(N'{Schema}') IS NULL EXEC(N'CREATE SCHEMA [{Schema}]');";

    /// <summary>
    /// The SQL Server column type of a field type; every field column allows null (a column added later has no value in the old rows; required is the engine's rule). One mapping for the record
    /// types (schema mod) and the models of the modules (SCRUM-1252, <see cref="ModelSql"/>).
    /// </summary>
    public static string SqlTypeOf(string type, int? maxLength, bool multiline, int precision, int scale) => type switch
    {
        "text" => maxLength is { } n ? $"nvarchar({n})" : multiline ? "nvarchar(max)" : "nvarchar(200)",
        "number" or "lookup" => "int",
        "decimal" => $"decimal({precision},{scale})",
        "date" => "date",
        "datetime" => "datetime2",
        "bool" => "bit",
        "user" => "nvarchar(256)",
        "reference" => "nvarchar(160)",   // SCRUM-1302 (A8): target/id
        "file" => "nvarchar(400)",
        _ => "nvarchar(100)",   // choice, status
    };

    public static string CreateTable(RecordType type)
    {
        var sb = new StringBuilder();
        sb.Append("CREATE TABLE ").Append(Quoted(type.Key)).Append(" (")
          .Append("[Id] int IDENTITY(1,1) NOT NULL CONSTRAINT [PK_").Append(TableName(type.Key)).Append("] PRIMARY KEY, ")
          .Append("[RecordKey] nvarchar(100) NULL, [IsActive] bit NOT NULL CONSTRAINT [DF_").Append(TableName(type.Key)).Append("_IsActive] DEFAULT (1), ")
          .Append("[CreatedAtUtc] datetime2 NOT NULL CONSTRAINT [DF_").Append(TableName(type.Key)).Append("_CreatedAtUtc] DEFAULT (SYSUTCDATETIME()), [CreatedBy] nvarchar(256) NULL, ")
          .Append("[UpdatedAtUtc] datetime2 NULL, [UpdatedBy] nvarchar(256) NULL, [RowVersion] rowversion NOT NULL");
        foreach (var f in type.Fields) sb.Append(", [").Append(f.Name).Append("] ").Append(f.SqlType).Append(" NULL");
        sb.Append(");");
        return sb.ToString();
    }

    /// <summary>A shipped row is found again by its stable key: unique where it is set.</summary>
    public static string CreateRecordKeyIndex(RecordType type)
        => $"CREATE UNIQUE INDEX [UX_{TableName(type.Key)}_RecordKey] ON {Quoted(type.Key)} ([RecordKey]) WHERE [RecordKey] IS NOT NULL;";

    public static string AddColumn(RecordType type, RecordField field) => $"ALTER TABLE {Quoted(type.Key)} ADD [{field.Name}] {field.SqlType} NULL;";

    public const string TableExists = "SELECT CASE WHEN OBJECT_ID(@table, N'U') IS NULL THEN 0 ELSE 1 END;";

    /// <summary>The columns of a table with their declared type as the record engine writes it (nvarchar(200), decimal(18,2), int ...).</summary>
    public const string Columns = """
        SELECT c.name, t.name, c.max_length, c.precision, c.scale FROM sys.columns c JOIN sys.types t ON t.user_type_id = c.user_type_id WHERE c.object_id = OBJECT_ID(@table, N'U');
        """;

    /// <summary>The declared type of an existing column in the same words as <see cref="RecordField.SqlType"/>.</summary>
    public static string Declared(string type, int maxLength, int precision, int scale) => type switch
    {
        "nvarchar" => maxLength == -1 ? "nvarchar(max)" : $"nvarchar({maxLength / 2})",
        "decimal" or "numeric" => $"decimal({precision},{scale})",
        _ => type,
    };

    /// <summary>SCRUM-1250 (P1): the table a write of <paramref name="column"/> (bracketed) goes to: the real table that owns it for a table-per-type adoption, else <see cref="Quoted"/>.</summary>
    public static string WriteTable(RecordType type, string column) => type.Adopt is null ? Quoted(type.Key) : ModelAdoptions.WriteTable(type, column);

    /// <summary>
    /// SCRUM-1250 (P1): the items of a SET list (<c>[A] = @p0, [B] = CASE WHEN [B] = 1 THEN 0 ELSE 1 END</c>), split at the commas outside parentheses and text literals; each item trimmed. Pure.
    /// </summary>
    public static IReadOnlyList<string> SplitSet(string set)
    {
        var items = new List<string>();
        var depth = 0;
        var inText = false;
        var start = 0;
        for (var i = 0; i < set.Length; i++)
        {
            var c = set[i];
            if (inText) { if (c == '\'') { if (i + 1 < set.Length && set[i + 1] == '\'') i++; else inText = false; } continue; }
            if (c == '\'') inText = true;
            else if (c == '(') depth++;
            else if (c == ')') depth--;
            else if (c == ',' && depth == 0) { items.Add(set[start..i].Trim()); start = i + 1; }
        }
        if (set[start..].Trim() is { Length: > 0 } last) items.Add(last);
        return items.Where(i => i.Length > 0).ToList();
    }

    /// <summary>The ESCAPE form of a LIKE pattern: the user's text is a literal, never a wildcard.</summary>
    public static string Like(string text, bool start, bool end)
        => (start ? "%" : "") + text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").Replace("[", "\\[") + (end ? "%" : "");
}

/// <summary>
/// The record types of the database (published definitions), read through the definition store (cached there and refreshed by its stamp). SCRUM-1258: a key that is the slug address of a model
/// (<c>m.x</c>) is the published <c>model</c> of that key, read by the same engine (<see cref="ModelRecords"/>); <see cref="AllAsync"/> stays the record types of schema <c>mod</c>.
/// SCRUM-1313: the old key of a record type converted to a model (its <c>legacy.recordType</c>) is that model (<see cref="ConvertedKeys"/>).
/// </summary>
public sealed class RecordTypeRegistry(IDefinitionStore store)
{
    public async Task<RecordType?> GetAsync(string? key, CancellationToken ct)
    {
        if (RecordSql.IsModelKey(key, out var module, out var model))
        {
            var definition = await store.GetPublishedAsync(SlugKinds.Model, key!, "core", ct);
            return definition is null ? null : ModelRecords.Parse(module, model, definition.PayloadJson) with { Title = definition.TitleJson is { } title ? JsonSerializer.Deserialize<TranslatableText>(title, PemsJson.Options) : null };
        }
        if (key is null || !RecordSql.TypeKey.IsMatch(key)) return null;
        var published = await store.GetPublishedAsync("record-type", key, "core", ct);
        if (published is not null) return RecordTypeKind.Parse(key, published.PayloadJson);
        // SCRUM-1313: a record type converted to a model keeps answering by its old key: the model whose legacy.recordType it is (only when no record type of that key is published)
        return await ConvertedKeys.ModelOfRecordTypeAsync(store, key, ct) is { } converted && RecordSql.IsModelKey(converted.Key, out var convertedModule, out var convertedModel)
            ? ModelRecords.Parse(convertedModule, convertedModel, converted.PayloadJson) : null;
    }

    public async Task<IReadOnlyList<RecordType>> AllAsync(CancellationToken ct)
        => (await store.ListPublishedAsync("record-type", "core", ct)).Where(d => RecordSql.TypeKey.IsMatch(d.Key)).Select(d => RecordTypeKind.Parse(d.Key, d.PayloadJson)).ToList();

    /// <summary>SCRUM-1258: every published model of the redesign (key <c>m.x</c>) as the engine reads it; the admin module's own models included.</summary>
    public async Task<IReadOnlyList<RecordType>> ModelsAsync(CancellationToken ct)
        => (await store.ListPublishedAsync(SlugKinds.Model, "core", ct))
            .Select(d => RecordSql.IsModelKey(d.Key, out var m, out var x) ? ModelRecords.Parse(m, x, d.PayloadJson) : null).OfType<RecordType>().ToList();
}

/// <summary>
/// SCRUM-1258 (design §3.1, §3.4, §3.4d): a published <c>model</c> as the record engine reads it. The key is <c>m.x</c>, the table <c>[m].[x]</c>, each field's name and column its slug; a retired
/// field is hidden (its column and data stay). The model owns its facts: type, size, required, default, range, choices and lookups (<c>target</c> is another model <c>m.y</c>). Who may read is the
/// permission <c>m.x.read</c>, who may write <c>m.x.write</c> (both checked as Resource.Action with the resource <c>m.x</c>); a model names no table-wide roles. SCRUM-1263: a field may name the
/// roles that read (<c>read</c>) and write (<c>write</c>) it, and a <c>formula</c> the engine works out on every write. SCRUM-1284: a field may be <c>unique</c> or numbered (<c>numbering</c>), and the model may name <c>unique</c> rules over several fields, as a record type.
/// </summary>
public static class ModelRecords
{
    /// <summary>The permission of a model: <c>m.x.read</c>, <c>m.x.write</c>, <c>m.x.delete</c> or <c>m.x.{transition}</c>.</summary>
    public static string Permission(string module, string model, string action) => Slug.Address(module, model, action);

    /// <summary>SCRUM-1260: the address of the list of a model, <c>/m/x</c> (design §3.4d).</summary>
    public static string Address(string module, string model) => "/" + module + "/" + model;

    public static RecordType Parse(string module, string model, string payloadJson)
    {
        JsonObject root;
        try { root = JsonNode.Parse(payloadJson) as JsonObject ?? []; }
        catch (JsonException) { root = []; }
        return Parse(module, model, root);
    }

    /// <summary>The name of the looked-up row in a filter rule (<c>lookups.f</c>).</summary>
    public const string FilterLookup = "f";

    /// <summary>
    /// SCRUM-1302 (E1-A8): the save rule of a cascading lookup <paramref name="field"/> (a <see cref="RecordField.Filter"/>), checked by the record engine's <see cref="RecordRules.CheckAsync"/>
    /// like any rule: it is broken when the row the lookup points to (<c>lookups.f</c>) holds another value in a target field than the record in its own field, and it is refused on the
    /// lookup's field. A missing looked-up row (no value, or the row is gone) does not apply here (<see cref="RecordRules.Broken"/>). <paramref name="titles"/> gives the field titles (fa, en).
    /// </summary>
    public static RecordRule FilterRule(RecordField field, IReadOnlyDictionary<string, JsonNode?> titles)
    {
        string Title(string slug, string language) => (titles.GetValueOrDefault(slug) is JsonObject t ? EntityJson.Str(t[language]) : null) ?? slug;
        var when = string.Join(" or ", field.Filter!.Select(e => $"lookups.{FilterLookup}['{e.Key}'] != values['{e.Value}']"));
        var message = new JsonObject
        {
            ["en"] = $"This {Title(field.Name, "en")} does not belong to the chosen {string.Join(", ", field.Filter!.Values.Select(v => Title(v, "en")))}.",
            ["fa"] = $"این {Title(field.Name, "fa")} به {string.Join("، ", field.Filter!.Values.Select(v => Title(v, "fa")))} انتخاب‌شده تعلق ندارد.",
        };
        return new RecordRule(when, message, field.Name, null, []) { Lookups = new Dictionary<string, string>(StringComparer.Ordinal) { [FilterLookup] = field.Name } };
    }

    /// <summary>SCRUM-1302: <paramref name="rules"/> (the model's own, kept as they are) and then one <see cref="FilterRule"/> per filtered lookup.</summary>
    private static IReadOnlyList<RecordRule>? WithFilterRules(IReadOnlyList<RecordRule>? rules, IReadOnlyList<RecordField> fields, IReadOnlyDictionary<string, JsonNode?> titles)
    {
        var filtered = fields.Where(f => f.Filter is { Count: > 0 }).ToList();
        if (filtered.Count == 0) return rules;
        return (rules ?? []).Concat(filtered.Select(f => FilterRule(f, titles))).ToList();
    }

    /// <summary>SCRUM-1302 (A12): a singleton's counts rule after the others.</summary>
    private static IReadOnlyList<RecordRule>? WithSingletonRule(IReadOnlyList<RecordRule>? rules, JsonObject root, string key)
        => ModelSingletons.IsSingleton(root) ? (rules ?? []).Append(ModelSingletons.Rule(key)).ToList() : rules;

    public static RecordType Parse(string module, string model, JsonObject root)
    {
        static bool? Bool(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
        static int? Int(JsonNode? n) => n is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;
        static decimal? Dec(JsonNode? n) => n is JsonValue v && v.TryGetValue<decimal>(out var d) ? d : null;
        static IReadOnlyCollection<string>? Roles(JsonNode? n) => n is JsonArray a && a.Select(EntityJson.Str).OfType<string>().Where(r => r.Length > 0).ToList() is { Count: > 0 } list ? list : null;
        var fields = new List<RecordField>();
        var titles = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);   // SCRUM-1302: the field titles the message of a filter rule names
        foreach (var f in (root["fields"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var slug = EntityJson.Str(f["slug"]);
            var type = EntityJson.Str(f["type"]) ?? "text";
            if (!Slug.IsValid(slug) || Slug.IsReserved(SlugKinds.Field, slug!) || Bool(f["retired"]) == true || !(RecordTypeKind.FieldTypes.Contains(type) || type == ModelReferences.Type)) continue;   // SCRUM-1302 (A8): a model's reference too
            if (fields.Any(x => x.Name == slug)) continue;
            var choices = (f["choices"] as JsonArray)?.OfType<JsonObject>()
                .Select(c => (Slug: EntityJson.Str(c["slug"]), Title: c["title"] as JsonObject))
                .Where(c => Slug.IsValid(c.Slug))
                .Select(c => new RecordChoice(c.Slug!, EntityJson.Str(c.Title?["en"]), EntityJson.Str(c.Title?["fa"]))).ToList();
            fields.Add(new RecordField(slug!, type, Int(f["maxLength"]), Bool(f["multiline"]) ?? false, Int(f["precision"]) ?? 18, Int(f["scale"]) ?? 2,
                Bool(f["required"]) ?? false, Bool(f["unique"]) ?? false, type == "lookup" ? EntityJson.Str(f["target"]) : null, null, null, f["default"]?.DeepClone(), Dec(f["min"]), Dec(f["max"]))   // SCRUM-1284: unique
                {
                    Choices = choices, Searchable = type == "text",
                    // SCRUM-1263: a formula is worked out by the engine on every write (as a record type's compute) and stored in the field's column, so it is listed, sorted and exported like any field
                    Compute = ModelDefinitionKind.CanCompute(type) ? EntityJson.Str(f["formula"]) : null,
                    ComputeSettings = EntityJson.Str(f["formula"]) is null ? null : EntityJson.Str(f["settings"]),
                    ReadRoles = Roles(f["read"]), WriteRoles = Roles(f["write"]),
                    Rollup = RecordRollups.Parse(f["rollup"]),   // SCRUM-1260: a total of the child rows of a model or record type, written by the engine
                    // SCRUM-1284: a numbered text field, filled inside the insert as a record type's (RecordNumbering); a pattern that does not validate is never read, so the insert never works out a wrong prefix
                    Numbering = type == "text" && EntityJson.Str(f["numbering"]) is { } numbering && (RecordNumbering.ModelPattern.IsMatch(numbering) || RecordNumbers.IsComposed(numbering)) ? numbering : null,   // SCRUM-1302 (A9): with lookup tokens
                    NumberingCases = type == "text" && f["numbering"] is not null ? FieldNormalize.NumberingCases(f["numberingWhen"]) : null,   // SCRUM-1130
                    Scheme = type == "text" ? RecordNumberScheme.Parse(f[RecordNumberScheme.Property]) : null,   // SCRUM-1250 (ERP round 1)
                    NumberingScope = type == "text" && EntityJson.Str(f["numbering"]) is { } scoped && RecordNumbering.ModelPattern.IsMatch(scoped) ? FieldNormalize.NumberingScope(f["numberingScope"]) : null,   // SCRUM-1250: the sequence per value of these fields
                    // SCRUM-1302 (A13): the field formats of stream E's components (rich text, file, rank)
                    Format = type == "text" && RecordHtml.IsHtml(EntityJson.Str(f["format"])) ? RecordHtml.Format : null,
                    Images = type == "text" && RecordHtml.IsHtml(EntityJson.Str(f["format"])) && f["images"] is JsonValue iv && iv.TryGetValue<bool>(out var images) && images,
                    Profile = type == RecordFiles.FileType ? EntityJson.Str(f["profile"]) ?? RecordFiles.DefaultProfile : null,
                    MaxFileMb = type == RecordFiles.FileType ? RecordFiles.LimitOf(f) : null,
                    Rank = type == "decimal" ? RecordRanks.Parse(f["rank"]) : null,
                    TwinField = type == "text" && Slug.IsValid(EntityJson.Str(f["twin"])) ? EntityJson.Str(f["twin"]) : null,   // SCRUM-1250 (wave 2, P6)
                    // SCRUM-1250 (wave 2, batch B): P16 normalize and sanitize, P15 codec, P13 clamp and the next order number
                    Normalize = type == "text" ? FieldNormalize.Parse(f["normalize"]) : null,
                    Sanitize = type == "text" && EntityJson.Str(f["sanitize"]) == FieldNormalize.RichText ? FieldNormalize.RichText : null,
                    Codec = type == "text" && FieldCodecs.Keys.Contains(EntityJson.Str(f["codec"]) ?? "", StringComparer.Ordinal) ? EntityJson.Str(f["codec"]) : null,
                    ClampToRange = type is "number" or "decimal" && Bool(f["clampInsteadOfRefuse"]) == true,
                    DefaultForInvalid = Bool(f["defaultInsteadOfRefuse"]) == true,
                    NextScope = type is "number" or "decimal" ? FieldNormalize.NextScope(f["default"]) : null,
                    RequireActive = type == "lookup" && f["requireActive"] is JsonValue ra && ra.TryGetValue<bool>(out var requireActive) && requireActive,   // SCRUM-1302 (E1-A1)
                    MustExist = type == "lookup" && RecordEntityLookups.EntityName(EntityJson.Str(f["target"])) is not null && f["mustExist"] is JsonObject mustExist ? (JsonObject)mustExist.DeepClone() : null,
                    TargetLabel = type == "lookup" && RecordEntityLookups.EntityName(EntityJson.Str(f["target"])) is not null || type == ModelReferences.Type ? EntityJson.Str(f["targetLabel"]) : null,   // SCRUM-1302 (E1-A9 part a, A8)
                    LabelByModel = type == "lookup" && RecordEntityLookups.EntityName(EntityJson.Str(f["target"])) is not null && ModelLabelWith.Of(f),   // SCRUM-1250 (E6b)
                    Targets = ModelReferences.TargetsOf(f),   // SCRUM-1302 (A8)
                    TreeDepth = type == "lookup" && f["tree"] is JsonValue tv && tv.TryGetValue<bool>(out var tree) && tree
                        ? (f["maxDepth"] is JsonValue dv && dv.TryGetValue<int>(out var depth) ? depth : RecordTrees.DefaultDepth) : null,   // SCRUM-1302 (A11)
                    // SCRUM-1302 (E1-A8): a cascading lookup (target field to own field); the own fields are checked below
                    Filter = type == "lookup" && f["filter"] is JsonObject filter
                        ? filter.Where(e => Slug.IsValid(e.Key) && Slug.IsValid(EntityJson.Str(e.Value)) && EntityJson.Str(e.Value) != slug).Take(ModelDefinitionKind.MaxFilters)
                            .ToDictionary(e => e.Key, e => EntityJson.Str(e.Value)!, StringComparer.Ordinal)
                        : null,
                });
            titles[slug!] = f["title"];
        }
        // SCRUM-1302: a filter names own fields only (a draft that does not validate is never read), and an empty one is no filter
        for (var i = 0; i < fields.Count; i++)
            if (fields[i].Filter is { } own)
            {
                var kept = own.Where(e => fields.Any(x => x.Name == e.Value)).ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal);
                fields[i] = fields[i] with { Filter = kept.Count == 0 ? null : kept };
            }
        var titleField = EntityJson.Str(root["titleField"]);
        if (titleField is not null && fields.All(f => f.Name != titleField) && !RecordSql.ModelSystemColumns.Contains(titleField, StringComparer.Ordinal)) titleField = null;
        var read = Permission(module, model, "read");
        var write = Permission(module, model, "write");
        // SCRUM-1260: the save rules, the global search and the daily reminders of a model, as a record type's; a hit and a reminder open the model's detail /m/x/{id} unless they say otherwise
        // SCRUM-1250 (T3): or the page the model names as its detailPage
        var detailPage = EntityJson.Str(root["detailPage"]);
        var detail = detailPage ?? Address(module, model) + "/{id}";
        // SCRUM-1270: a model deletes with its own permission m.x.delete, and limits the rows a role sees with rowAccess, as a record type does
        var rights = ModelRights.Of(root);   // SCRUM-1302 (G-CE): create and edit may have their own permissions
        var everyone = ModelOpenAccess.Of(root);   // SCRUM-1250 (E6): the verbs any signed-in user may use (no permission); field roles, row access and the flow still decide
        return new RecordType(Slug.Address(module, model), fields, titleField, everyone.Contains(ModelOpenAccess.Read) ? null : read,
            everyone.Contains(ModelOpenAccess.Create) ? null : ModelRights.Permission(module, model, ModelRights.Create, rights),
            everyone.Contains(ModelOpenAccess.Edit) ? null : ModelRights.Permission(module, model, ModelRights.Edit, rights),
            everyone.Contains(ModelOpenAccess.Delete) ? null : Permission(module, model, "delete"), null, null)   // SCRUM-1250 (Tasks): delete opens only when listed
        {
            Everyone = everyone,
            Module = module,
            Adopt = ModelAdoption.Parse(root["adopt"]),   // SCRUM-1302 (A7)
            Singleton = ModelSingletons.IsSingleton(root),   // SCRUM-1302 (A12)
            DetailPage = detailPage,   // SCRUM-1250 (T3)
            System = ModelSystemTables.IsSystem(root),   // SCRUM-1302 (SCRUM-1292)
            RowAccess = RecordRowAccess.Parse(root["rowAccess"]),
            RowAccessDefaultAll = RecordRowAccess.DefaultAll(root["rowAccess"]),
            RowGrant = RecordRowAccess.ParseGrant(root["rowAccess"]),   // SCRUM-1310
            Gates = RecordGates.Parse(root["gates"], root["conditions"]),   // SCRUM-1250 (wave 2, P19)
            PhaseAccess = RecordPhaseAccess.Parse(root[RecordPhaseAccess.Property]),   // SCRUM-1250 (ERP round 1)
            Rules = WithSingletonRule(WithFilterRules(RecordRules.Parse(root["rules"]), fields, titles), root, Slug.Address(module, model)),   // SCRUM-1302: the rules of the cascading lookups after the model's own; A12: the singleton's
            Search = RecordSearch.Parse(root["search"], titleField, detail),
            Reminders = RecordReminders.Parse(root["reminders"], detail),
            Follows = RecordFollows.Parse(root["follows"]),   // SCRUM-1130
            Index = RecordIndex.Parse(root["index"], fields),   // SCRUM-1250 (wave 2f)
            UniqueRules = RecordTypeKind.ParseUnique(root["unique"]),   // SCRUM-1284: the model's unique rules over several fields, read by the engine's unique check as a record type's
        };
    }
}

/// <summary>Value conversion and checks shared by the record providers and handlers.</summary>
public static class RecordValues
{
    /// <summary>The value of <paramref name="text"/> for a field; false when it does not fit (type, size or range).</summary>
    public static bool TryConvert(RecordField field, string? text, string? userName, out object? value)
    {
        value = Convert(field, text, userName);
        if (value is not EntityJson.NotConvertible) return true;
        value = null;
        return false;
    }

    /// <summary>A posted value or a default converted for a field: null for empty, <see cref="EntityJson.NotConvertible"/> when it does not fit or breaks the field's limits.</summary>
    public static object? Convert(RecordField field, string? text, string? userName)
    {
        if (text is "$user") return field.IsText ? userName : new EntityJson.NotConvertible();
        if (field.Type == "date" && text is "$now" or "$utcnow") return DateTime.Today;
        if (field.Normalize is { } steps) text = FieldNormalize.Apply(steps, text);   // SCRUM-1250 (wave 2, P16): before the size check, so a cut text fits
        var value = EntityJson.Convert(field.ClrType, text);
        if (value is EntityJson.NotConvertible) return value;
        value = FieldNormalize.Clamp(field, value);   // SCRUM-1250 (wave 2, P13)
        if (value is string s)
        {
            if (field.Type == ModelReferences.Type) return ModelReferences.Fit(field, s) ?? (object)new EntityJson.NotConvertible();   // SCRUM-1302 (A8): target/id of a listed target
            var max = field.Type switch { "text" => field.MaxLength ?? (field.Multiline ? int.MaxValue : 200), "user" => 256, "file" => 400, _ => 100 };
            if (s.Length > max) return new EntityJson.NotConvertible();
            // SCRUM-1260 (design §3.1: the model owns its list of choices, the reference data inside the model): a model's choice field takes one of its choices' slugs only
            if (field.Type == "choice" && field.Choices is { Count: > 0 } choices && !choices.Any(c => string.Equals(c.Slug, s, StringComparison.Ordinal))) return new EntityJson.NotConvertible();
        }
        if (value is int or decimal)
        {
            var n = System.Convert.ToDecimal(value, CultureInfo.InvariantCulture);
            if (field.Min is { } min && n < min || field.Max is { } mx && n > mx) return new EntityJson.NotConvertible();
        }
        return value;
    }

    /// <summary>
    /// SCRUM-1270: a value a row already holds (kept on an edit, or copied from another row): a choice that is not, or no longer, one of the field's choices stays valid (a choice removed from the
    /// model later, a value a customer added to a value list before the module was converted); every other check is <see cref="Convert"/>'s.
    /// </summary>
    public static object? ConvertHeld(RecordField field, string? text, string? userName)
        => Convert(field.Type == "choice" && field.Choices is not null ? field with { Choices = null } : field, text, userName);

    /// <summary>SCRUM-1385: a posted value that did not convert, or the default of a field with <c>defaultInsteadOfRefuse</c> in its place.</summary>
    public static object? OrDefault(RecordField field, object? value, string? userName)
        => value is EntityJson.NotConvertible && field.DefaultForInvalid ? Default(field, field.Default, userName) : value;

    public static object? Default(RecordField field, JsonNode? node, string? userName)
        => node is null or JsonObject ? null :   // SCRUM-1250 (wave 2, P13): an object default ({ next }) is worked out by the write
            EntityJson.Str(node) == GuidDefault ? field.IsText ? Guid.NewGuid().ToString("D", CultureInfo.InvariantCulture) : new EntityJson.NotConvertible() :
            Convert(field, EntityJson.Str(node) ?? node.ToJsonString(), userName);

    /// <summary>SCRUM-1089: the default that is a new unique identifier for each row, on a text field (a column that joins the versions of one record). A posted value is never read as it.</summary>
    public const string GuidDefault = "$guid";

    /// <summary>SCRUM-1250 (E5): the default that is the employee id of the signed-in user, on a number or lookup field (the old services stored the raiser's employee); none leaves the field empty.</summary>
    public const string EmployeeDefault = "$employee";

    /// <summary>SCRUM-1250 (E5): <see cref="Default(RecordField, JsonNode?, string?)"/>, where <see cref="EmployeeDefault"/> is <paramref name="employee"/> (read once by the caller) on a number or lookup field.</summary>
    public static object? Default(RecordField field, JsonNode? node, string? userName, int? employee)
        => EntityJson.Str(node) == EmployeeDefault
            ? field.Type is "number" or "lookup" ? employee : new EntityJson.NotConvertible()
            : Default(field, node, userName);

    /// <summary>SCRUM-1250 (wave 2): the default that is the user id of the signed-in user, on a number or lookup field (an action's <c>defaults</c>).</summary>
    public const string UserIdDefault = "$userId";

    public static object? Default(RecordField field, JsonNode? node, string? userName, int? employee, int? userId)
        => EntityJson.Str(node) == UserIdDefault
            ? field.Type is "number" or "lookup" ? userId : new EntityJson.NotConvertible()
            : Default(field, node, userName, employee);

    public static object? Shown(object? v) => v switch { DBNull or null => null, DateTime d => d.ToString("s", CultureInfo.InvariantCulture), byte[] => null, _ => v };
}
