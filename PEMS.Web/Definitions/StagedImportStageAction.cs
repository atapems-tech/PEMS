using PEMS.Application.Definitions;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Imports;
using PEMS.Application.Uploads;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary><c>record.import.stage</c>: stages an uploaded XLSX or CSV file into <c>staged-import-batch</c> and <c>staged-import-row</c>, preserving the raw
/// file + SHA-256 checksum, validating every row against the target <c>model</c>, and classifying duplicates without writing directly into the target
/// register. v2.</summary>
public sealed class StagedImportStageAction(IServiceScopeFactory scopes, IUploadGuard guard) : StagedImportAction(scopes, HandlerKey, StagedImportGate.Stage)
{
    public const string HandlerKey = "record.import.stage";
    public const string BatchRecordModel = "core.staged-import-batch";
    public const string RowRecordModel = "core.staged-import-row";
    public const int DefaultMaxRows = 5000;

    private static readonly Regex FolderRegex = new("^[a-z0-9][a-z0-9/_-]{0,60}$", RegexOptions.Compiled);

    internal static TranslatableText LockedFields => EngineText("stagedImport.youMayNotFillSome");

    public override async Task<bool> MayAsync(ActionInvocation invocation, CancellationToken ct)
    {
        using var scope = ActionScope.Open(Scopes);
        return invocation.Parameters is not { } p
            || await scope.ServiceProvider.GetRequiredService<RecordModelRegistry>().GetAsync(Str(p["model"]), ct) is not { } target
            || await StagedImportGate.MayAsync(scope.ServiceProvider, target, p, StagedImportGate.Stage, invocation.Roles, ct);
    }

    protected override void CheckGiven(JsonObject parameters, List<DefinitionFieldError> errors)
    {
        RecordFields.CheckKey(parameters, errors);
        if (string.IsNullOrWhiteSpace(Str(parameters["mappingVersion"])))
            errors.Required("/mappingVersion", "mappingVersion is required (e.g. npc-rev-08-v1).");
        // rows read from a text have no columns; Source to field (AVL), or field to aliases or to a 1-based number
        if (parameters["textRows"] is null || parameters["columns"] is not null) StagedImportProfile.CheckColumns(parameters["columns"], errors);
        RecordFields.CheckNames(EntityJson.Names(parameters["required"]), "/required", errors);
        StagedImportProfile.CheckIdentityKey(parameters["identityKey"], errors);   // names, { date } or { coalesce }
        if (parameters["contextMap"] is JsonObject context) RecordFields.CheckNames(context.Select(c => Str(c.Value) ?? ""), "/contextMap", errors);
        if (parameters["defaults"] is JsonObject defaults) RecordFields.CheckNames(defaults.Select(d => d.Key), "/defaults", errors);
        if (parameters["folder"] is { } folder && (Str(folder) is not { } name || !FolderRegex.IsMatch(name)))
            errors.Add(new("/folder", "invalid-folder", "Def_Err_Type", "folder must contain lower-case letters, digits, /, _ or -."));
        errors.ExpectRedirect(parameters);
        StagedImportProfile.Validate(parameters, errors);   // the v2 properties of the profile
    }

    public override async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
    {
        if (invocation.Parameters is not { } p) return ActionOutcome.Refused(NotSetUp);
        var fileField = Str(p["file"]) ?? "file";
        ActionOutcome Refused(TranslatableText text) => ActionOutcome.Refused(fileField, text);

        var file = invocation.Files?.FirstOrDefault(f => f.Field == fileField);
        if (file is null || file.Length == 0) return Refused(EngineText("stagedImport.chooseXlsxOrCsvFile"));
        var ext = UploadPolicy.ExtensionOf(file.FileName);
        var textRows = StagedImportTextRows.Spec.From(p);   // a profile that finds its rows in the text of a PDF
        if (textRows is not null && ext != StagedImportTextRows.Extension) return Refused(EngineText("stagedImport.choosePdfFile"));
        if (textRows is null && ext is not (".xlsx" or ".xlsm" or ".csv"))
            return Refused(EngineText("stagedImport.onlyXlsxXlsmOrCsv"));
        var kind = textRows is not null ? UploadProfile.Pdf : ext == ".csv" ? UploadProfile.Csv : UploadProfile.Spreadsheet;
        var check = await guard.CheckAsync(kind, file.FileName, file.ContentType, file.Length, file.Open, ct);
        if (!check.Ok) return Refused(EngineText("stagedImport.uploadedFileFailedSecurityValidation"));

        using var scope = ActionScope.Open(Scopes);
        var services = scope.ServiceProvider;
        var registry = services.GetRequiredService<RecordModelRegistry>();
        if (await registry.GetAsync(Str(p["model"]), ct) is not { } target || !await HasTypesAsync(registry, ct, BatchRecordModel, RowRecordModel))
            return ActionOutcome.Refused(NoTypes);
        // the gate MayAsync asks
        if (!await StagedImportGate.MayAsync(services, target, p, StagedImportGate.Stage, invocation.Roles, ct)) return ActionOutcome.Refused(MayNotImport);
        var (groupTypes, groupRefusal) = await GroupTypesAsync(registry, p, ct);   // the models of the repeated column blocks
        if (groupRefusal is not null) return ActionOutcome.Refused(groupRefusal);
        var reading = StagedImportReader.Options.From(p,
            target.Fields.Where(f => f.Type is "date" or "datetime").Select(f => f.Name).Concat(StagedImportRelations.DateCells(p, groupTypes)));
        // sheets.nameFrom
        if (StagedImportUse.SheetFrom(p, invocation.Values) is { } namedSheet) reading = reading with { SheetMode = "named", SheetName = namedSheet };
        // a column or form value may not fill a field the user may not write (its read and write roles)
        if (Locked(target, reading.Columns.Select(c => (string?)c.Field).Concat((p["contextMap"] as JsonObject ?? []).Select(c => Str(c.Value))),
            invocation.Roles)) return ActionOutcome.Refused(LockedFields);

        using var content = new MemoryStream();   // read once: the checksum, the stored copy and the rows are of the same bytes
        await using (var raw = file.Open()) await raw.CopyToAsync(content, ct);
        return await new StagedImportStageRun(services, invocation, p, fileField, target, groupTypes, reading, textRows, ct)
            .RunAsync(content.ToArray(), ext, check.FileName ?? UploadPolicy.SafeFileName(file.FileName));
    }

