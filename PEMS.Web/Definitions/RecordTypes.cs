using System.Globalization;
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
    public string Named(string language) => Str((Title as JsonObject)?[language]) is { Length: > 0 } title ? title : Name;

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

    /// <summary>The field or template of its target that labels a lookup in the lists, the detail and the options (<c>{first-name} {last-name}</c>); null: the title of the target.</summary>
    public string? TargetLabel { get; init; }

    /// <summary>SCRUM-1250 (E6b): the <see cref="TargetLabel"/> and the choices of a lookup are read with the read right of its model (<c>"labelWith": "model"</c>, <see cref="ModelLabelWith"/>).</summary>
    public bool LabelByModel { get; init; }

    /// <summary>
    /// SCRUM-1302 (E1-A1, "parent exists and is active"): a model lookup with <c>"requireActive": true</c> must point to a row that exists and is active when its value is set or changed
    /// (<see cref="RecordWrites.LookupProblem"/>); a value left as it is keeps a parent deactivated later. Record types do not have it.
    /// </summary>
    public bool RequireActive { get; init; }
    /// <summary>SCRUM-1250 (wave 2): <c>"mustExist": { "where": { "is-active": true }, "message": { "fa": "...", "en": "..." } }</c> on a lookup: the row a new or changed value
    /// points to must exist and hold the where values, else the save is refused with the message (<see cref="RecordWrites.Holds"/>). A value left as it is is kept.</summary>
    public System.Text.Json.Nodes.JsonObject? MustExist { get; init; }

    /// <summary>The targets of a polymorphic reference (models m.x; <see cref="ModelReferences"/>); null for every other field.</summary>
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

    /// <summary>SCRUM-1233: unique rules of the record type, the shape of an action's <c>unique</c> (<c>{ fields, message, ignoreEmpty, whenChanged, where }</c>); every record write checks them, after the field-level unique.</summary>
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

    /// <summary>The fields of a model with fixed access that another model may show as the label of its lookup (<c>fixed.labels</c>).</summary>
    public IReadOnlyList<string> FixedLabels { get; init; } = [];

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
