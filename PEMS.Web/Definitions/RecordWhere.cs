using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;
using PEMS.Web.Security;

namespace PEMS.Web.Definitions;

// "order": { "inRows": { model, take, where } }: the rows whose field holds a value of the other model's rows that where keeps (RecordRowsIn) "date": {
// "period": { type, from, to } }.
public static class RecordWhere
{
    public const string Exists = "exists", NotExists = "notExists", LinkedFrom = "linkedFrom", MayRead = "mayRead";
    /// <summary><c>"$expr": "row['due-date'] != null &amp;&amp; row['due-date'] &lt; today &amp;&amp; row['is-active']"</c>.</summary>
    public const string ExprKey = "$expr";
    private const int MaxExpr = 600;

    /// <summary>Whether the expression has a database form (every column answers; the names are the member's, so only the shape is tested here).</summary>
    private static bool CanTranslate(CompiledExpression compiled)
    {
        try { compiled.ToSql(_ => ("c", false), Clock.Now); return true; }
        catch (ExpressionException) { return false; }
    }

    /// <summary>The column names an <see cref="ExprKey"/> expression reads, or null when it does not compile or has no SQL form.</summary>
    public static IReadOnlyList<string>? ExprNames(string? source)
    {
        if (source is null || source.Length is 0 or > MaxExpr || !ExpressionCompiler.TryCompile(source, out var compiled, out _, ["row"])) return null;
        var names = new List<string>();
        try { var (_, cond) = compiled!.ToSql(n => { names.Add(n); return ("[x]", false); }, Clock.Now); return cond ? names : null; }
        catch (ExpressionException) { return null; }
    }
    public const int MaxOr = 10;

    /// <summary><c>"status": { "byParam": "statusCategory", "map": { "ToDo": "open", "Done": { "in": ["completed", "cancelled"] } }, "other":..., "missing":...
    /// }</c>.</summary>
    public const string ByParam = "byParam";

    private static readonly CatalogInputs ByParamKeys = CatalogInputs.Of("where.byParam");

    /// <summary>The shape of a <see cref="ByParam"/> entry: the parameter's name, a map of 1 to 20 conditions and the optional <c>other</c> and <c>missing</c>
    /// conditions.</summary>
    public static bool ByParamShape(JsonObject by)
    {
        bool Condition(JsonNode? c) => c is JsonValue || c is JsonObject && IsWhere(new JsonObject { ["f"] = c.DeepClone() }, requireEntry: true);
        return by.All(p => ByParamKeys.Contains(p.Key)) && Str(by[ByParam]) is { } name && RecordLookups.Label.IsMatch(name)
            && (by["map"] is null || by["map"] is JsonObject { Count: >= 1 and <= 20 } map && map.All(m => Condition(m.Value)))
            && (by["other"] is null || Condition(by["other"])) && (by["missing"] is null || Condition(by["missing"]));
    }

    /// <summary>The where with each <see cref="ByParam"/> entry replaced by the condition its parameter chooses (see <see cref="ByParam"/>); the where itself
    /// when it has none.</summary>
    public static JsonObject? ExpandByParam(JsonObject? where, Func<string, string?>? parameter)
    {
        if (where is null || !where.Any(w => w.Value is JsonObject o && o.ContainsKey(ByParam))) return where;
        var expanded = new JsonObject();
        foreach (var (name, value) in where)
        {
            if (value is not JsonObject by || !by.ContainsKey(ByParam)) { expanded[name] = value?.DeepClone(); continue; }
            var text = parameter?.Invoke(Str(by[ByParam]) ?? "")?.Trim();
            JsonNode? chosen = string.IsNullOrEmpty(text) ? by["missing"]?.DeepClone()
                : by["map"] is JsonObject map && map[text] is { } mapped ? mapped.DeepClone()
                : by["other"]?.DeepClone() ?? new JsonObject { ["eq"] = text };
            if (chosen is not null) expanded[name] = chosen;
        }
        return expanded;
    }

    internal static IModel? Model { get; private set; }
    private static readonly ConcurrentDictionary<string, AdoptedTable?> Entities = new(StringComparer.Ordinal);

    /// <summary>The EF model the <c>entity</c> of an <c>exists</c> is resolved from (given once at start; a test may give its own).</summary>
    public static void UseModel(IModel model)
    {
        Model = model;
        Entities.Clear();
    }

    internal static AdoptedTable? EntityTable(string name) => Model is null ? null : Entities.GetOrAdd(name, n => RecordRowAccess.EntityTable(Model, n));

