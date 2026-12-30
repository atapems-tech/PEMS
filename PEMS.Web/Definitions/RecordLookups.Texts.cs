using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>The texts of the rows a lookup points to: titles, choices and the values of a label.</summary>
public static partial class RecordLookups
{
    /// <summary>What the reader sees for values of a field: the title of a choice, a status or the row a lookup points to. A value of another field, or of a
    /// row the reader may not see, has no word.</summary>
    internal static async Task<IReadOnlyDictionary<string, string>> WordsAsync(IServiceProvider services, PEMSDbContext db, RecordModel type, string? name,
        IEnumerable<string> values, IReadOnlyCollection<string> roles, string? userName, string culture, CancellationToken ct)
    {
        const string word = ":word";
        var field = type.Field(name);
        var rows = values.Distinct(StringComparer.Ordinal).Select(v => new Dictionary<string, object?>(StringComparer.Ordinal) { [name ?? ""] = v }).ToList();
        if (rows.Count == 0) return new Dictionary<string, string>();
        if (field?.Choices is not null)
        {
            var titles = await TitlesAsync(services, db, type, field, "", rows, roles, culture, ct);
            foreach (var row in rows) row[word] = Labelled(row[field.Name], titles);
        }
        else if (field?.Type is "choice" or "status" or "lookup")
        {
            var lookup = new JsonObject { ["name"] = word, ["field"] = field.Name };
            if (field.Type == "lookup")
            {
                var target = await services.GetRequiredService<RecordModelRegistry>().GetAsync(field.Target, ct);
                if (target is null) return new Dictionary<string, string>();
                lookup["label"] = field.TargetLabel ?? target.TitleField ?? "id";
            }
            await ApplyOneAsync(services, db, type, lookup, rows, roles, userName, culture, ct);
        }
        return rows.Where(r => EntityJson.Show(r.GetValueOrDefault(word)).Length > 0)
            .ToDictionary(r => (string)r[field!.Name]!, r => EntityJson.Show(r[word]), StringComparer.Ordinal);
    }

    private static async Task<IReadOnlyDictionary<string, object?>> TitlesAsync(IServiceProvider services, PEMSDbContext db, RecordModel type,
        RecordField source, string label,
        IReadOnlyList<Dictionary<string, object?>> rows, IReadOnlyCollection<string> roles, string culture, CancellationToken ct)
    {
        if (source.Type == "status")   // the statuses of the flow of the record
        {
            var flow = await services.GetRequiredService<IDefinitionStore>().GetPublishedAsync(SlugKinds.Flow, type.FlowKey, "core", ct);
            return StatusLabels(flow?.PayloadJson, culture);
        }
        if (source.Choices is { } own)   // a model's choice field holds its own choices
            return own.GroupBy(c => c.Value, StringComparer.Ordinal).ToDictionary(g => g.Key, g => (object?)g.First().Title(culture), StringComparer.Ordinal);
        var values = rows.Select(r => r.GetValueOrDefault(source.Name)).Where(v => v is not null).Select(v => EntityJson.Show(v)).Where(v => v.Length > 0);
        return await ChoiceLabelsAsync(services, db, source, label, values.Distinct(StringComparer.Ordinal).ToList(), roles, culture, ct);
    }

    private static async Task<Dictionary<string, object?>> ChoiceLabelsAsync(IServiceProvider services, PEMSDbContext db, RecordField source, string label,
        IReadOnlyList<string> values,
        IReadOnlyCollection<string> roles, string culture, CancellationToken ct)
    {
        var labels = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (values.Count == 0 || source.List is null || await ListAsync(services, source.List, roles, ct) is not (var options, var name)) return labels;
        var shown = label.Length > 0 ? label : options.TitleField ?? "code";
        if (RecordFields.Of(options, shown) is null) throw new GridQueryException($"'{shown}' is not a field of {options.Key}.");
        foreach (var f in await InPartsAsync(values, part =>
            {
                var (sql, p) = ListSql(options, name, shown, part);
                return RecordDb.RowsAsync(db, sql, p, ["code", "en", "fa"], ct);
            }))
            labels.TryAdd(EntityJson.Show(f["code"]), RecordValues.Shown(f[DefinitionChanges.IsPersian(culture) ? "fa" : "en"]));
        return labels;
    }

    /// <summary>The words of a value list with their titles in both languages; none for who may not read it, and where models have no tables.</summary>
    internal static async Task<IReadOnlyList<RecordChoice>> ListChoicesAsync(IServiceProvider services, string list, IReadOnlyCollection<string> roles,
        CancellationToken ct)
    {
        if (services.GetService<PEMSDbContext>() is not { } db || !db.Database.IsSqlServer()
            || await ListAsync(services, list, roles, ct) is not (var options, var name)) return [];
        var (sql, p) = ListSql(options, name, options.TitleField ?? "code", null);
        return (await RecordDb.RowsAsync(db, sql, p, ["code", "en", "fa"], ct))
            .Select(r => new RecordChoice(EntityJson.Show(r["code"]), r["en"] as string, r["fa"] as string)).ToList();
    }