    /// <summary>A row with step errors becomes an error row (the profile's text for <c>invalid</c>, not included), keeping its other messages.</summary>
    internal static StagedImportClassifier.ClassifiedRow WithErrors(StagedImportClassifier.ClassifiedRow row, IEnumerable<ImportStepError> errors, JsonObject p)
    {
        var added = errors.Select(e => new StagedImportClassifier.Message(e.Field, "step", StagedImportClassifier.Levels.Error, Msg(e.En, e.Fa))).ToList();
        if (added.Count == 0) return row;
        return row with
        {
            Outcome = StagedImportClassifier.Outcomes.Invalid,
            Status = Str((p["statuses"] as JsonObject)?["invalid"]) ?? StagedImportClassifier.Outcomes.Invalid,
            Action = Str((p["actions"] as JsonObject)?["invalid"]) ?? "Reject",
            Level = StagedImportClassifier.Levels.Error,
            Include = false,
            Messages = [.. row.Messages, .. added],
        };
    }

    /// <summary>The rows each <c>lookups</c> field may resolve to: the active and inactive rows of the model its lookup field points to (or the lookup itself
    /// names), read with that model's own read right or the <c>permission</c> the lookup names (a user who may not read the list cannot import by its
    /// text).</summary>
    internal static async Task<(Dictionary<string, IReadOnlyList<StagedImportClassifier.LookupCandidate>>? Lookups,
        TranslatableText? Refusal)> LookupsAsync(IServiceProvider services, PEMSDbContext db,
        RecordModelRegistry registry, RecordModel target, IReadOnlyDictionary<string, RecordModel> groupTypes, JsonObject p,
            IReadOnlyDictionary<string, object?> context, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        var specs = Specs(p["lookups"], target, "");
        foreach (var (group, node) in p["groups"] as JsonObject ?? [])
            if (groupTypes.GetValueOrDefault(group) is { } groupType) specs.AddRange(Specs((node as JsonObject)?["lookups"], groupType, group + "."));
        if (specs.Count == 0) return (null, null);

        static TranslatableText Unreadable(string name)
            => EngineText("stagedImport.listFieldCannotReadImport", name);
        var result = new Dictionary<string, IReadOnlyList<StagedImportClassifier.LookupCandidate>>(StringComparer.Ordinal);
        foreach (var (key, type, name, spec) in specs)
        {
            if (StagedImportRows.FieldOf(type, name, spec) is not { Type: "lookup", Target: { } listKey }
                || await registry.GetAsync(listKey, ct) is not { } list) return (null, Unreadable(name));
            if (await RecordAccess.ReaderAsync(services, list, Str(spec[RecordAccess.Permission]), roles, ct) is null)
                return (null, EngineText("stagedImport.youMayNotReadList", name));
            if (await ListAsync(db, registry, list, spec, context, ct) is not { } candidates) return (null, Unreadable(name));
            result[key] = StagedImportUse.Normalised(candidates, spec);
        }
        return (result, null);
    }

    private static List<(string Key, RecordModel Type, string Name, JsonObject Spec)> Specs(JsonNode? lookups, RecordModel type, string prefix)
        => (lookups as JsonObject ?? []).Where(l => l.Value is JsonObject).Select(l => (prefix + l.Key, type, l.Key, (JsonObject)l.Value!)).ToList();