    /// <summary>The table of an entity with its one key column and its columns by property; null for an unknown entity or a key of more than one
    /// column.</summary>
    internal static (string Table, string Key, IReadOnlyDictionary<string, string> Columns)? EntityKeyTable(string name)
    {
        return EntityTable(name) is { Key: { } key } table ? (table.Table, key, table.Columns) : null;
    }

    /// <summary>The own fields a where reads (the keys, the first part of a path, the own side of an exists match, the entries of the groups of <c>$or</c>):
    /// the names a start-up check holds against the model.</summary>
    public static IEnumerable<string> FieldNames(JsonObject? where)
    {
        foreach (var (name, value) in where ?? [])
        {
            if (name == ExprKey) { foreach (var n in ExprNames(Str(value)) ?? []) yield return n; }
            else if (On(value) && WhereSql.IsReaderWord(name)) continue;   // no field
            else if (name == RecordWhereWhen.Key) { foreach (var n in RecordWhereWhen.FieldNames(value)) yield return n; }
            else if (name == RecordWhereGroups.AllKey) { foreach (var group in Objects(value)) foreach (var inner in FieldNames(group)) yield return inner; }
            else if (name == WhereWords.OrKey)
                { foreach (var branch in (value as JsonArray ?? []).OfType<JsonObject>()) foreach (var inner in FieldNames(branch)) yield return inner; }
            else if (name is Exists or NotExists)
                { foreach (var own in ((value as JsonObject)?["match"] as JsonObject ?? []).Select(m => Str(m.Value)).OfType<string>()) yield return own; }
            else yield return name.Split('.')[0];
        }
    }

    /// <summary>The shape of a where (see <see cref="RecordFilter.IsWhere"/>, which asks this): the plain and operator forms, and the parts of this
    /// file.</summary>
    public static bool IsWhere(JsonNode? node, bool requireEntry, bool inOr = false)
    {
        if (node is not JsonObject where || requireEntry && where.Count == 0) return false;
        foreach (var (name, value) in where)
        {
            if (name == ExprKey) { if (ExprNames(Str(value)) is null) return false; continue; }
            if (name == RecordWhereWhen.Key) { if (inOr || !RecordWhereWhen.Shape(value)) return false; continue; }
            if (name == RecordWhereGroups.AllKey) { if (!RecordWhereGroups.AllShape(value)) return false; continue; }
            if (name == WhereWords.OrKey)
            {
                if (inOr || value is not JsonArray { Count: >= 2 and <= MaxOr } branches || branches.Any(b => !IsWhere(b, requireEntry: true, inOr: true)))
                    return false;
                continue;
            }
            // "<lookup>.exists" / "<lookup>.notExists": the membership sub-select asked of the row the lookup points to (Special reads it as any path)
            var path = name.Split('.');
            if (name is Exists or NotExists || path.Length == 2 && RecordSql.IsName(path[0]) && path[1] is Exists or NotExists)
            {
                if (value is not JsonObject e || !IsExists(e)) return false;
                continue;
            }
            if (path.Length > 2 || path.Any(part => !RecordSql.IsName(part))) return false;
            if (value is null or JsonValue) continue;
            if (value is JsonObject byEntry && byEntry.ContainsKey(ByParam)) { if (inOr || !ByParamShape(byEntry)) return false; continue; }
            if (value is not JsonObject ops || ops.Count == 0) return false;
            if (ops.Any(o => !IsOperator(o.Key, o.Value, ops.Count == 1, inOr))) return false;
        }
        return true;
    }

    private static bool IsExists(JsonObject e)
    {
        // without "match" the member rows are not tied to the row: "a member row with these where values exists at all"
        var match = e["match"] as JsonObject ?? [];
        if (e["match"] is null ? e["where"] is not JsonObject { Count: > 0 } : match.Count is 0 or > RecordRowAccess.MaxMatch) return false;
        var entity = e["entity"] is not null;
        bool Member(string? n) => entity ? RecordSql.IsProperty(n) : Slug.IsValid(n);
        if (entity ? !RecordSql.IsProperty(Str(e["entity"])) || e["model"] is not null : !IsModelName(e["model"]))
            return false;
        if (match.Any(m => !Member(m.Key) || !RecordSql.IsName(Str(m.Value)))) return false;
        if (CatalogInputs.Of("where.exists").Unknown(e).Any() || !RecordWhereGroups.ExistsShape(e)) return false;
        if (e["expr"] is { } memberExpr
            && !(Str(memberExpr) is { Length: > 0 and <= MaxExpr } memberText
            && ExpressionCompiler.TryCompile(memberText, out var memberCompiled, out _, ["row"]) && CanTranslate(memberCompiled)))
            return false;
        if (e[RecordRowAccess.ActiveEmployee] is { } activeOnly && !IsYesNo(activeOnly)) return false;
        var self = new[] { "user", "userId", "employee", RecordWhereGroups.Department }.Where(k => e[k] is not null).ToList();
        if (self.Count > 1 || self.Any(k => !Member(Str(e[k])))) return false;
        if (e["where"] is { } inner && (inner is not JsonObject w || w.Any(p => !Member(p.Key) || !WhereSql.IsValue(p.Value))))
            return false;
        return true;
    }

