using PEMS.Application.Definitions;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Imports;
using PEMS.Application.Uploads;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// <c>record.import.stage</c> (SCRUM-1197): stages an uploaded XLSX or CSV file into <c>staged-import-batch</c> and <c>staged-import-row</c>,
/// preserving the raw file + SHA-256 checksum, validating every row against the target <c>recordType</c>, and classifying duplicates
/// without writing directly into the target register.
/// SCRUM-1305 (E2-A, IA3): v2. The file is read by <see cref="StagedImportReader"/> (sheets, header detection, aliases, dates) and the rows are classified by
/// <see cref="StagedImportClassifier"/> (lookups by text, legacy values, split rows, identity keys, in-file repeats, the existing-row mode, the pipeline's status texts);
/// the named steps of <c>hooks.parse</c> and <c>hooks.validate</c> run between; the stage writes the row and batch fields the review shows. Its parameters are the import
/// profile (<see cref="StagedImportProfile"/>). Without the new properties a profile stages exactly as before (the AVL stage).
/// </summary>
public sealed class StagedImportStageAction(IServiceScopeFactory scopes, IUploadGuard guard) : StagedImportAction(scopes, HandlerKey, StagedImportGate.Stage)
{
    public const string HandlerKey = "record.import.stage";
    public const string BatchRecordType = "staged-import-batch";
    public const string RowRecordType = "staged-import-row";
    public const int DefaultMaxRows = 5000;
    public const int AbsoluteMaxRows = 20000;

    private static readonly Regex FolderRegex = new("^[a-z0-9][a-z0-9/_-]{0,60}$", RegexOptions.Compiled);

    internal static TranslatableText LockedFields => Msg("You may not fill some of the imported fields.", "اجازه‌ی پر کردن برخی از فیلدهای ایمپورت را ندارید.");