    /// <summary>The rows of <paramref name="list"/> a lookup can resolve to, within its <c>scope</c>; null when it names a field the list does not
    /// have.</summary>
    private static async Task<List<StagedImportClassifier.LookupCandidate>?> ListAsync(PEMSDbContext db, RecordModelRegistry registry, RecordModel list,
        JsonObject spec, IReadOnlyDictionary<string, object?> context, CancellationToken ct)
    {
        var (code, title, aliases, parent) = (Str(spec["code"]) ?? list.Field("code")?.Name, Str(spec["name"]) ?? list.Field(list.TitleField)?.Name,
            Str(spec["aliases"]), Str(spec["parent"]));
        var agree = StagedImportConfirm.AgreeNames(spec);
        if (StagedImportRows.ScopeOf(spec, n => context.GetValueOrDefault(n)) is not { } scope) return [];   // the line has no value for it: nothing to match
        if (await StagedImportRows.ReadAsync(db, list, new[] { "is-active", code, title, aliases, parent }.OfType<string>().Concat(agree), scope,
            ct) is not { } rows) return null;
        // parentCode { model, code, source }: the code of the parent row of each candidate (the parent is named by its text in another column of the file)
        var parentCodes = new Dictionary<int, string>();
        if (parent is not null && spec["parentCode"] is JsonObject above)
        {
            if (Str(above["code"]) is not { } parentCode || await registry.GetAsync(Str(above["model"]), ct) is not { } parents
                || await StagedImportRows.ReadAsync(db, parents, [parentCode], new Dictionary<string, object?>(), ct) is not { } read) return null;
            parentCodes = read.ToDictionary(r => RecordDb.IdOf(r), r => EntityJson.Show(r[parentCode]));
        }
        return rows.Select(r =>
        {
            string? Text(string? name) => name is null ? null : EntityJson.Show(r[name]);
            var parentId = parent is null ? null : RecordLookups.Id(r[parent]);
            return new StagedImportClassifier.LookupCandidate(RecordDb.IdOf(r), Text(code), Text(title),
                Text(aliases)?.Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                r["is-active"] is not false, parentId, parentId is { } known ? parentCodes.GetValueOrDefault(known) : null,
                StagedImportConfirm.AgreeValues(agree, r));
        }).ToList();
    }

    /// <summary>The model each group of the profile writes its child rows into (its <c>model</c>), or a refusal when one is not available.</summary>
    internal static async Task<(Dictionary<string, RecordModel> Types, TranslatableText? Refusal)> GroupTypesAsync(RecordModelRegistry registry, JsonObject p,
        CancellationToken ct)
    {
        var types = new Dictionary<string, RecordModel>(StringComparer.Ordinal);
        if (p["groups"] is not JsonObject groups) return (types, null);
        foreach (var (name, node) in groups)
        {
            if (node is not JsonObject g || g["model"] is null) continue;   // a group without a model has no type to read
            if (await registry.GetAsync(Str(g["model"]), ct) is not { } type)
                return (types, EngineText("stagedImport.recordTypeGroupNotAvailable", name));
            types[name] = type;
        }
        return (types, null);
    }

    /// <summary>The target rows that already hold an identity key (scoped by the context values), by that key.</summary>
    internal static async Task<Dictionary<string, StagedImportClassifier.ExistingTarget>> ExistingAsync(PEMSDbContext db, RecordModel targetType, JsonObject p,
        IReadOnlyDictionary<string, object?> scopeValues, CancellationToken ct)
    {
        var result = new Dictionary<string, StagedImportClassifier.ExistingTarget>(StringComparer.Ordinal);
        var matched = StagedImportUse.Matches(p);   // existing.match reads every target row, also one without a key or with a key another row holds
        if (p["identityKey"] is not JsonArray { Count: > 0 } && !matched) return result;
        // the action of the commit decides about the stored rows; the key tells a repeat in the file
        if (StagedImportRuns.ActionOf(p) is not null) return result;

        var parameters = new List<object?>();
        var filter = new RecordFilter(targetType, parameters);
        foreach (var (k, v) in scopeValues)
            if (v is not null && targetType.Field(k) is not null)
                filter.Add($"{RecordSql.Column(targetType, k)} = {filter.Param(v)}");
        var names = RecordFields.All(targetType);
        var rows = await RecordDb.RowsAsync(db,
            $"SELECT {string.Join(", ", names.Select(n => RecordSql.Column(targetType, n)))} FROM {RecordSql.Quoted(targetType.Key)}{filter.Sql};", parameters,
            names, ct);
        var stored = IdentityField(targetType);
        foreach (var r in rows)
        {
            var key = stored is not null ? r.GetValueOrDefault(stored) as string : StagedImportClassifier.IdentityKeyOf(p, r);
            var existingTarget = new StagedImportClassifier.ExistingTarget(Convert.ToInt32(r["id"], CultureInfo.InvariantCulture), r);
            if ((string.IsNullOrEmpty(key) || !result.TryAdd(key, existingTarget)) && matched)
                result[StagedImportUse.Unkeyed(existingTarget.Id)] = existingTarget;
        }
        return result;
    }

    /// <summary>The field that keeps a row's identity key; null when the target keeps none.</summary>
    public static string? IdentityField(RecordModel type) => type.Field("identity-key")?.Name;

    /// <summary>Whether one of <paramref name="names"/> is a field the user may not write.</summary>
    public static bool Locked(RecordModel type, IEnumerable<string?> names, IReadOnlyCollection<string> roles)
        => names.Any(n => n is not null && type.Field(n) is { } f && !f.CanWrite(roles));
}