    private static bool IsOperator(string op, JsonNode? operand, bool only, bool inOr)
    {
        static bool Plain(JsonNode? v) => v is JsonValue;
        return op switch
        {
            "in" or "notIn" => operand is JsonArray list && list.Count is >= 1 and <= 50 && list.All(Plain) || RecordWhereLists.IsShape(operand),
            WhereWords.IsNull => IsYesNo(operand),
            RecordThreads.Key => !inOr && only && RecordThreads.IsShape(operand),
            RecordDateRange.Key => !inOr && only && RecordDateRange.IsShape(operand),
            LinkedFrom => only && operand is JsonObject link && IsModelName(link["model"]) && Slug.IsValid(Str(link["field"]))
                && (link.Count == 3 || link.Count == 4 && On(link[MayRead]) && Plain(link["id"])) && (Plain(link["id"]) || link["id"] is JsonObject { Count: 1 } by
                    && by["match"] is JsonObject { Count: >= 1 and <= 3 } found && found.All(m => Slug.IsValid(m.Key) && Plain(m.Value))),
            RecordTreeWhere.Key => !inOr && only && RecordTreeWhere.IsShape(operand),
            RecordRowsIn.Key => only && RecordRowsIn.IsShape(operand),
            RecordPeriodWhere.Key => only && RecordPeriodWhere.IsShape(operand),
            _ => RecordFilter.WhereOperators.Contains(op) && Plain(operand) || RecordWhereDays.IsShape(op, operand),   // the rows of a day
        };
    }

    /// <summary>The where a read applies: its parameters bound from the request (<paramref name="parameter"/> gives a value by name; null: the read has no
    /// request) and the target models of its paths given to <paramref name="filter"/>.</summary>
    public static async Task<JsonObject?> PrepareAsync(IServiceProvider services, RecordFilter filter, RecordModel type, JsonObject? where,
        Func<string, string?>? parameter, CancellationToken ct)
    {
        if (where is null) return null;
        // before the parameters are bound, the inner wheres may hold them
        where = RecordWhereWhen.Apply(where, parameter, await RecordWhereWhen.HeldAsync(services, where));
        // before the parameters are bound, the entry carries its own
        if (RecordTreeWhere.Has(where)) where = await RecordTreeWhere.ResolveAsync(services, type, where, parameter, ct);
        where = ExpandByParam(where, parameter);
        where = RecordDateRange.Resolve(await RecordThreads.ResolveAsync(services, type, where, parameter, ct), parameter, Clock.Today);
        // before the parameters are bound, both read their own
        if (where is not null) where = await RecordRowsIn.ResolveAsync(services, filter, RecordPeriodWhere.Resolve(where, parameter, Clock.Now), parameter, ct);
        // before the parameters are bound, a list reads its own
        if (where is not null && RecordWhereLists.Has(where)) where = RecordWhereLists.Resolve(where, parameter);
        if (where is null || WhereWords.HasParam(where) && (where = WhereWords.BindParams(where, parameter ?? (_ => null))) is null)
        {
            filter.Add("1 = 0");
            return null;
        }
        if ((where = await ReadableAsync(services, where, ct)) is null) { filter.Add("1 = 0"); return null; }
        // a text that is no day keeps no row
        if (RecordWhereDays.Has(where) && (where = RecordWhereDays.Resolve(where, Clock.Today)) is null) { filter.Add("1 = 0"); return null; }
        static IEnumerable<string> Keys(JsonObject w)
            => w.Select(e => e.Key).Concat((w[WhereWords.OrKey] as JsonArray ?? []).OfType<JsonObject>().SelectMany(b => b.Select(e => e.Key)));
        // the groups of $all too
        var paths = Keys(where).Concat(Objects(where[RecordWhereGroups.AllKey]).SelectMany(Keys)).Where(k => k.Contains('.')).ToList();
        if (paths.Count == 0) return where;
        // no row of a module that is switched off fits a condition
        bool IsOff(JsonObject w) => w.Any(e => e.Key.Contains('.') && type.Field(e.Key.Split('.')[0]) is { Type: "lookup", Target: { } far }
            && RecordSql.IsModel(far) && services.GetRequiredService<RecordModelRegistry>().IsOff(far));
        if (IsOff(where) || Objects(where[RecordWhereGroups.AllKey]).Any(IsOff)) { filter.Add("1 = 0"); return null; }
        if (Objects(where[WhereWords.OrKey]).Any(IsOff))
        {
            where = (JsonObject)where.DeepClone();
            where[WhereWords.OrKey] = new JsonArray(Objects(where[WhereWords.OrKey]).Where(b => !IsOff(b)).Select(b => b.DeepClone()).ToArray());
        }
        var targets = new Dictionary<string, RecordModel>(StringComparer.Ordinal);
        foreach (var lookup in paths.Select(p => p.Split('.')[0]).Distinct(StringComparer.Ordinal))
            if (type.Field(lookup) is { Type: "lookup", Target: { } targetKey } && RecordSql.IsModel(targetKey)
                && await services.GetRequiredService<RecordModelRegistry>().GetAsync(targetKey, ct) is { } target) targets[lookup] = target;
        filter.Targets = targets;
        return where;
    }

