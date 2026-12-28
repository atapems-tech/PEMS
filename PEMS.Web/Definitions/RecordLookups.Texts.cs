using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>The texts of the rows a lookup points to: titles, choices and the values of a label.</summary>
public static partial class RecordLookups
{
    /// <summary>The titles of the rows a reference names, one read per target model, each with its own read rights and row access.</summary>
    private static async Task<Dictionary<string, object?>> ReferenceTextsAsync(IServiceProvider services, PEMSDbContext db, RecordField source,
        IReadOnlyList<Dictionary<string, object?>> rows,
        IReadOnlyCollection<string> roles, string? userName, string culture, CancellationToken ct)
    {
        var texts = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (target, targetIds) in ModelReferences.Group(rows.Select(r => r.GetValueOrDefault(source.Name))))
        {
            var readIds = targetIds.Take(MaxIds).ToList();
            Dictionary<int, object?>? found = null;
            if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(target, ct) is { } referenced
                && await RecordAccess.CanReadAsync(services, referenced, roles, ct))
            {
                var title = referenced.TitleField ?? "id";
                if (referenced.Field(title)?.CanRead(roles) != false) found = await LabelsAsync(db, referenced, title, readIds, roles, userName, culture, ct);
            }
            foreach (var (id, text) in found ?? new Dictionary<int, object?>()) texts[new ReferenceValue(target, id).ToString()] = text;
        }
        return texts;
    }

    /// <summary>The text of each value: a choice shows the title of its option row, a status the name of its workflow stage, in the reader's
    /// language.</summary>
    private static async Task<IReadOnlyDictionary<string, object?>> TitlesAsync(IServiceProvider services, PEMSDbContext db, RecordType type,
        RecordField source, string label,
        IReadOnlyList<Dictionary<string, object?>> rows, IReadOnlyCollection<string> roles, string culture, CancellationToken ct)
    {
        if (source.Type == "status")   // the statuses of the flow of the record
        {
            var flow = await services.GetRequiredService<IDefinitionStore>().GetPublishedAsync(SlugKinds.Workflow, type.FlowKey, "core", ct);
            return StatusLabels(flow?.PayloadJson, culture);
        }
        if (source.Choices is { } own)   // a model's choice field holds its own choices
            return own.GroupBy(c => c.Value, StringComparer.Ordinal).ToDictionary(g => g.Key, g => (object?)g.First().Title(culture), StringComparer.Ordinal);
        var values = rows.Select(r => r.GetValueOrDefault(source.Name)).Where(v => v is not null).Select(v => EntityJson.Show(v)).Where(v => v.Length > 0);
        return await ChoiceLabelsAsync(services, db, source, label, values.Distinct(StringComparer.Ordinal).Take(MaxIds).ToList(), roles, culture, ct);
    }

    private static bool IsPersian(string? culture) => culture is not null && culture.StartsWith("fa", StringComparison.OrdinalIgnoreCase);

    /// <summary>The labels of choice values. The field's value list (a reference-data definition) names the option record type; the option whose <c>code</c> is
    /// the value gives its <paramref name="label"/> field (by default the title field, the Persian twin for a Persian reader). A record type shared by several
    /// lists is narrowed by its <c>list</c> field. Inactive options still label old values; a reader without the read right of the options gets the values
    /// themselves.</summary>
    private static async Task<Dictionary<string, object?>> ChoiceLabelsAsync(IServiceProvider services, PEMSDbContext db, RecordField source, string label,
        IReadOnlyList<string> values,
        IReadOnlyCollection<string> roles, string culture, CancellationToken ct)
    {
        var labels = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (values.Count == 0 || source.List is null) return labels;
        // the list may sit in a module bundle; it is found by its own key either way
        var listJson = await ReferenceDataKind.FindAsync(services.GetRequiredService<IDefinitionStore>(), source.List, "core", ct);
        if (listJson is null || JsonNode.Parse(listJson) is not JsonObject payload) return labels;
        var options = await services.GetRequiredService<RecordTypeRegistry>().GetAsync(Str(payload["recordType"]), ct);
        if (options is null || options.Field("code") is null) return labels;
        var shown = label.Length > 0 ? label : options.TitleField ?? "code";
        if (RecordFields.Of(options, shown) is null) throw new GridQueryException($"'{shown}' is not a field of {options.Key}.");
        if (!await RecordAccess.CanReadAsync(services, options, roles, ct)) return labels;
        var p = values.Cast<object?>().ToList();
        var where = $"{RecordSql.Column(options, "code")} IN ({RecordDb.Marks(values)})";
        if (options.Field("list") is not null && ListName(listJson) is { } name)
            where += $" AND {RecordSql.Column(options, "list")} = {RecordDb.Param(p, name)}";
        var found = await RecordDb.RowsAsync(db,
            $"SELECT {RecordSql.Column(options, "code")}, {RecordFields.Shown(options, shown, culture)} FROM {RecordSql.Quoted(options.Key)} WHERE {where} "
            + $"ORDER BY {RecordSql.Sys(options, "isActive")} DESC, {RecordSql.Sys(options, "id")};", p, ["code", "label"], ct);
        foreach (var f in found) labels.TryAdd(EntityJson.Show(f["code"]), RecordValues.Shown(f["label"]));
        return labels;
    }

    // the label (a template or a name), the extra columns and the visible flag of one lookup, from one read of the target rows
    private static async Task WideAsync(IServiceProvider services, PEMSDbContext db, RecordField source, JsonObject lookup, string column, string label,
        IReadOnlyList<int> ids,
        IReadOnlyList<Dictionary<string, object?>> rows, IReadOnlyCollection<string> roles, string? userName, string culture, CancellationToken ct)
    {
        var columns = (lookup["columns"] as JsonObject)?.ToDictionary(c => c.Key, c => Str(c.Value)!, StringComparer.Ordinal) ?? [];
        var visibleAs = Str(lookup["visibleAs"]);
        var labelNames = Names(label);
        var target = await services.GetRequiredService<RecordTypeRegistry>().GetAsync(source.Target, ct);
        if (target is null || labelNames.Concat(columns.Values).Any(n => !IsPath(n) && RecordFields.Of(target, n) is null))
            throw new GridQueryException($"The lookup '{column}' is not set up.");
        // null: the reader may not read them. The columns may need a right the label does not (labelWith: model)
        async Task<Dictionary<int, Dictionary<string, object?>>?> ReadAsync(IReadOnlyList<string> names, IReadOnlyList<string> asked)
        {
            if (await LookupTargets.SeenAsync(services, source, target, lookup, asked, roles, ct) is not { } seen) return null;
            var open = names.Where(n => seen.Field(n)?.CanRead(roles) != false).Distinct(StringComparer.Ordinal).ToList();
            return await ValuesAsync(db, seen, open, ids, roles, userName, culture, ct);
        }
        var all = RecordFieldGrants.LookupNames(lookup, target).ToList();
        var labelRows = await ReadAsync(labelNames, ModelLabelWith.Covers(source, target, labelNames) ? labelNames : all);
        if (labelNames.Any(n => target.Field(n)?.CanRead(roles) == false)) labelRows = null;
        var columnRows = columns.Count == 0 ? [] : await ReadAsync([.. columns.Values], all);
        var existing = visibleAs is null ? null : await ExistingAsync(db, target, ids, ct);   // the target rows that exist, visible or not
        Fill(rows, source.Name, column, label, columns, visibleAs, labelRows, columnRows, existing);
    }

    /// <summary>
    /// writes the columns of one lookup into the rows. <paramref name="labelRows"/> and <paramref name="columnRows"/> hold the target rows the reader may see
    /// (null: the reader may not read them at all), <paramref name="existing"/> the target rows that exist. A target the reader may not see gives no label and
    /// no column, and false in the visible column; a row without a target, or with one that does not exist, has nothing hidden (true). Pure.
    /// </summary>
    public static void Fill(IReadOnlyList<Dictionary<string, object?>> rows, string field, string column, string label,
        IReadOnlyDictionary<string, string> columns, string? visibleAs,
        IReadOnlyDictionary<int, Dictionary<string, object?>>? labelRows, IReadOnlyDictionary<int, Dictionary<string, object?>>? columnRows,
            IReadOnlySet<int>? existing)
    {
        foreach (var row in rows)
        {
            var id = Id(row.GetValueOrDefault(field));
            var found = id is { } key ? labelRows?.GetValueOrDefault(key) : null;
            row[column] = found is null ? null : EntityLabel.IsTemplate(label) ? Compose(label, n => found.GetValueOrDefault(n))
                : found.GetValueOrDefault(label);
            var extra = id is { } columnKey ? columnRows?.GetValueOrDefault(columnKey) : null;
            foreach (var (name, from) in columns) row[name] = extra?.GetValueOrDefault(from);
            if (visibleAs is not null) row[visibleAs] = !(id is { } seen && existing?.Contains(seen) == true && labelRows?.ContainsKey(seen) != true);
        }
    }

    /// <summary>The read of several fields of the target rows the reader may see (the row access of the target, as a plain label).</summary>
    public static (string Sql, List<object?> Parameters) ValuesSql(RecordType target, IReadOnlyList<string> names, IReadOnlyList<int> ids,
        IReadOnlyCollection<string> roles, string? userName, string culture)
    {
        var p = ids.Cast<object?>().ToList();
        var visible = RecordRowAccess.AndCondition(target, roles, userName, p);
        var id = RecordSql.Sys(target, "id");
        var columns = names.Select(n => IsPath(n) ? LookupTargets.Sql(target, n.Split('.')[0], n.Split('.')[1]) ?? "NULL"
            : RecordFields.Shown(target, n, culture)).Prepend(id);
        return ($"SELECT {string.Join(", ", columns)} FROM {RecordSql.Quoted(target.Key)} WHERE {id} IN ({RecordDb.Marks(ids)}){visible};", p);
    }

    internal static async Task<Dictionary<int, Dictionary<string, object?>>> ValuesAsync(PEMSDbContext db, RecordType target, IReadOnlyList<string> names,
        IReadOnlyList<int> ids,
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
        var found = await RecordDb.RowsAsync(db, $"SELECT {id} FROM {RecordSql.Quoted(target.Key)} WHERE {id} IN ({RecordDb.Marks(ids)});",
            ids.Cast<object?>().ToList(), ["id"], ct);
        return [.. found.Select(f => (int)f["id"]!)];
    }

    internal static async Task<Dictionary<int, object?>> LabelsAsync(PEMSDbContext db, RecordType target, string label, IReadOnlyList<int> ids,
        IReadOnlyCollection<string> roles, string? userName, string culture, CancellationToken ct)
    {
        var labels = new Dictionary<int, object?>();
        if (ids.Count == 0) return labels;
        var (sql, p) = ValuesSql(target, [label], ids, roles, userName, culture);   // a row of the target the user may not see gives no label
        var found = await RecordDb.RowsAsync(db, sql, p, ["id", "label"], ct);
        foreach (var f in found) labels[(int)f["id"]!] = RecordValues.Shown(f["label"]);
        return labels;
    }
}