    /// <summary>SCRUM-1283; SCRUM-1305: <c>permissions.stage</c>. The parameters of this action are the profile itself.</summary>
    public override async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(Scopes);
        return invocation.Parameters is not { } p || await scope.ServiceProvider.GetRequiredService<RecordTypeRegistry>().GetAsync(EntityJson.Str(p["recordType"]), ct) is not { } target
            || await StagedImportGate.MayAsync(scope.ServiceProvider, target, p, StagedImportGate.Stage, invocation.Roles, ct);
    }

    protected override void Check(JsonObject parameters, List<DefinitionFieldError> errors)
    {
        RecordFields.CheckKey(parameters, errors);
        if (string.IsNullOrWhiteSpace(EntityJson.Str(parameters["mappingVersion"]))) errors.Required("/mappingVersion", "mappingVersion is required (e.g. npc-rev-08-v1).");
        if (parameters["textRows"] is null || parameters["columns"] is not null) StagedImportProfile.CheckColumns(parameters["columns"], errors);   // SCRUM-1086: rows read from a text have no columns; SCRUM-1305: source to field (AVL), or field to aliases or to a 1-based number
        RecordFields.CheckNames(EntityJson.Names(parameters["required"]), "/required", errors);
        StagedImportProfile.CheckIdentityKey(parameters["identityKey"], errors);   // SCRUM-1305: names, { date } or { coalesce }
        if (parameters["contextMap"] is JsonObject context) RecordFields.CheckNames(context.Select(c => EntityJson.Str(c.Value) ?? ""), "/contextMap", errors);
        if (parameters["defaults"] is JsonObject defaults) RecordFields.CheckNames(defaults.Select(d => d.Key), "/defaults", errors);
        if (parameters["folder"] is { } folder && (EntityJson.Str(folder) is not { } name || !FolderRegex.IsMatch(name)))
            errors.Add(new("/folder", "invalid-folder", "Def_Err_Type", "folder must contain lower-case letters, digits, /, _ or -."));
        errors.ExpectRange(parameters["skipRows"], 0, 10, "/skipRows", "skipRows must be between 0 and 10.");
        errors.ExpectRange(parameters["maxRows"], 1, AbsoluteMaxRows, "/maxRows", $"maxRows must be between 1 and {AbsoluteMaxRows}.");
        errors.ExpectRedirect(parameters);
        StagedImportProfile.Validate(parameters, errors);   // SCRUM-1305: the v2 properties of the profile
    }

    public override async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (invocation.Parameters is not { } p) return ActionOutcome.Refused(NotSetUp);
        var fileField = EntityJson.Str(p["file"]) ?? "file";
        ActionOutcome Refused(string en, string fa) => ActionOutcome.Refused(fileField, Msg(en, fa));

        var file = invocation.Files?.FirstOrDefault(f => f.Field == fileField);
        if (file is null || file.Length == 0) return Refused("Choose an .xlsx or .csv file.", "یک فایل اکسل (.xlsx) یا CSV انتخاب کنید.");
        var ext = UploadPolicy.ExtensionOf(file.FileName);
        var textRows = StagedImportTextRows.Spec.From(p);   // SCRUM-1086: a profile that finds its rows in the text of a PDF
        if (textRows is not null && ext != StagedImportTextRows.Extension) return Refused("Choose a PDF file.", "یک فایل PDF انتخاب کنید.");
        if (textRows is null && ext is not (".xlsx" or ".xlsm" or ".csv"))
            return Refused("Only .xlsx, .xlsm or .csv files are accepted for staged import.", "فقط فایل‌های اکسل (.xlsx) یا CSV برای ایمپورت مرحله‌ای پذیرفته می‌شوند.");
        var kind = textRows is not null ? UploadProfile.Pdf : ext == ".csv" ? UploadProfile.Csv : UploadProfile.Spreadsheet;
        var check = await guard.CheckAsync(kind, file.FileName, file.ContentType, file.Length, file.Open, ct);
        if (!check.Ok) return Refused("The uploaded file failed security validation.", "فایل بارگذاری‌شده در بررسی امنیتی رد شد.");

        using var scope = ActionScope.Open(Scopes);
        var services = scope.ServiceProvider;
        var registry = services.GetRequiredService<RecordTypeRegistry>();
        if (await registry.GetAsync(EntityJson.Str(p["recordType"]), ct) is not { } target || !await HasTypesAsync(registry, ct, BatchRecordType, RowRecordType)) return ActionOutcome.Refused(NoTypes);
        if (!await StagedImportGate.MayAsync(services, target, p, StagedImportGate.Stage, invocation.Roles, ct)) return ActionOutcome.Refused(MayNotImport);   // SCRUM-1283: the gate MayAsync asks
        // SCRUM-1305: a profile that commits at once (commit.auto) needs the commit right as well
        if (StagedImportCommit.Options.From(p).Auto && !await StagedImportGate.MayAsync(services, target, p, StagedImportGate.Commit, invocation.Roles, ct)) return ActionOutcome.Refused(MayNotCommit);
        var (groupTypes, groupRefusal) = await GroupTypesAsync(registry, p, ct);   // SCRUM-1250 (wave 2, E1-a): the record types of the repeated column blocks
        if (groupRefusal is not null) return ActionOutcome.Refused(groupRefusal);
        var reading = StagedImportReader.Options.From(p, target.Fields.Where(f => f.Type is "date" or "datetime").Select(f => f.Name).Concat(StagedImportRelations.DateCells(p, groupTypes)));
        if (StagedImportUse.SheetFrom(p, invocation.Values) is { } namedSheet) reading = reading with { SheetMode = "named", SheetName = namedSheet };   // SCRUM-1250 (ERP round 1): sheets.nameFrom
        // SCRUM-1263, SCRUM-1260: a column or form value may not fill a field the user may not write (its read and write roles)
        if (Locked(target, reading.Columns.Select(c => (string?)c.Field).Concat((p["contextMap"] as JsonObject ?? []).Select(c => EntityJson.Str(c.Value))), invocation.Roles)) return ActionOutcome.Refused(LockedFields);

        using var content = new MemoryStream();   // read once: the checksum, the stored copy and the rows are of the same bytes
        await using (var raw = file.Open()) await raw.CopyToAsync(content, ct);
        return await new StagedImportStageRun(services, invocation, p, fileField, target, groupTypes, reading, textRows, ct).RunAsync(content.ToArray(), ext, check.FileName ?? UploadPolicy.SafeFileName(file.FileName));
    }

    /// <summary>SCRUM-1305: a row with step errors becomes an error row (the profile's text for <c>invalid</c>, not included), keeping its other messages.</summary>
    internal static StagedImportClassifier.ClassifiedRow WithErrors(StagedImportClassifier.ClassifiedRow row, IEnumerable<ImportStepError> errors, JsonObject p)
    {
        var added = errors.Select(e => new StagedImportClassifier.Message(e.Field, "step", StagedImportClassifier.Levels.Error, StagedImportSteps.Text(e))).ToList();
        if (added.Count == 0) return row;
        return row with
        {
            Outcome = StagedImportClassifier.Outcomes.Invalid,
            Status = EntityJson.Str((p["statuses"] as JsonObject)?["invalid"]) ?? StagedImportClassifier.Outcomes.Invalid,
            Action = EntityJson.Str((p["actions"] as JsonObject)?["invalid"]) ?? "Reject",
            Level = StagedImportClassifier.Levels.Error,
            Include = false,
            Messages = [.. row.Messages, .. added],
        };
    }

    /// <summary>
    /// SCRUM-1305: the rows each <c>lookups</c> field may resolve to: the active and inactive rows of the record type or model its lookup field points to, read with that type's own
    /// read right (a user who may not read the list cannot import by its text). <c>code</c> (default the field <c>code</c>), <c>name</c> (default the title field), <c>aliases</c>
    /// (a text field, values separated by , ; or a new line) and <c>parent</c> (for <c>within</c>) name its fields.
    /// SCRUM-1250 (wave 2, E1-a, E1-b): a lookup of a group (a repeated column block) is read for the group's record type under the key <c>group.field</c>; a lookup field that points to a platform
    /// entity (<c>entity:Name</c>) is read from the catalog entity with the profile's own permission (<see cref="StagedImportEntities"/>), by the entity properties <c>code</c>, <c>name</c>, <c>aliases</c>,
    /// <c>parent</c> and the <c>scope</c> (entity property to a context field).
    /// </summary>
    internal static async Task<(Dictionary<string, IReadOnlyList<StagedImportClassifier.LookupCandidate>>? Lookups, TranslatableText? Refusal)> LookupsAsync(IServiceProvider services, PEMSDbContext db,
        RecordTypeRegistry registry, RecordType target, IReadOnlyDictionary<string, RecordType> groupTypes, JsonObject p, IReadOnlyDictionary<string, object?> context, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        var specs = Specs(p["lookups"], target, "");
        foreach (var (group, node) in p["groups"] as JsonObject ?? [])
            if (groupTypes.GetValueOrDefault(group) is { } groupType) specs.AddRange(Specs((node as JsonObject)?["lookups"], groupType, group + "."));
        if (specs.Count == 0) return (null, null);

        static TranslatableText Unreadable(string name) => Msg($"The list of the field {name} cannot be read for the import.", $"فهرست فیلد {name} برای ایمپورت خوانده نمی‌شود.");
        var result = new Dictionary<string, IReadOnlyList<StagedImportClassifier.LookupCandidate>>(StringComparer.Ordinal);
        var entities = new StagedImportEntities(db, services.GetRequiredService<EntityCatalog>());
        foreach (var (key, type, name, spec) in specs)
        {
            var field = StagedImportEntities.FieldOf(type, name, spec);   // a lookup the profile names without a field of the target (entity) is read as a platform entity
            if (field is not { Type: "lookup", Target: { } listKey }) return (null, Unreadable(name));
            if (RecordEntityLookups.EntityName(listKey) is not null)
            {
                if (entities.Problem(field, spec) is not null || await entities.CandidatesAsync(field, spec, context, ct) is not { } candidates) return (null, Unreadable(name));
                result[key] = StagedImportUse.Normalised(candidates, spec);
                continue;
            }
            if (await registry.GetAsync(listKey, ct) is not { } list) return (null, Unreadable(name));
            if (!await RecordAccess.CanReadAsync(services, list, roles, ct)) return (null, Msg($"You may not read the list of the field {name}.", $"اجازه‌ی خواندن فهرست فیلد {name} را ندارید."));
            if (StagedImportConfirm.AgreeNames(spec).Any(n => list.Field(n) is null)) return (null, Unreadable(name));
            result[key] = StagedImportUse.Normalised(await ListAsync(db, list, spec, ct), spec);
        }
        return (result, null);
    }

    private static List<(string Key, RecordType Type, string Name, JsonObject Spec)> Specs(JsonNode? lookups, RecordType type, string prefix)
        => (lookups as JsonObject ?? []).Where(l => l.Value is JsonObject).Select(l => (prefix + l.Key, type, l.Key, (JsonObject)l.Value!)).ToList();

    /// <summary>The rows of a list as the candidates of a lookup.</summary>
    private static async Task<List<StagedImportClassifier.LookupCandidate>> ListAsync(PEMSDbContext db, RecordType list, JsonObject spec, CancellationToken ct)
    {
        string? Named(string key, string? fallback) => (EntityJson.Str(spec[key]) ?? fallback) is { } name && list.Field(name) is not null ? name : null;
        var (code, title, aliases, parent) = (Named("code", "code"), Named("name", list.TitleField), Named("aliases", null), Named("parent", null));
        var (id, active) = (RecordSql.SystemName(list, "id"), RecordSql.SystemName(list, "isActive"));
        var agree = StagedImportConfirm.AgreeNames(spec);
        var names = new[] { id, active, code, title, aliases, parent }.Concat(agree).OfType<string>().Distinct().ToList();
        var rows = await RecordDb.RowsAsync(db, $"SELECT {string.Join(", ", names.Select(n => RecordSql.Column(list, n)))} FROM {RecordSql.Quoted(list.Key)};", [], names, ct);
        return rows.Select(r => new StagedImportClassifier.LookupCandidate(
            Convert.ToInt32(r[id], CultureInfo.InvariantCulture),
            code is null ? null : EntityJson.Show(r[code]),
            title is null ? null : EntityJson.Show(r[title]),
            aliases is null ? null : EntityJson.Show(r[aliases]).Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            r[active] is not false,
            parent is not null && r[parent] is { } above ? Convert.ToInt32(above, CultureInfo.InvariantCulture) : null,
            Compared: StagedImportConfirm.AgreeValues(agree, r))).ToList();
    }

    /// <summary>SCRUM-1250 (wave 2, E1-a): the record type each group of the profile writes its child rows into (its <c>recordType</c>), or a refusal when one is not available.</summary>
    internal static async Task<(Dictionary<string, RecordType> Types, TranslatableText? Refusal)> GroupTypesAsync(RecordTypeRegistry registry, JsonObject p, CancellationToken ct)
    {
        var types = new Dictionary<string, RecordType>(StringComparer.Ordinal);
        if (p["groups"] is not JsonObject groups) return (types, null);
        foreach (var (name, node) in groups)
        {
            if (node is not JsonObject g || g["recordType"] is null) continue;   // a group without a record type has no type to read
            if (await registry.GetAsync(EntityJson.Str(g["recordType"]), ct) is not { } type)
                return (types, Msg($"The record type of the group {name} is not available.", $"نوع رکورد گروه {name} در دسترس نیست."));
            types[name] = type;
        }
        return (types, null);
    }

    /// <summary>
    /// SCRUM-1305: the target rows that already hold an identity key (scoped by the context values, as before), by that key: the stored identity field when the target keeps one,
    /// else the profile's <c>identityKey</c> worked out the way the classifier keys a staged row (<see cref="StagedImportClassifier.IdentityKeyOf"/>).
    /// </summary>
    internal static async Task<Dictionary<string, StagedImportClassifier.ExistingTarget>> ExistingAsync(PEMSDbContext db, RecordType targetType, JsonObject p, IReadOnlyDictionary<string, object?> scopeValues, CancellationToken ct)
    {
        var result = new Dictionary<string, StagedImportClassifier.ExistingTarget>(StringComparer.Ordinal);
        var matched = StagedImportUse.Matches(p);   // SCRUM-1250 (ERP round 1): existing.match reads every target row, also one without a key or with a key another row holds
        if (p["identityKey"] is not JsonArray { Count: > 0 } && !matched) return result;
        if (StagedImportRuns.ActionOf(p) is not null) return result;   // SCRUM-1350: the action of the commit decides about the stored rows; the key tells a repeat in the file

        var parameters = new List<object?>();
        var filter = new RecordFilter(targetType, parameters);
        foreach (var (k, v) in scopeValues)
            if (v is not null && targetType.Field(k) is not null)
                filter.Add($"{RecordSql.Column(targetType, k)} = {filter.Param(v)}");
        var names = RecordFields.All(targetType);
        var rows = await RecordDb.RowsAsync(db, $"SELECT {string.Join(", ", names.Select(n => RecordSql.Column(targetType, n)))} FROM {RecordSql.Quoted(targetType.Key)}{filter.Sql};", parameters, names, ct);
        var idName = RecordSql.SystemName(targetType, "id");
        var stored = IdentityField(targetType);
        foreach (var r in rows)
        {
            var key = stored is not null ? r.GetValueOrDefault(stored) as string : StagedImportClassifier.IdentityKeyOf(p, r);
            var existingTarget = new StagedImportClassifier.ExistingTarget(Convert.ToInt32(r[idName], CultureInfo.InvariantCulture), r);
            if ((string.IsNullOrEmpty(key) || !result.TryAdd(key, existingTarget)) && matched) result[StagedImportUse.Unkeyed(existingTarget.Id)] = existingTarget;
        }
        return result;
    }

    /// <summary>SCRUM-1260: the field that keeps a row's identity key: <c>identityKey</c> of a record type, <c>identity-key</c> of a model (slugs); null when the target keeps none.</summary>
    public static string? IdentityField(RecordType type) => (type.Field("identityKey") ?? type.Field("identity-key"))?.Name;

    /// <summary>SCRUM-1263: whether one of <paramref name="names"/> is a field the user may not write.</summary>
    public static bool Locked(RecordType type, IEnumerable<string?> names, IReadOnlyCollection<string> roles)
        => names.Any(n => n is not null && type.Field(n) is { } f && !f.CanWrite(roles));
}
