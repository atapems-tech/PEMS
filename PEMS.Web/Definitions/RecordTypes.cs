using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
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
    /// <summary>The title of the field (<c>{ "en", "fa" }</c>), as the definition gives it or the standard texts give its name.</summary>
    public JsonNode? Title { get; init; }

    /// <summary>What a message calls the field in a language (<c>en</c>, <c>fa</c>); its name when it has no title.</summary>
    public string Named(string language) => EntityJson.Str((Title as JsonObject)?[language]) is { Length: > 0 } title ? title : Name;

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

    /// <summary>SCRUM-1027: the row a computed field reads as <c>settings.x</c> (<see cref="ComputedSettings"/>); null = the expression reads values only.</summary>
    public ComputedSettings? ComputeSettings { get; init; }

    /// <summary>SCRUM-35: the number pattern of a text field (<c>RSK-{jyyyy}-{seq:4}</c>) the engine fills on create when the value is empty; see <see cref="RecordNumbering"/>.</summary>
    public string? Numbering { get; init; }

    /// <summary>SCRUM-1130: <c>"numberingWhen": [ { "when": { "letter-type": "Incoming" }, "numbering": "..." } ]</c>: the pattern of the first case whose fields hold the given values (<c>"*"</c>: any value) takes the place of <see cref="Numbering"/>.</summary>
    public IReadOnlyList<(IReadOnlyDictionary<string, string> When, string Numbering)>? NumberingCases { get; init; }

    /// <summary>The pattern of this field for <paramref name="row"/>.</summary>
    public string? NumberingOf(IReadOnlyDictionary<string, object?> row)
    {
        bool Holds(KeyValuePair<string, string> test)
        {
            var held = EntityJson.Show(RecordValues.Shown(row.GetValueOrDefault(test.Key)));
            return test.Value == "*" ? held.Trim().Length > 0 : string.Equals(held, test.Value, StringComparison.OrdinalIgnoreCase);
        }
        foreach (var (when, pattern) in NumberingCases ?? [])
            if (when.All(Holds)) return pattern;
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
    /// <summary>SCRUM-1420: what the field holds for the choice: its slug, or the word an old table keeps (<c>value</c>).</summary>
    public string Value { get; init; } = Slug;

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

    /// <summary>SCRUM-1398: who may read a few fields without the read right (<see cref="RecordFieldGrants"/>).</summary>
    public IReadOnlyList<FieldGrant> Grants { get; init; } = [];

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

    /// <summary>SCRUM-1398: the read and write roles come with the product and nothing another definition names lifts them (<see cref="FixedAccess"/>).</summary>
    public bool Fixed { get; init; }

    /// <summary>SCRUM-1398: this copy passed the write roles of its model in a record action; the only one that writes a model with fixed access.</summary>
    public bool Admitted { get; init; }

    /// <summary>SCRUM-1302 (SCRUM-1292): a model the engine keeps (<see cref="ModelSystemTables"/>): users only read it.</summary>
    public bool System { get; init; }

    /// <summary>SCRUM-1258: a model of the redesign (see <see cref="Module"/>).</summary>
    public bool IsModel => Module is not null;

    /// <summary>SCRUM-1399: the flow beside the record this copy is read for (<see cref="FlowPlace"/>), as <c>shop.order-approval</c>; null for the flow of the record's own status.</summary>
    public string? Beside { get; init; }

    /// <summary>SCRUM-1399: the address the tasks, votes and history of the record's flow are kept under: the flow beside it, the model's own key, or the flow the status field names.</summary>
    /// <remarks>See <see cref="StepsByRole"/> for who may take its steps.</remarks>
    public string FlowKey => Beside ?? (IsModel ? Key : ModelFlow.StatusField(this)?.Workflow ?? Key);

    /// <summary>
    /// SCRUM-1399: whether the roles of a step alone decide who takes it, with the right it names: true for a record type and for a flow beside a record. A model has a right for each of its own steps,
    /// and its row access hides a record from who may not take one.
    /// </summary>
    public bool StepsByRole => !IsModel || Beside is not null || NamesPermissions;

    /// <summary>SCRUM-1420: the names the fields had in the record type the model was converted from (slug to old name, <c>legacy.columns</c>): what was kept under them before is still understood.</summary>
    public IReadOnlyDictionary<string, string> OldNames { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>SCRUM-1420: the key other rows (an import batch) keep the type under: the one it had before it was converted (<c>legacy.recordType</c>), so what is stored stays as it is.</summary>
    public string KeptKey { get => _keptKey ?? Key; init => _keptKey = value; }

    private readonly string? _keptKey;

    /// <summary>SCRUM-1420: values kept by field name, under the names the fields have now (<see cref="OldNames"/>).</summary>
    public JsonObject Renamed(JsonObject kept)
    {
        foreach (var (now, old) in OldNames)
            if (kept.ContainsKey(old) && !kept.ContainsKey(now))
            {
                var value = kept[old];
                kept.Remove(old);
                kept[now] = value;
            }
        return kept;
    }

    /// <summary>SCRUM-1420: a model that names its permissions itself (<see cref="ModelRights.Named"/>), so it has none for each step.</summary>
    public bool NamesPermissions { get; init; }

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
        errors.ExpectOnly(root, CatalogInputs.Of("record-type"), "", "a property of a record type");
        if (root["fields"] is not JsonArray { Count: > 0 } fields)
        {
            errors.Required("/fields", "A record type has at least one field.");
            return errors;
        }
        if (fields.Count > MaxFields) errors.Add(new("/fields", "too-many", "Def_Err_Range", $"A record type has at most {MaxFields} fields."));
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var model = Parse("record", root);
        for (var i = 0; i < fields.Count; i++)
            if (fields[i] is JsonObject field) CheckField(field, $"/fields/{i}", names, model, errors);
            else errors.WrongType($"/fields/{i}", "A field is an object.");
        if (fields.OfType<JsonObject>().Count(f => f["sortable"] is not null) > 1)   // SCRUM-1233
            errors.Duplicate("/fields", "At most one field has sortable (the default sort of the grid).");
        ValidateWriteRules(root, model, errors);   // SCRUM-1233
        // SCRUM-1003 (bilingual rule): a Persian text field {x}Fa has its English text field {x}, so every user-visible text of a record exists in fa and en
        for (var i = 0; i < fields.Count; i++)
            if (fields[i] is JsonObject f && EntityJson.Str(f["name"]) is { Length: > 2 } twin && twin.EndsWith("Fa", StringComparison.Ordinal) && EntityJson.Str(f["type"]) == "text"
                && !fields.OfType<JsonObject>().Any(o => EntityJson.Str(o["name"]) == twin[..^2] && EntityJson.Str(o["type"]) == "text"))
                errors.Add(new($"/fields/{i}/name", "missing-translation", "Def_Err_Translation", $"'{twin}' is the Persian twin of the text field '{twin[..^2]}', which is missing."));
        RecordRowAccess.Validate(root["rowAccess"], model, errors);   // SCRUM-1005
        RecordRules.Validate(root["rules"], model, errors);   // SCRUM-1007
        RecordSearch.Validate(root["search"], model, errors);   // SCRUM-1014
        RecordReminders.Validate(root["reminders"], model, errors);   // SCRUM-1210
        if (root["titleField"] is { } tf && (EntityJson.Str(tf) is not { } title || !names.Contains(title)))
            errors.UnknownField("/titleField", "titleField is one of the fields.");
        errors.Expect(root["permissions"], p => p is JsonObject, "/permissions", "permissions is an object { read, create, edit, delete }.");
        foreach (var (verb, permission) in root["permissions"] as JsonObject ?? [])
            if (!CatalogInputs.Of("record-type.permissions").Contains(verb) || EntityJson.Str(permission) is not { } named || !RecordSql.Permission.IsMatch(named))
                errors.Add(new($"/permissions/{verb}", "wrong-permission", "Def_Err_Type", "read, create, edit and delete each name a permission Module.Action."));
        errors.Expect(root["roles"], r => r is JsonObject, "/roles", "roles is an object { read: [], write: [] }.");
        foreach (var (verb, roles) in root["roles"] as JsonObject ?? [])
            if (!CatalogInputs.Of("record-type.roles").Contains(verb) || !IsTextList(roles))
                errors.WrongType($"/roles/{verb}", "roles.read and roles.write are lists of role names.");
        return errors;
    }

    /// <summary>One field: its name (it joins <paramref name="names"/>), its type and the properties of that type.</summary>
    private static void CheckField(JsonObject f, string at, HashSet<string> names, RecordType model, List<DefinitionFieldError> errors)
    {
        errors.ExpectOnly(f, FieldProperties, at, "a property of a field");
        var name = EntityJson.Str(f["name"]);
        if (name is null || !RecordSql.FieldName.IsMatch(name))
            errors.InvalidName($"{at}/name", "A field name starts with a small letter and has letters and digits only (at most 64).");
        else if (RecordSql.IsReserved(name)) errors.Add(new($"{at}/name", "reserved", "Def_Err_Key", $"'{name}' is a system column of every record type."));
        else if (!names.Add(name)) errors.Duplicate($"{at}/name", $"The field '{name}' is declared twice (names are compared without case).");
        var type = EntityJson.Str(f["type"]);
        if (type is null || !FieldTypes.Contains(type))
        {
            errors.Add(new($"{at}/type", "unknown-type", "Def_Err_Type", $"type is one of: {string.Join(", ", FieldTypes)}."));
            return;
        }
        DataSourceDefinitionKind.CheckLabel(f["title"], $"{at}/title", errors);
        if (f["maxLength"] is { } length && (type != "text" || WholeNumber(length) is not (>= 1 and <= 4000)))
            errors.OutOfRange($"{at}/maxLength", "maxLength is a whole number from 1 to 4000, for a text field.");
        errors.Expect(f["multiline"], m => type == "text" && IsYesNo(m), $"{at}/multiline", "multiline is true or false, for a text field.");
        var (precision, scale) = (WholeNumber(f["precision"]) ?? 18, WholeNumber(f["scale"]) ?? 2);
        if ((f["precision"] is not null || f["scale"] is not null) && (type != "decimal" || precision is < 1 or > 38 || scale < 0 || scale > precision))
            errors.OutOfRange($"{at}/precision", "precision (1 to 38) and scale (0 to precision) are for a decimal field.");
        errors.Expect(f["required"], IsYesNo, $"{at}/required", "required is true or false.");
        ValidateUniqueField(f, at, errors);   // SCRUM-1284: shared with the model kind
        CheckSource(f, type, at, model, errors);
        ValidateNumbering(f, type, at, "compute", errors);   // SCRUM-1284: shared with the model kind
        RecordRollups.Validate(f, type, at, errors);   // SCRUM-35
        foreach (var bound in new[] { "min", "max" }) errors.Expect(f[bound], b => type is "number" or "decimal" && Number(b) is not null, $"{at}/{bound}", $"{bound} is a number, for a number or decimal field.");
        if (f["default"] is JsonValue d && name is not null && model.Field(name) is { } parsed && d.GetValueKind() != JsonValueKind.Null
            && EntityJson.Str(d) is not ("$now" or "$utcnow" or "$user") && EntityJson.Convert(parsed.ClrType, d) is EntityJson.NotConvertible)
            errors.WrongType($"{at}/default", "The default does not fit the type of the field.");
        errors.Expect(f["searchable"], IsYesNo, $"{at}/searchable", "searchable is true or false.");   // SCRUM-1233
        errors.Expect(f["sortable"], s => EntityJson.Str(s) is "asc" or "desc", $"{at}/sortable", "sortable is \"asc\" or \"desc\": the default sort of the grid.");
    }

    /// <summary>What the value of a field comes from: the target of a lookup, the list of a choice, the workflow of a status, or an expression (SCRUM-35).</summary>
    private static void CheckSource(JsonObject f, string type, string at, RecordType model, List<DefinitionFieldError> errors)
    {
        // SCRUM-1006: or a platform entity of the catalog, "entity:Department"; SCRUM-1302 (G-LK): or a model (m.x), read by the same engine through the registry
        if (type == "lookup" && (EntityJson.Str(f["target"]) is not { } target || !(RecordSql.IsTypeKey(target) || RecordEntityLookups.EntityTarget.IsMatch(target))))
            errors.Required($"{at}/target", "A lookup field names the record type or model (module.model) it points to, or entity:{Name} for a platform entity (target).");
        errors.Expect(f["target"], _ => type == "lookup", $"{at}/target", "target is for a lookup field.");
        if (type == "choice" && EntityJson.Str(f["list"]) is not { Length: > 0 and <= 80 })
            errors.Required($"{at}/list", "A choice field names its value list (list).");
        errors.Expect(f["list"], _ => type == "choice", $"{at}/list", "list is for a choice field.");
        errors.Expect(f["workflow"], w => type == "status" && EntityJson.Str(w) is not null, $"{at}/workflow", "workflow is the key of a workflow, for a status field.");
        if (f["compute"] is { } compute)
        {
            if (type is "lookup" or "file" or "status" or "user") errors.WrongType($"{at}/compute", "compute is for a text, number, decimal, date, datetime, bool or choice field.");
            else if (EntityJson.Str(compute) is not { } source || !ExpressionCompiler.TryCompile(source, out _, out _, RecordComputed.Roots))
                errors.Add(new($"{at}/compute", "invalid-expression", "Def_Err_Type", $"compute is an expression over values and settings: {(EntityJson.Str(compute) is null ? "a text" : "it does not compile")}."));
            else if (ComputedSettings.Asked(source) && f["settings"] is null)
                errors.Required($"{at}/settings", "The computed field reads settings, so it names the settings record type (settings).");
        }
        // SCRUM-1027: the settings record type of a computed field
        errors.Expect(f["settings"], _ => f["compute"] is not null, $"{at}/settings", "settings is for a computed field.");
        if (f["settings"] is { } settings) ComputedSettings.Check(settings, $"{at}/settings", model.Fields.Select(x => x.Name), errors);
    }

    public IReadOnlyList<DefinitionRef> References(string payloadJson)
    {
        if (JsonNode.Parse(payloadJson) is not JsonObject root || root["fields"] is not JsonArray fields) return [];
        var refs = new List<DefinitionRef>();
        foreach (var f in fields.OfType<JsonObject>())
        {
            // SCRUM-1302 (G-LK): a model target
            if (EntityJson.Str(f["target"]) is { } target && RecordEntityLookups.EntityName(target) is null) refs.Add(new(RecordSql.IsModel(target) ? SlugKinds.Model : "record-type", target, "lookup"));
            if (EntityJson.Str(f["workflow"]) is { } workflow) refs.Add(new("workflow", workflow, "status"));
            if (EntityJson.Str(f["list"]) is { } list) refs.Add(new("reference-data", list, "choice"));
        }
        return refs.Distinct().ToList();
    }

    /// <summary>The record type of a valid payload.</summary>
    public static RecordType Parse(string key, string payloadJson) => Parse(key, JsonNode.Parse(payloadJson) as JsonObject ?? []);

    /// <summary>A field of the payload; null without a name or a type.</summary>
    private static RecordField? FieldOf(JsonObject f)
    {
        if (EntityJson.Str(f["name"]) is not { } name || EntityJson.Str(f["type"]) is not { } type) return null;
        return new RecordField(name, type, WholeNumber(f["maxLength"]), On(f["multiline"]), WholeNumber(f["precision"]) ?? 18, WholeNumber(f["scale"]) ?? 2, On(f["required"]), On(f["unique"]),
            EntityJson.Str(f["target"]), EntityJson.Str(f["list"]), EntityJson.Str(f["workflow"]), f["default"]?.DeepClone(), Number(f["min"]), Number(f["max"]))
        {
            Title = ModelFieldLines.TitleOf(name, f),
            Compute = EntityJson.Str(f["compute"]),
            ComputeSettings = ComputedSettings.Parse(f["settings"]),
            Numbering = EntityJson.Str(f["numbering"]),
            Rollup = RecordRollups.Parse(f["rollup"]),
            Searchable = On(f["searchable"]),
            Sortable = EntityJson.Str(f["sortable"]),
        };
    }

    private static RecordType Parse(string key, JsonObject root)
    {
        var fields = (root["fields"] as JsonArray ?? []).OfType<JsonObject>().Select(FieldOf).OfType<RecordField>().ToList();
        var perms = root["permissions"] as JsonObject;
        var roles = root["roles"] as JsonObject;
        IReadOnlyCollection<string>? Roles(string k) => roles?[k] is JsonArray a ? a.Select(EntityJson.Str).OfType<string>().ToList() : null;
        string? Permission(string k) => EntityJson.Str(perms?[k]);
        return new RecordType(key, fields, EntityJson.Str(root["titleField"]), Permission("read"), Permission("create"), Permission("edit"), Permission("delete"), Roles("read"), Roles("write"))
        {
            RowAccess = RecordRowAccess.Parse(root["rowAccess"]),
            RowAccessDefaultAll = RecordRowAccess.DefaultAll(root["rowAccess"]),
            RowGrant = RecordRowAccess.ParseGrant(root["rowAccess"]),
            Rules = RecordRules.Parse(root["rules"]),
            Search = RecordSearch.Parse(root["search"], EntityJson.Str(root["titleField"])),
            Reminders = RecordReminders.Parse(root["reminders"]),
            ListPage = EntityJson.Str(root["listPage"]),
            UniqueRules = ParseUnique(root["unique"]),
            Defaults = root["defaults"]?.DeepClone() as JsonObject,   // SCRUM-1233
        };
    }

    /// <summary>SCRUM-1233: listPage is a path of this site; unique and defaults have the shape of an action's and name fields of the record type.</summary>
    private static void ValidateWriteRules(JsonObject root, RecordType model, List<DefinitionFieldError> errors)
    {
        ValidateListPage(root, errors);
        errors.Expect(root["defaults"], d => d is JsonObject, "/defaults", "defaults is an object: field to value.");
        foreach (var (name, _) in root["defaults"] as JsonObject ?? [])
            if (RecordFields.Of(model, name) is null) errors.UnknownField("/defaults", $"'{name}' is not a field of the record type.");
        ValidateUnique(root["unique"], model, errors);
    }

    /// <summary>SCRUM-1420: the same for a model.</summary>
    internal static void ValidateListPage(JsonObject root, List<DefinitionFieldError> errors)
    {
        if (root["listPage"] is { } page && !IsLocalPath(page))
            errors.Add(new("/listPage", "invalid-redirect", "Def_Err_Redirect", Both("listPage is a path of this site.", "listPage یک مسیر همین سایت است.")));
    }

    /// <summary>
    /// SCRUM-1233: the unique rules of a record type, <c>[ { fields, message, ignoreEmpty, where } ]</c>, each over fields (system columns included) of <paramref name="type"/>. SCRUM-1284: the model
    /// kind checks its root <c>unique</c> with the same rule, and a message names a model or a record type, in en and fa.
    /// </summary>
    internal static void ValidateUnique(JsonNode? node, RecordType type, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        var (en, fa) = type.IsModel ? ("model", "مدل") : ("record type", "نوع رکورد");
        if (node is not JsonArray unique) { errors.WrongType("/unique", Both("unique is a list of rules.", "unique فهرستی از قاعده‌هاست.")); return; }
        for (var i = 0; i < unique.Count; i++)
        {
            if (unique[i] is not JsonObject rule || EntityJson.Names(rule["fields"]).Count == 0)
            {
                errors.WrongType($"/unique/{i}", Both("A unique rule is { fields, message, ignoreEmpty, where }, with one field or more.", "قاعده‌ی یکتایی { fields, message, ignoreEmpty, where } است، با یک فیلد یا بیشتر."));
                continue;
            }
            foreach (var n in EntityJson.Names(rule["fields"]))
                if (RecordFields.Of(type, n) is null) errors.UnknownField($"/unique/{i}/fields", Both($"'{n}' is not a field of the {en}.", $"«{n}» فیلدی از این {fa} نیست."));
            errors.Expect(rule["where"], w => w is JsonObject, $"/unique/{i}/where", Both("where is an object: field to value.", "where یک شیء است: فیلد به مقدار."));
            if (rule["message"] is { } msg) RefusalTexts.Check(msg, $"/unique/{i}/message", ["values"], errors);
            errors.Expect(rule["ignoreEmpty"], IsYesNo, $"/unique/{i}/ignoreEmpty", Both("ignoreEmpty is true or false.", "ignoreEmpty درست یا نادرست است."));
            // SCRUM-1250 (wave 2, P22): (A, B) is the same pair as (B, A)
            if (rule["symmetric"] is { } sym && (!IsYesNo(sym) || EntityJson.Names(rule["fields"]).Count != 2))
                errors.Add(new($"/unique/{i}/symmetric", "wrong-fields", "Def_Err_Type", Both("symmetric is true or false, on a rule of exactly two fields.", "symmetric درست یا نادرست است، روی قاعده‌ای با دقیقاً دو فیلد.")));
        }
    }

    /// <summary>SCRUM-1284: a field's own <c>unique</c> (one field, empty values not compared) is true or false; the record type and the model kind check it alike.</summary>
    internal static void ValidateUniqueField(JsonObject field, string at, List<DefinitionFieldError> errors)
    {
        errors.Expect(field["unique"], IsYesNo, $"{at}/unique", Both("unique is true or false.", "unique درست یا نادرست است."));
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
        var pattern = EntityJson.Str(numbering);
        var fits = pattern is not null && (tokens ? RecordNumbering.ModelPattern.IsMatch(pattern) || RecordNumbers.IsComposed(pattern) : RecordNumbering.Pattern.IsMatch(pattern));
        if (type != "text" || !fits)
            errors.Add(new($"{at}/numbering", "invalid-pattern", "Def_Err_Pattern", Both("numbering is for a text field: fixed letters, digits and - / . _ with {yyyy} {jyyyy} {mm} {jmm}, ending with {seq:N} (N 1 to 9).", "numbering برای فیلد متنی است: حرف، رقم و - / . _ ثابت با {yyyy} {jyyyy} {mm} {jmm}، و در پایان {seq:N} (N از 1 تا 9).")));
        else if (field[computedBy] is not null) errors.Overlap($"{at}/numbering", Both("A field is computed or numbered, not both.", "یک فیلد یا محاسبه می‌شود یا شماره می‌گیرد، نه هر دو."));
    }

    /// <summary>SCRUM-1284: a definition message in en and then fa (every user-visible text is in both).</summary>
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
            if (definition is null) return null;
            var title = definition.TitleJson is { } json ? JsonSerializer.Deserialize<TranslatableText>(json, PemsJson.Options) : null;
            return ModelRecords.Parse(module, model, definition.PayloadJson) with { Title = title };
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
