using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Application.Imports;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1111 (ERP finish B3, generic engine): the parts of the staged import for a file whose lines form a tree and carry one related row each (a structure with its holders). All of it is data of
// the import profile (the parameters of record.import.stage); no module, model, table or field name is known here.
//   lookups.<field>.missing: "file"              a lookup to the target itself whose text no saved row has may name another line of the same file (by the lookup's code field): the commit sets the
//                                                field after every line is written. The stage refuses a text that neither has, and a chain (the saved rows with the lines over them) that closes.
//   refuse: [ { when, message } ]                a line that is an error; roots values (the converted line) and existing (the saved record of its key, empty for a new one).
//   groups.<name>.cells: { field: cell }         one child row made of the line's own cells instead of a repeated block of columns (no start and fields; emptyWhen, derive and lookups as in a block).
//   groups.<name>.refuse                         as refuse, over the child: roots values and cells (its texts).
//   groups.<name>.onCreate: { field: template }  values a NEW child takes when it has none.
//   groups.<name>.existing: { where, match, keepWhenBlank, message }   the saved child of the line's record that holds where: with the same match fields it is updated, with others the line is refused.
//   groups.<name>.fromRepeat: true                                    SCRUM-1385: a line without a child takes the one a later line with the same identity key names.
//   groups.<name>.uniqueRows: [ { fields, where, message } ]           the unique rules of record.create, asked for every child the commit writes (so also between two lines of the file).
//   permissions.roles: [ role ]                  only these roles use the import, whatever the target's rights are; a verb without its own permission is then theirs.
//   template.references: [ { name, source, columns: [ { field, header } ] } ]   sheets of the template filled from data sources, read with the user's own rights.
public static class StagedImportRelations
{
    public const string File = "file";
    private static TranslatableText Msg(string en, string fa) => TranslatableText.Of(("en", en), ("fa", fa));

    // ---- a lookup to another line of the file

    public static bool InFile(JsonNode? lookup) => EntityJson.Str((lookup as JsonObject)?["missing"]) == File;

    private static string CodeOf(JsonNode? lookup) => EntityJson.Str((lookup as JsonObject)?["code"]) ?? "code";

    /// <summary>The texts of a staged row the commit creates a row for, without the ones that name a line of the file; those come second.</summary>
    public static (IReadOnlyDictionary<string, string>? Creates, IReadOnlyDictionary<string, string> Lines) Split(JsonObject? lookups, IReadOnlyDictionary<string, string>? creates)
    {
        if (creates is null) return (null, new Dictionary<string, string>());
        var lines = creates.Where(c => InFile(lookups?[c.Key])).ToDictionary(c => c.Key, c => c.Value, StringComparer.Ordinal);
        var rest = creates.Where(c => !lines.ContainsKey(c.Key)).ToDictionary(c => c.Key, c => c.Value, StringComparer.Ordinal);
        return (rest.Count > 0 ? rest : null, lines);
    }

    private static string Key(object? value) => EntityJson.Show(RecordValues.Shown(value)).Trim().ToUpperInvariant();