    /// <summary>The where without its <c>mayRead</c>: the rows a record links are given when the user may open that record; null when one may not be
    /// opened.</summary>
    private static async Task<JsonObject?> ReadableAsync(IServiceProvider services, JsonObject where, CancellationToken ct)
    {
        static IEnumerable<JsonObject> Asked(JsonNode? node) => node switch
        {
            JsonObject o => (o[LinkedFrom] is JsonObject link && On(link[MayRead]) ? [link] : Array.Empty<JsonObject>()).Concat(o.SelectMany(e => Asked(e.Value))),
            JsonArray list => list.SelectMany(Asked),
            _ => [],
        };
        if (!Asked(where).Any()) return where;
        where = (JsonObject)where.DeepClone();
        if (services.GetService(typeof(ICurrentUserService)) is not ICurrentUserService user) return null;
        foreach (var link in Asked(where).ToList())
        {
            if (Str(link["model"]) is not { } model || RecordLookups.Id(AsText(link["id"])) is not { } id
                || !await ModelAttachments.MayReadRecordAsync(services, model, id, user.Roles, user.UserName, ct)) return null;
            link.Remove(MayRead);
        }
        return where;
    }

    /// <summary>The value a where entry holds with <c>"$today"</c>, also moved by days (<c>"$today-90d"</c>, <see cref="WhereDays.Day"/>), replaced by that day
    /// (a plain value or the operand of an operator), so the type conversion of the field reads it.</summary>
    internal static JsonNode? Dated(JsonNode? value)
    {
        static JsonNode? Read(JsonNode? node) => node is JsonValue && DayOf(Str(node)) is { } day
            ? JsonValue.Create(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) : node?.DeepClone();
        return value is JsonObject ops ? new JsonObject(ops.Select(o => KeyValuePair.Create(o.Key, Read(o.Value)))) : Read(value);
    }

    /// <summary>The day a word of today names (<c>"$today"</c>, <c>"$today-90d"</c>); null for any other text.</summary>
    internal static DateTime? DayOf(string? text) => text?.StartsWith(WhereDays.Today, StringComparison.Ordinal) == true ? WhereDays.Day(text, Clock.Today)
        : null;