    // the model that holds a value list, and the name of the list where the model holds several; null for who may not read it.
    // a model is the list itself; else the list may sit in a module bundle, it is found by its own key either way
    private static async Task<(RecordModel Options, string? Name)?> ListAsync(IServiceProvider services, string list, IReadOnlyCollection<string> roles,
        CancellationToken ct)
    {
        var byModel = RecordSql.IsModel(list);
        var listJson = byModel ? null : await ReferenceDataPart.FindAsync(services.GetRequiredService<IDefinitionStore>(), list, "core", ct);
        var options = await services.GetRequiredService<RecordModelRegistry>()
            .GetAsync(byModel ? list : Str(listJson is null ? null : JsonNode.Parse(listJson)?["model"]), ct);
        return options?.Field("code") is null || !await RecordAccess.CanReadAsync(services, options, roles, ct) ? null
            : (options, options.Field("list") is null ? null : ListName(listJson));
    }

    /// <summary>The read of a value list, <paramref name="shown"/> of each word in both languages: of <paramref name="values"/>, else of all. The words in use
    /// come first. Pure.</summary>
    public static (string Sql, List<object?> Parameters) ListSql(RecordModel options, string? name, string shown, IReadOnlyList<string>? values)
    {
        var p = (values ?? []).Cast<object?>().ToList();
        var asked = new List<string>();
        if (values is not null) asked.Add($"{RecordSql.Column(options, "code")} IN ({RecordDb.Marks(values)})");
        if (name is not null) asked.Add($"{RecordSql.Column(options, "list")} = {RecordDb.Param(p, name)}");
        return ($"SELECT {RecordSql.Column(options, "code")}, {RecordFields.Shown(options, shown, "en")}, {RecordFields.Shown(options, shown, "fa")} "
            + $"FROM {RecordSql.Quoted(options.Key)}{(asked.Count == 0 ? "" : " WHERE " + string.Join(" AND ", asked))} "
            + $"ORDER BY {RecordSql.Column(options, "is-active")} DESC, {RecordSql.Column(options, "id")};", p);
    }

    // the label (a template or a name), the extra columns and the visible flag of one lookup, from one read of the target rows
    private static async Task WideAsync(IServiceProvider services, PEMSDbContext db, RecordField source, JsonObject lookup, string column, string label,
        IReadOnlyList<int> ids,
        IReadOnlyList<Dictionary<string, object?>> rows, IReadOnlyCollection<string> roles, string? userName, string culture, CancellationToken ct)
    {
        var columns = (lookup["columns"] as JsonObject)?.ToDictionary(c => c.Key, c => Str(c.Value)!, StringComparer.Ordinal) ?? [];
        var visibleAs = Str(lookup["visibleAs"]);
        var labelNames = Names(label);
        var target = await services.GetRequiredService<RecordModelRegistry>().GetAsync(source.Target, ct);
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

    /// <summary>Writes the columns of one lookup into the rows. Pure.</summary>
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
    public static (string Sql, List<object?> Parameters) ValuesSql(RecordModel target, IReadOnlyList<string> names, IReadOnlyList<int> ids,
        IReadOnlyCollection<string> roles, string? userName, string culture)
    {
        var p = ids.Cast<object?>().ToList();
        var visible = RecordRowAccess.AndCondition(target, roles, userName, p);
        var id = RecordSql.Column(target, "id");
        var columns = names.Select(n => IsPath(n) ? LookupTargets.Sql(target, n.Split('.')[0], n.Split('.')[1]) ?? "NULL"
            : RecordFields.Shown(target, n, culture)).Prepend(id);
        return ($"SELECT {string.Join(", ", columns)} FROM {RecordSql.Quoted(target.Key)} WHERE {id} IN ({RecordDb.Marks(ids)}){visible};", p);
    }

    internal static async Task<Dictionary<int, Dictionary<string, object?>>> ValuesAsync(PEMSDbContext db, RecordModel target, IReadOnlyList<string> names,
        IReadOnlyList<int> ids,
        IReadOnlyCollection<string> roles, string? userName, string culture, CancellationToken ct)
    {
        var found = await InPartsAsync(ids, part =>
        {
            var (sql, p) = ValuesSql(target, names, part, roles, userName, culture);
            return RecordDb.RowsAsync(db, sql, p, [.. names.Prepend("\u0001id")], ct);
        });
        return found.ToDictionary(f => (int)f["\u0001id"]!, f => names.ToDictionary(n => n, n => RecordValues.Shown(f[n]), StringComparer.Ordinal));
    }

    private static async Task<HashSet<int>> ExistingAsync(PEMSDbContext db, RecordModel target, IReadOnlyList<int> ids, CancellationToken ct)
    {
        var id = RecordSql.Column(target, "id");
        var found = await InPartsAsync(ids, part => RecordDb.RowsAsync(db,
            $"SELECT {id} FROM {RecordSql.Quoted(target.Key)} WHERE {id} IN ({RecordDb.Marks(part)});", part.Cast<object?>().ToList(), ["id"], ct));
        return [.. found.Select(f => (int)f["id"]!)];
    }

    internal static async Task<Dictionary<int, object?>> LabelsAsync(PEMSDbContext db, RecordModel target, string label, IReadOnlyList<int> ids,
        IReadOnlyCollection<string> roles, string? userName, string culture, CancellationToken ct)
    {
        // a row of the target the user may not see gives no label
        var found = await InPartsAsync(ids, part =>
        {
            var (sql, p) = ValuesSql(target, [label], part, roles, userName, culture);
            return RecordDb.RowsAsync(db, sql, p, ["id", "label"], ct);
        });
        return found.ToDictionary(f => (int)f["id"]!, f => RecordValues.Shown(f["label"]));
    }
}