    /// <summary>
    /// The lines whose in-file lookup names nothing, or whose chain closes. Pure. The chain of a line is the saved chain with every line of the file laid over it; a saved row without a code ends it.
    /// </summary>
    public static IReadOnlyList<ImportStepError> LineErrors(JsonObject profile, IReadOnlyList<StagedImportClassifier.ClassifiedRow> rows, IEnumerable<StagedImportClassifier.ExistingTarget> existing)
    {
        var errors = new List<ImportStepError>();
        var saved = existing.ToList();
        foreach (var (field, lookup) in (profile["lookups"] as JsonObject ?? []).Where(l => InFile(l.Value)))
        {
            var code = CodeOf(lookup);
            var codeOf = saved.GroupBy(e => e.Id).ToDictionary(g => g.Key, g => Key(g.First().Values.GetValueOrDefault(code)));
            string? Saved(object? id) => id is null || !int.TryParse(Key(id), NumberStyles.None, CultureInfo.InvariantCulture, out var number) || codeOf.GetValueOrDefault(number) is not { Length: > 0 } key ? null : key;
            var next = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var row in saved) if (Key(row.Values.GetValueOrDefault(code)) is { Length: > 0 } own) next[own] = Saved(row.Values.GetValueOrDefault(field));

            var lines = rows.Where(r => r.Include).Select(r => Key(r.Values.GetValueOrDefault(code))).Where(k => k.Length > 0).ToHashSet(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                if (Key(row.Values.GetValueOrDefault(code)) is not { Length: > 0 } own || !(row.Values.ContainsKey(field) || row.Creates?.ContainsKey(field) == true)) continue;
                next[own] = row.Creates?.GetValueOrDefault(field) is { } text ? Key(text) : Saved(row.Values.GetValueOrDefault(field));
            }
            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                if (row.Level == StagedImportClassifier.Levels.Error) continue;
                void Add(string en, string fa) => errors.Add(new ImportStepError(i + 1, row.SourceRowNumber, field, en, fa));
                if (row.Creates?.GetValueOrDefault(field) is { } named && !lines.Contains(Key(named)))
                {
                    Add($"'{named}' was not found, neither saved nor in the file.", $"«{named}» پیدا نشد؛ نه در داده‌های ثبت‌شده و نه در فایل.");
                    continue;
                }
                var own = Key(row.Values.GetValueOrDefault(code));
                if (own.Length == 0) continue;
                var seen = new HashSet<string>(StringComparer.Ordinal) { own };
                for (var at = next.GetValueOrDefault(own); at is not null; at = next.GetValueOrDefault(at))
                    if (!seen.Add(at)) { Add($"The chain of '{EntityJson.Show(row.Values.GetValueOrDefault(code))}' contains a cycle.", $"زنجیره‌ی «{EntityJson.Show(row.Values.GetValueOrDefault(code))}» دور دارد."); break; }
            }
        }
        return errors;
    }

    /// <summary>At the commit, after every line is written: the row of the target with the code a line named.</summary>
    internal static async Task<int?> LineIdAsync(PEMSDbContext db, RecordType target, JsonObject? lookups, string field, string text, CancellationToken ct)
        => target.Field(CodeOf(lookups?[field])) is not { } code ? null
            : await RecordDb.ScalarAsync(db, $"SELECT TOP 1 {RecordSql.Sys(target, "id")} FROM {RecordSql.Quoted(target.Key)} WHERE {RecordSql.Column(target, code.Name)} = @p0 ORDER BY {RecordSql.Sys(target, "id")};", [text.Trim()], ct) is { } id and not DBNull
                ? Convert.ToInt32(id, CultureInfo.InvariantCulture) : null;

    // ---- refusals

    /// <summary>The first refusal of <paramref name="rules"/> that holds; the roots are rows whose dates are texts.</summary>
    public static TranslatableText? Refused(JsonNode? rules, params (string Root, IReadOnlyDictionary<string, object?>? Row)[] roots)
        => rules is null ? null : RecordPosting.Refused(rules, roots.ToDictionary(r => r.Root,
            r => (object?)(r.Row ?? new Dictionary<string, object?>()).ToDictionary(v => v.Key, v => RecordValues.Shown(v.Value), StringComparer.Ordinal), StringComparer.Ordinal), DateTime.Now);

    // ---- one child row from the cells of the line

    /// <summary>The texts of the child a group makes of the line's cells (an empty cell is an empty text, so an update clears it): none when every <c>emptyWhen</c> field is empty; <c>derive</c> is worked out by the caller.</summary>
    public static IReadOnlyList<IReadOnlyDictionary<string, string>> Cells(JsonObject group, IReadOnlyDictionary<string, string?> line)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (field, cell) in group["cells"] as JsonObject ?? [])
            values[field] = line.GetValueOrDefault(EntityJson.Str(cell) ?? "")?.Trim() ?? "";
        var needs = EntityJson.Names(group["emptyWhen"]);
        return values.Values.All(v => v.Length == 0) || needs.Count > 0 && needs.All(n => string.IsNullOrEmpty(values.GetValueOrDefault(n))) ? [] : [values];
    }

    /// <summary>The cells that fill a date of a child, so the reader reads them as dates.</summary>
    public static IEnumerable<string> DateCells(JsonObject profile, IReadOnlyDictionary<string, RecordType> types)
        => (profile["groups"] as JsonObject ?? []).Where(g => types.ContainsKey(g.Key)).SelectMany(g => (g.Value?["cells"] as JsonObject ?? [])
            .Where(c => types[g.Key].Field(c.Key)?.Type is "date" or "datetime").Select(c => EntityJson.Str(c.Value)).OfType<string>());

    // ---- the saved child of a line

    private static bool Same(object? before, object? after)
        => before is DateTime b && after is DateTime a && a.TimeOfDay == TimeSpan.Zero ? b.Date == a : string.Equals(Key(before), Key(after), StringComparison.Ordinal);

    /// <summary>What an existing child takes from the file: null when it is another child (its match fields differ), else its changes; a blank cell clears, unless the field is kept. Pure.</summary>
    public static Dictionary<string, object?>? ChildChanges(JsonObject existing, IReadOnlyDictionary<string, object?> saved, IReadOnlyDictionary<string, object?> values)
    {
        var match = EntityJson.Names(existing["match"]);
        if (match.Any(m => !Same(saved.GetValueOrDefault(m), values.GetValueOrDefault(m)))) return null;
        var keep = EntityJson.Names(existing["keepWhenBlank"]);
        var changes = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (name, value) in values)
        {
            if (match.Contains(name) || Same(saved.GetValueOrDefault(name), value) || keep.Contains(name) && value is null or "") continue;
            changes[name] = value;
        }
        return changes;
    }

    /// <summary>The saved child rows of the record <paramref name="parentId"/> that hold the group's <c>existing.where</c>.</summary>
    internal static async Task<List<Dictionary<string, object?>>> SavedChildrenAsync(IServiceProvider services, PEMSDbContext db, RecordType child, string link, int parentId, JsonObject existing, string? userName, CancellationToken ct)
    {
        var parameters = new List<object?>();
        var filter = new RecordFilter(child, parameters);
        filter.Add($"{RecordSql.Column(child, link)} = {filter.Param(parentId)}");
        filter.Fixed(await RecordWhere.PrepareAsync(services, filter, child, existing["where"] as JsonObject, null, ct), userName);
        var names = RecordFields.All(child);
        return await RecordDb.RowsAsync(db, $"SELECT {string.Join(", ", names.Select(n => RecordSql.Column(child, n)))} FROM {RecordSql.Quoted(child.Key)}{filter.Sql} ORDER BY {RecordSql.Sys(child, "id")};", parameters, names, ct);
    }

    // ---- who uses the import

    /// <summary>The roles the profile names (<c>permissions.roles</c>), or null.</summary>
    public static IReadOnlyList<string>? Roles(JsonObject? profile) => (profile?["permissions"] as JsonObject)?["roles"] is JsonArray roles ? EntityJson.Names(roles) : null;

    /// <summary>False when the profile names roles and the user has none of them.</summary>
    public static bool RolesAllow(JsonObject? profile, IReadOnlyCollection<string> roles)
        => Roles(profile) is not { } named || named.Any(n => roles.Contains(n, StringComparer.OrdinalIgnoreCase));

    // ---- the reference sheets of the template

    /// <summary>One filled sheet of a template.</summary>
    public sealed record Sheet(string Name, IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<string>> Rows);

    internal static async Task<IReadOnlyList<Sheet>> ReferencesAsync(IServiceProvider services, JsonObject profile, ActionInvocation invocation, CancellationToken ct)
    {
        var sheets = new List<Sheet>();
        var specs = ((profile["template"] as JsonObject)?["references"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        if (specs.Count == 0) return sheets;
        var executor = services.GetRequiredService<DataSourceExecutor>();
        foreach (var spec in specs)
        {
            var columns = (spec["columns"] as JsonArray ?? []).OfType<JsonObject>().Select(c => (Field: EntityJson.Str(c["field"]) ?? "", Header: EntityJson.Str(c["header"]) ?? "")).ToList();
            var rows = new List<IReadOnlyList<string>>();
            for (var page = 1; ; page++)
            {
                var query = new List<KeyValuePair<string, string?>> { new("pageSize", GridRequest.MaxPageSize.ToString(CultureInfo.InvariantCulture)), new("page", page.ToString(CultureInfo.InvariantCulture)) };
                var result = await executor.QueryAsync(EntityJson.Str(spec["source"])!, query, invocation.Culture, invocation.Roles, invocation.UserName, "core", ct);
                if (result.Status != DataStatus.Ok || result.Items is not { } items) break;   // a source the user may not read leaves its sheet with the headers only
                rows.AddRange(items.Select(GridRows.Of).Select(r => (IReadOnlyList<string>)columns.Select(c => r.GetValueOrDefault(c.Field) switch { true => "Yes", false => "No", var v => EntityJson.Show(v) }).ToList()));
                if (items.Count == 0 || rows.Count >= result.Total || rows.Count >= StagedImportStageAction.AbsoluteMaxRows) break;
            }
            sheets.Add(new Sheet(EntityJson.Str(spec["name"]) ?? "", columns.Select(c => c.Header).ToList(), rows));
        }
        return sheets;
    }

    // ---- the start check

    private static readonly CatalogInputs ExistingProperties = CatalogInputs.Of("import.profile.group.existing"), ReferenceProperties = CatalogInputs.Of("import.profile.reference");

    private static void Rules(JsonNode? node, string at, List<DefinitionFieldError> errors, params string[] roots)
    {
        if (node is null) return;
        if (node is not JsonArray { Count: > 0 } rules) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "refuse is a list of { when, message }.")); return; }
        for (var i = 0; i < rules.Count; i++)
        {
            if (rules[i] is not JsonObject rule || EntityJson.Str(rule["when"]) is not { } when) { errors.Add(new($"{at}/{i}/when", "required", "Def_Err_Required", "A refusal needs a condition.")); continue; }
            if (!PEMS.Application.Expressions.ExpressionCompiler.TryCompile(when, out _, out var problem, roots)) errors.Add(new($"{at}/{i}/when", problem!.Code, "Def_Err_Expression", problem.Message));
            DataSourceDefinitionKind.CheckLabel(rule["message"], $"{at}/{i}/message", errors);
        }
    }

    public static void Validate(JsonObject p, List<DefinitionFieldError> errors)
    {
        Rules(p["refuse"], "/refuse", errors, "values", "existing");
        foreach (var (name, node) in p["groups"] as JsonObject ?? [])
        {
            if (node is not JsonObject g) continue;
            var at = "/groups/" + name;
            Rules(g["refuse"], at + "/refuse", errors, "values", "cells");
            if (g["cells"] is { } cells && (cells is not JsonObject { Count: > 0 } map || map.Any(c => string.IsNullOrWhiteSpace(EntityJson.Str(c.Value))))) errors.Add(new(at + "/cells", "wrong-type", "Def_Err_Type", "cells maps a field of the child to a cell of the line (a name of columns)."));
            if (g["cells"] is not null && g["recordType"] is null) errors.Add(new(at + "/recordType", "required", "Def_Err_Required", "A child made of the line's cells names its record type."));
            if (g["onCreate"] is { } onCreate && onCreate is not JsonObject) errors.Add(new(at + "/onCreate", "wrong-type", "Def_Err_Type", "onCreate maps a field of the child to its value."));
            if (g["uniqueRows"] is { } unique && (unique is not JsonArray list || list.Any(u => u is not JsonObject rule || EntityJson.Names(rule["fields"]).Count == 0))) errors.Add(new(at + "/uniqueRows", "wrong-type", "Def_Err_Type", "uniqueRows is a list of { fields, where, message }."));
            if (StagedImportChildren.Problem(p, g) is { } tallyProblem) errors.Add(new(at + "/" + StagedImportChildren.Tally, "wrong-type", "Def_Err_Type", tallyProblem));
            if (g["existing"] is not { } existing) continue;
            if (existing is not JsonObject e || EntityJson.Names(e["match"]).Count == 0) { errors.Add(new(at + "/existing", "wrong-type", "Def_Err_Type", "existing is { where, match, keepWhenBlank, message }.")); continue; }
            foreach (var extra in ExistingProperties.Unknown(e)) errors.Add(new($"{at}/existing/{extra}", "unknown-property", "Def_Err_UnknownProperty", $"'{extra}' is not a part of existing."));
            if (e["where"] is { } where && (where is not JsonObject || !RecordFilter.IsWhere(where))) errors.Add(new(at + "/existing/where", "wrong-type", "Def_Err_Type", RecordFilter.WhereShape));
            DataSourceDefinitionKind.CheckLabel(e["message"], at + "/existing/message", errors);
        }
        if ((p["permissions"] as JsonObject)?["roles"] is { } roles && (roles is not JsonArray || EntityJson.Names(roles).Count == 0)) errors.Add(new("/permissions/roles", "wrong-type", "Def_Err_Type", "roles is a list of role names."));
        if ((p["template"] as JsonObject)?["references"] is not { } references) return;
        if (references is not JsonArray sheets) { errors.Add(new("/template/references", "wrong-type", "Def_Err_Type", "references is a list of { name, source, columns }.")); return; }
        for (var i = 0; i < sheets.Count; i++)
        {
            if (sheets[i] is not JsonObject sheet || EntityJson.Str(sheet["name"]) is not { Length: > 0 } || EntityJson.Str(sheet["source"]) is not { Length: > 0 }
                || sheet["columns"] is not JsonArray { Count: > 0 } columns || columns.Any(c => c is not JsonObject column || EntityJson.Str(column["field"]) is null || EntityJson.Str(column["header"]) is null))
            { errors.Add(new($"/template/references/{i}", "wrong-type", "Def_Err_Type", "A reference is { name, source, columns: [{ field, header }] }.")); continue; }
            foreach (var extra in ReferenceProperties.Unknown(sheet)) errors.Add(new($"/template/references/{i}/{extra}", "unknown-property", "Def_Err_UnknownProperty", $"'{extra}' is not a part of a reference."));
        }
    }
}