    /// <summary>Adds the condition of one where entry when it is one of this file's parts; false when it is a plain or operator entry, which
    /// <see cref="RecordFilter.Fixed"/> then reads. A part that is not set up (an unknown member, a path that is not a lookup to a model) keeps no
    /// row or is refused: it never widens the read.</summary>
    internal static bool Special(RecordFilter filter, RecordModel type, string name, JsonNode? value, string? userName)
    {
        if (name == ExprKey) { filter.Add(ExprSql(type, value)); return true; }
        if (On(value) && WhereSql.IsReaderWord(name)) { filter.Add(WhereSql.ReaderWord(type, name, userName, filter.Param)); return true; }
        if (name == RecordWhereWhen.Key) { filter.Add("1 = 0"); return true; }   // a read that did not prepare its where keeps no row (never a wider read)
        if (name == WhereWords.OrKey)
        {
            var branches = value as JsonArray ?? [];   // an empty branch would keep every row
            filter.Add(branches.Count == 0 || branches.Any(b => b is not JsonObject { Count: > 0 }) ? "1 = 0"
                : $"({string.Join(" OR ", branches.Select(b => $"({Inner(filter.Branch(), (JsonObject)b!, userName)})"))})");
            return true;
        }
        if (name == RecordWhereGroups.AllKey)
        {
            foreach (var group in Objects(value)) filter.Add($"({Inner(filter.Branch(), group, userName)})");
            return true;
        }
        if (name is Exists or NotExists)
        {
            if (!filter.Access) filter.Add((name == NotExists ? "NOT " : "") + WhereSql.Membership(type, value as JsonObject, userName, filter.Param));
            else filter.Add(name == NotExists ? "1 = 0" : RecordRowAccess.ExistsCondition(type, value as JsonObject, userName, filter.Param));
            return true;
        }
        if (name.Contains('.'))
        {
            var parts = name.Split('.', 2);   // lookup.lookup.field asks the next model the same way
            if (filter.Target(parts[0]) is not { } target)
                throw new GridQueryException($"'{name}' is not a field of a model the lookup '{parts[0]}' of {type.Key} points to.");
            var rows = Inner(filter.Branch(target), new JsonObject { [parts[1]] = value?.DeepClone() }, userName);
            filter.Add($"{RecordSql.Column(type, parts[0])} IN (SELECT {RecordSql.Column(target, "id")} FROM {RecordSql.Quoted(target.Key)} WHERE {rows})");
            return true;
        }
        return SpecialValue(filter, type, name, value, userName);
    }

    private static string ExprSql(RecordModel type, JsonNode? value)
    {
        var compiled = ExpressionCompiler.Compile(Str(value) ?? "", ["row"]);
        var (sql, _) = compiled.ToSql(
            n => RecordFields.InExpression(type, n) ?? throw new GridQueryException($"'{n}' is not a field of {type.Key}."), Clock.Now);
        return "(" + sql + ")";
    }

    private static string Inner(RecordFilter inner, JsonObject where, string? userName)
    {
        inner.Fixed(where, userName);
        return inner.Condition;
    }

    private static bool SpecialValue(RecordFilter filter, RecordModel type, string name, JsonNode? value, string? userName)
    {
        if (value is JsonValue && Str(value) is { } userWord && WhereSql.IsUserWord(userWord))
        {
            if (RecordFields.Of(type, name) is null) throw new GridQueryException($"'{name}' is not a field of {type.Key}.");
            filter.Add(WhereSql.UserWord(RecordSql.Column(type, name), userWord, userName, filter.Param));
            return true;
        }
        if (value is JsonObject { Count: 1 } standing && standing[RecordTreeWhere.Key] is JsonObject tree)
        {
            if (RecordFields.Of(type, name) is null) throw new GridQueryException($"'{name}' is not a field of {type.Key}.");
            filter.Add(RecordTreeWhere.Sql(RecordSql.Column(type, name), tree));
            return true;
        }
        if (RecordRowsIn.Add(filter, type, name, value, userName)) return true;
        if (value is JsonObject { Count: 1 } linked && linked[LinkedFrom] is JsonObject link)
        {
            if (RecordFields.Of(type, name) is null) throw new GridQueryException($"'{name}' is not a field of {type.Key}.");
            filter.Add(LinkedSql(RecordSql.Column(type, name), link, filter.Param));
            return true;
        }
        return false;
    }

    /// <summary>The rows a link-list field links: <c>column IN (SELECT value FROM links WHERE key = id)</c>.</summary>
    public static string LinkedSql(string column, JsonObject link, Func<object?, string> param)
    {
        if (link.ContainsKey(MayRead) || Str(link["model"]) is not { } modelKey || ModelAdoptions.TableOf(modelKey) is not { } source
            || source.Links.GetValueOrDefault(Str(link["field"]) ?? "") is not { } links)
            return "1 = 0";
        string id;
        if (link["id"] is JsonObject by)
        {
            var conditions = new List<string>();
            foreach (var (field, value) in by["match"] as JsonObject ?? [])
            {
                if (source.Columns.GetValueOrDefault(field) is not { } matched || value is not JsonValue) return "1 = 0";
                conditions.Add($"{matched} = {param(AsText(value)!)}");
            }
            if (conditions.Count == 0 || !source.Columns.TryGetValue("id", out var sourceId)) return "1 = 0";
            id = $"(SELECT TOP (1) {sourceId} FROM {source.Table} WHERE {string.Join(" AND ", conditions)})";
        }
        else if (RecordLookups.Id(AsText(link["id"])) is { } given) id = param(given);
        else return "1 = 0";
        return $"{column} IN (SELECT l.{links.Value} FROM {links.Links} l WHERE l.{links.Key} = {id}{links.Only("AND", "l.")})";
    }
}
