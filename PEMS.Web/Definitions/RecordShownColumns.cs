using System.Text.Json.Nodes;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

// The user's filter and sort of a record grid by a column that is worked out per row, by the name of the column; no input to write: "counts".
public static class RecordShownColumns
{
    /// <summary>What a column is worth in SQL for each row of the grid; <paramref name="Field"/> gives the type a filter value is read as.</summary>
    public sealed record Column(string Sql, RecordField Field, RecordModel? Of = null);

    private const string NoValue = "(SELECT CAST(NULL AS nvarchar(1)))";   // a sub-select: SQL Server refuses a bare constant in an ORDER BY
    private const string Zero = "(SELECT 0)";
    private const int LabelLength = 400;
    private static readonly HashSet<string> Measures = new(StringComparer.Ordinal) { "count", "sum", "min", "max", "latest" };

    private static JsonObject? Named(JsonArray? list, string name)
        => (list ?? []).OfType<JsonObject>().FirstOrDefault(o => string.Equals(Str(o["name"]), name, StringComparison.OrdinalIgnoreCase));

    public static JsonObject? Count(JsonArray? counts, string name)
        => Named(counts, name) is { } c && c["tree"] is null && Measures.Contains(Str(c["measure"]) ?? "count") ? c : null;

    public static JsonObject? PathLookup(JsonArray? lookups, string name)
        => Named(lookups, name) is { } l && RecordLookupPaths.IsPath(l[RecordLookupPaths.Property]) && l[RecordLookupVia.Property] is null ? l : null;

    /// <summary>Whether the default sort of a source may name this column: a count, a path or a lookup of one plain label, of a source without a
    /// limit.</summary>
    public static bool Sorts(JsonObject? parameters, string name)
        => parameters?["limit"] is null && Is(parameters?["counts"] as JsonArray, parameters?["lookups"] as JsonArray, name);

    /// <summary>Whether the name is a column a filter or a sort may compare although it is no field: a count, a path or a lookup of one plain label.</summary>
    public static bool Is(JsonArray? counts, JsonArray? lookups, string name)
        => Count(counts, name) is not null || PathLookup(lookups, name) is not null || RecordLabelColumns.Of(lookups, name, "en") is not null;

    /// <summary>The value of the column <paramref name="name"/> for the rows of <paramref name="type"/>; null when the grid has no such column.</summary>
    public static async Task<Column?> OfAsync(IServiceProvider services, RecordModel type, JsonArray? counts, JsonArray? lookups, string name,
        IReadOnlyCollection<string> readable,
        IReadOnlyCollection<string> roles, string? userName, string culture, Func<string, string?> parameter, List<object?> sqlParameters, CancellationToken ct)
        => Count(counts, name) is { } count ? await CountAsync(services, type, count, readable, roles, userName, parameter, sqlParameters, ct)
            : PathLookup(lookups, name) is { } lookup ? await PathAsync(services, type, lookup, readable, roles, userName, culture, sqlParameters, ct) : null;

    private static async Task<Column?> CountAsync(IServiceProvider services, RecordModel type, JsonObject count, IReadOnlyCollection<string> readable,
        IReadOnlyCollection<string> roles,
        string? userName, Func<string, string?> parameter, List<object?> sqlParameters, CancellationToken ct)
    {
        var types = services.GetRequiredService<RecordModelRegistry>();
        if (await types.GetAsync(Str(count["model"]), ct) is not { } child) return null;
        var measure = Str(count["measure"]) ?? "count";
        var number = RecordFields.Of(child, "id")!;
        var field = Str(count["field"]);
        // the sum of an expression may have a fraction
        var valued = count["expr"] is not null ? number with { Type = "decimal" } : measure == "count" || field is null ? number
            : RecordFields.Of(child, field) ?? number;
        var none = new Column(measure is "count" or "sum" ? Zero : NoValue, valued);
        var on = Str(count["on"]);
        // The rules of the column itself (RecordReadColumns.ApplyAsync): without the right to the counted rows, or to the field they are matched on, every row
        // has the empty value
        if (on is not null && !readable.Contains(on)) return none;
        if (field is not null && child.Field(field)?.CanRead(roles) == false
            || await RecordFieldGrants.ReaderAsync(services, child, count, RecordFieldGrants.CountNames(count), roles, ct) is not { } seen)
            return none;
        child = seen;
        if (!RecordReadColumns.EveryRow(count) && !RecordRowAccess.Reaches(child, roles)) return none;
        var probe = new RecordFilter(child, []);
        var where = await RecordWhere.PrepareAsync(services, probe, child, count["where"] as JsonObject, parameter, ct);
        if (probe.Sql.Length > 0) return none;   // a required parameter of the where is missing: the column counts nothing
        var bound = new JsonObject(count.Where(p => p.Key != "where")
            .Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone()))) { ["where"] = where?.DeepClone() };
        var between = await RecordCountThrough.BetweenAsync(child, Str(count["parent"]), key => types.GetAsync(key, ct));
        var sql = RecordReadColumns.CountSql(child, bound, null, roles, userName, sqlParameters, probe.Targets, between);
        return new Column(CountValue(sql, on is null ? RecordSql.Column(type, "id") : RecordSql.Column(type, on), measure), valued, child);
    }

    /// <summary>The value of the row whose key is <paramref name="key"/> in the read of a count over every parent (<see cref="RecordReadColumns.CountSql"/>
    /// without ids): one row per parent.</summary>
    public static string CountValue(string countSql, string key, string measure)
    {
        var value = $"(SELECT c.[v] FROM ({countSql.TrimEnd(';')}) c WHERE c.[k] = {key})";
        return measure is "count" or "sum" ? $"COALESCE({value}, 0)" : value;
    }

    private static async Task<Column?> PathAsync(IServiceProvider services, RecordModel type, JsonObject lookup, IReadOnlyCollection<string> readable,
        IReadOnlyCollection<string> roles,
        string? userName, string culture, List<object?> sqlParameters, CancellationToken ct)
    {
        var field = Str(lookup["field"]);
        var label = RecordLookups.LabelFor(lookup["label"], culture);
        if (field is null || field != "id" && !readable.Contains(field) || await RecordLookupPaths.TargetAsync(services, type, field, ct) is not { } target
            || RecordLookupPaths.ParentOf(target) is not { } parent || label is not { Length: > 0 }
                || RecordFields.Of(target, label) is not { } shown) return null;
        if (target.Field(label)?.CanRead(roles) == false
            || await RecordAccess.ReaderAsync(services, target, Str(lookup[RecordAccess.Permission]), roles, ct) is not { } seen)
            return new Column(NoValue, shown);
        target = seen;
        string Param(object? value) => RecordDb.Param(sqlParameters, value);
        var visible = RecordRowAccess.Condition(target, roles, userName, Param);
        return new Column(PathValue(target, parent, label, culture, visible, Param(RecordLookupPaths.Separator(lookup[RecordLookupPaths.Property])),
            field == "id" ? RecordSql.Column(type, "id") : RecordSql.Column(type, field)), shown);
    }

    /// <summary>The path of the row of <paramref name="target"/> with the id <paramref name="key"/>, root first: the row joined to its parents, as many levels
    /// as the tree may have.</summary>
    public static string PathValue(RecordModel target, RecordField parent, string label, string? culture, string? visible, string separator, string key)
    {
        var levels = parent.TreeDepth ?? RecordTrees.DefaultDepth;
        var rows = $"(SELECT {RecordSql.Column(target, "id")} AS [i], COALESCE(CONVERT(nvarchar({LabelLength}), {RecordFields.Shown(target, label, culture)}), "
            + $"N'') AS [v], {RecordSql.Column(target, parent.Name)} AS [u] FROM {RecordSql.Quoted(target.Key)}{(visible is null ? "" : " WHERE " + visible)})";
        var above = Enumerable.Range(1, Math.Max(levels - 1, 0)).ToList();
        var texts = string.Concat(above.AsEnumerable().Reverse().Select(n => $"CASE WHEN n{n}.[i] IS NULL THEN N'' ELSE n{n}.[v] + {separator} END + "));
        return $"(SELECT {texts}n0.[v] FROM {rows} n0{string.Concat(above.Select(n => $" LEFT JOIN {rows} n{n} ON n{n}.[i] = n{n - 1}.[u]"))} WHERE n0.[i] = "
            + $"{key})";
    }

    /// <summary>The condition of a filter on the column, with the operators of a grid filter: those of a text for a text, else those of a number or a
    /// date.</summary>
    public static string Condition(Column column, GridFilter f, Func<object?, string> param)
    {
        if (column.Field.IsText) return RecordLabelColumns.Condition(column.Sql, f, param);
        string Value(string text)
        {
            var value = RecordValues.Convert(column.Field, text.Trim(), null);
            if (value is EntityJson.NotConvertible) throw new GridQueryException($"'{text}' is not a value of '{f.Field}'.");
            return param(column.Of is { } of ? RecordFields.Stored(of, column.Field.Name, value) : value);
        }
        var sql = column.Sql;
        if (f.Op is "") f = f with { Op = "eq" };
        if (column.Field.ClrType == typeof(DateTime?)) f = WhereDays.Whole(f);
        switch (f.Op)
        {
            case "eq": return $"{sql} = {Value(f.Value)}";
            case "ne": return $"({sql} IS NULL OR {sql} <> {Value(f.Value)})";
            case "gt": return $"{sql} > {Value(f.Value)}";
            case "gte": return $"{sql} >= {Value(f.Value)}";
            case "lt": return $"{sql} < {Value(f.Value)}";
            case "lte": return $"{sql} <= {Value(f.Value)}";
            case "in":
                var items = f.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (items.Length is 0 or > RecordFilter.MaxListed) throw new GridQueryException($"in takes 1 to {RecordFilter.MaxListed} values.");
                return $"{sql} IN ({string.Join(", ", items.Select(Value))})";
            case "range":
                var parts = f.Value.Split("..");
                if (parts.Length != 2 || parts.All(string.IsNullOrWhiteSpace)) throw new GridQueryException("range is from..to.");
                return string.Join(" AND ", new[] { parts[0].Trim().Length > 0 ? $"{sql} >= {Value(parts[0])}" : null, parts[1].Trim().Length > 0
                    ? $"{sql} < {Value(parts[1])}" : null }.OfType<string>());
            case "empty": return $"{sql} IS NULL";
            default: throw new GridQueryException($"'{f.Op}' is not a filter operator of this column.");
        }
    }
}
