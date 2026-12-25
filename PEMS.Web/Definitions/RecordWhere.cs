using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (wave 2, P8): what a record where says beyond "field: value" and the operator form (RecordFilter.Fixed, RecordFilter.Operators), in the words the entity grid and the row
// access already use. Every part is optional: a where without them reads exactly as before.
//   "work-space": "param:id"            the request's parameter, bound on the server as the entity grid binds it (EntityFilters.BindParams): a missing required one reads no row,
//   "sprint": "param:sprintId?"         a missing optional one drops only its condition
//   "id": { "in": "param:ids" }         a list the request gives as one text (RecordWhereLists.cs)
//   "due-date": { "lt": "$today" }      the day of the read ("$now": its time, as before)
//   "assigned-to": "$userEmployee"      the user's employee; "$userId" the user's id; "$userDepartment" the department and "$userDisciplines" the discipline of the user's employee (the row-access words)
//   "$or": [ { ... }, { ... } ]         2 to 10 groups, each a where of this grammar without "$or"
//   "exists" / "notExists": { "model": "m.x" | "entity": "Name", "match": { memberField: ownField }, "user" | "userId" | "employee": memberField, "where": { memberField: value }, "activeEmployee": true }
//                                       a membership sub-select; without a user column a plain existence
//                                       SCRUM-1133: a value of its "where" may be one of the user words above ("$userDisciplines": the member row is of the reader's discipline)
//                                       SCRUM-1250 (ERP round 1): without "match" (then "where" is required) the existence does not depend on the row: any member row with those values
//   "candidate": true                   the user is a selected candidate of the open flow task of the row, "waiting for me" (SCRUM-1069)
//   "work-space.owner-department": 5    one level through a lookup to a model: the rows whose lookup points to a row of the target with that value (it filters, it shows nothing)
//                                       SCRUM-1350: "order.exists": { ... } asks an existence of that row (match names the fields of the lookup's target), e.g. the lines of every order that
//                                       shares the group of one order: { "model": "shop.order", "match": { "group": "group" }, "where": { "id": "param:id" } }
// SCRUM-1250 (wave 2, P4), on the linked ids of a link-list field (ModelAdoption.Links):
//   "id": { "linkedFrom": { "model": "m.x", "field": "related", "id": "param:id" } }   the rows the record m.x/id links to; "linkedTo": the rows that link to it;
//   "id" may be { "match": { "code": "param:code" } }: the source row found by its fields
// SCRUM-1250 (ERP round 1): "owner": { "inTree": { entity, parent, of, side, orEmpty } }: a node of a tree with its ancestors or descendants (RecordTreeWhere)

// SCRUM-1087: "order": { "inRows": { model, take, where } }: the rows whose field holds a value of the other model's rows that where keeps (RecordRowsIn)
//             "date": { "period": { type, from, to } }: the day, month or range of a report (RecordPeriodWhere)
public static class RecordWhere
{
    public const string Exists = "exists", NotExists = "notExists", LinkedFrom = "linkedFrom", LinkedTo = "linkedTo";
    public const string Today = "$today";
    /// <summary>SCRUM-1250 (G6): <c>"$expr": "row['due-date'] != null &amp;&amp; row['due-date'] &lt; today() &amp;&amp; row['is-active']"</c>: a condition over the row's own columns in the expression language, run in the database
    /// (the same text a computed column of a grid has), so an aggregate, an option list or a measure may count or list the rows a computed column marks. Only the subset <see cref="CompiledExpression.ToSql"/> names.</summary>
    public const string ExprKey = "$expr";
    private const int MaxExpr = 600;

    /// <summary>SCRUM-1250 (wave 2c): whether the expression has a database form (every column answers; the names are the member's, so only the shape is tested here).</summary>
    private static bool CanTranslate(CompiledExpression compiled)
    {
        try { compiled.ToSql(_ => ("c", false), DateTime.Now); return true; }
        catch (ExpressionException) { return false; }
    }

    /// <summary>The column names an <see cref="ExprKey"/> expression reads, or null when it does not compile or has no SQL form.</summary>
    public static IReadOnlyList<string>? ExprNames(string? source)
    {
        if (source is null || source.Length is 0 or > MaxExpr || !ExpressionCompiler.TryCompile(source, out var compiled, out _, ["row"])) return null;
        var names = new List<string>();
        try { var (_, cond) = compiled!.ToSql(n => { names.Add(n); return ("[x]", false); }, DateTime.Now); return cond ? names : null; }
        catch (ExpressionException) { return null; }
    }
    public const int MaxOr = 10;

    /// <summary>SCRUM-1069: <c>"candidate": true</c>: the rows whose open flow task the user is a selected candidate of ("waiting for me"), as the row access says it (<see cref="RecordRowAccess.CandidateCondition"/>).</summary>
    private static bool IsCandidate(string name, JsonNode? value) => name == RecordRowAccess.Candidate && value is JsonValue v && v.TryGetValue<bool>(out var on) && on;

    /// <summary>
    /// SCRUM-1250 (wave 2c): <c>"status": { "byParam": "statusCategory", "map": { "ToDo": "open", "Done": { "in": ["completed", "cancelled"] } }, "other": ..., "missing": ... }</c>: the condition on the
    /// field is chosen by the request's parameter (read as <c>param:</c> is): a value of <c>map</c> gives the condition it names (a plain value, an operator form, a user word such as
    /// <c>$userEmployee</c>); another value gives <c>other</c> (default: equals that value); no value gives <c>missing</c> (default: no condition). Only at the top level of a where.
    /// </summary>
    public const string ByParam = "byParam";

    private static readonly CatalogInputs ByParamKeys = CatalogInputs.Of("where.byParam");

    /// <summary>The shape of a <see cref="ByParam"/> entry: the parameter's name, a map of 1 to 20 conditions and the optional <c>other</c> and <c>missing</c> conditions.</summary>
    public static bool ByParamShape(JsonObject by)
    {
        bool Condition(JsonNode? c) => c is JsonValue || c is JsonObject && IsWhere(new JsonObject { ["f"] = c.DeepClone() }, requireEntry: true);
        return by.All(p => ByParamKeys.Contains(p.Key)) && EntityJson.Str(by[ByParam]) is { } name && RecordLookups.Label.IsMatch(name)
            && (by["map"] is null || by["map"] is JsonObject { Count: >= 1 and <= 20 } map && map.All(m => Condition(m.Value)))
            && (by["other"] is null || Condition(by["other"])) && (by["missing"] is null || Condition(by["missing"]));
    }

    /// <summary>The where with each <see cref="ByParam"/> entry replaced by the condition its parameter chooses (see <see cref="ByParam"/>); the where itself when it has none.</summary>
    public static JsonObject? ExpandByParam(JsonObject? where, Func<string, string?>? parameter)
    {
        if (where is null || !where.Any(w => w.Value is JsonObject o && o.ContainsKey(ByParam))) return where;
        var expanded = new JsonObject();
        foreach (var (name, value) in where)
        {
            if (value is not JsonObject by || !by.ContainsKey(ByParam)) { expanded[name] = value?.DeepClone(); continue; }
            var text = parameter?.Invoke(EntityJson.Str(by[ByParam]) ?? "")?.Trim();
            JsonNode? chosen = string.IsNullOrEmpty(text) ? by["missing"]?.DeepClone()
                : by["map"] is JsonObject map && map[text] is { } mapped ? mapped.DeepClone()
                : by["other"]?.DeepClone() ?? new JsonObject { ["eq"] = text };
            if (chosen is not null) expanded[name] = chosen;
        }
        return expanded;
    }

    private static IModel? _model;
    private static readonly ConcurrentDictionary<string, AdoptedTable?> Entities = new(StringComparer.Ordinal);

    /// <summary>The EF model the <c>entity</c> of an <c>exists</c> is resolved from (given once at start; a test may give its own).</summary>
    public static void UseModel(IModel model)
    {
        _model = model;
        Entities.Clear();
    }

    private static AdoptedTable? EntityTable(string name) => _model is null ? null : Entities.GetOrAdd(name, n => RecordRowAccess.EntityTable(_model, n));

    /// <summary>SCRUM-1250 (wave 2): the table of an entity with its one key column and its columns by property; null for an unknown entity or a key of more than one column.</summary>
    internal static (string Table, string Key, IReadOnlyDictionary<string, string> Columns)? EntityKeyTable(string name)
    {
        if (_model is null || EntityTable(name) is not { } table) return null;
        var key = _model.GetEntityTypes().FirstOrDefault(t => !t.IsOwned() && t.ClrType.Name == name && t.GetTableName() is not null)?.FindPrimaryKey()?.Properties;
        return key is { Count: 1 } && table.Columns.TryGetValue(key[0].Name, out var column) ? (table.Table, column, table.Columns) : null;
    }

    /// <summary>SCRUM-1111 (ERP finish B3): the foreign key column and the entity a single reference of an entity points to (its navigation, by name); null for an unknown one or a key of more than one column.</summary>
    internal static (string Column, string Entity)? EntityReference(string name, string navigation)
    {
        if (_model is null || EntityTable(name) is not { } table) return null;
        var reference = _model.GetEntityTypes().FirstOrDefault(t => !t.IsOwned() && t.ClrType.Name == name && t.GetTableName() is not null)?.FindNavigation(navigation);
        return reference is { IsOnDependent: true, ForeignKey.Properties: { Count: 1 } key } && table.Columns.TryGetValue(key[0].Name, out var column) ? (column, reference.TargetEntityType.ClrType.Name) : null;
    }

    /// <summary>SCRUM-1070: the table a one-column foreign key property of an entity points to, with its key and columns; null when the property is no such key.</summary>
    internal static (string Table, string Key, IReadOnlyDictionary<string, string> Columns)? PointedTable(string entity, string property)
        => _model?.GetEntityTypes().FirstOrDefault(t => !t.IsOwned() && t.ClrType.Name == entity)?.GetForeignKeys().FirstOrDefault(k => k.Properties.Count == 1 && k.Properties[0].Name == property) is { } key
            ? EntityKeyTable(key.PrincipalEntityType.ClrType.Name) : null;

    /// <summary>The own fields a where reads (the keys, the first part of a path, the own side of an exists match, the entries of the groups of <c>$or</c>): the names a start-up check holds against the record type.</summary>
    public static IEnumerable<string> FieldNames(JsonObject? where)
    {
        foreach (var (name, value) in where ?? [])
        {
            if (name == ExprKey) { foreach (var n in ExprNames(EntityJson.Str(value)) ?? []) yield return n; }
            else if (IsCandidate(name, value)) continue;   // SCRUM-1069: no field
            else if (name == RecordWhereWhen.Key) { foreach (var n in RecordWhereWhen.FieldNames(value)) yield return n; }   // SCRUM-1250 (ERP round 1)
            else if (name == RecordWhereGroups.AllKey) { foreach (var group in RecordWhereGroups.Groups(value)) foreach (var inner in FieldNames(group)) yield return inner; }   // SCRUM-1082
            else if (name == EntityFilters.OrKey) { foreach (var branch in (value as JsonArray ?? []).OfType<JsonObject>()) foreach (var inner in FieldNames(branch)) yield return inner; }
            else if (name is Exists or NotExists) { foreach (var own in ((value as JsonObject)?["match"] as JsonObject ?? []).Select(m => EntityJson.Str(m.Value)).OfType<string>()) yield return own; }
            else yield return name.Split('.')[0];
        }
    }

    /// <summary>The shape of a where (see <see cref="RecordFilter.IsWhere"/>, which asks this): the plain and operator forms, and the parts of this file.</summary>
    public static bool IsWhere(JsonNode? node, bool requireEntry, bool inOr = false)
    {
        static bool Plain(JsonNode? v) => v is JsonValue;
        static bool IsProperty(string? name) => name is { Length: > 0 and <= 64 } && char.IsAsciiLetter(name[0]) && name.All(char.IsAsciiLetterOrDigit);
        if (node is not JsonObject where || requireEntry && where.Count == 0) return false;
        foreach (var (name, value) in where)
        {
            if (name == ExprKey) { if (ExprNames(EntityJson.Str(value)) is null) return false; continue; }   // SCRUM-1250 (G6)
            if (name == RecordWhereWhen.Key) { if (inOr || !RecordWhereWhen.Shape(value, where)) return false; continue; }   // SCRUM-1250 (ERP round 1)
            if (name == RecordWhereGroups.AllKey) { if (!RecordWhereGroups.AllShape(value)) return false; continue; }   // SCRUM-1082
            if (name == EntityFilters.OrKey)
            {
                if (inOr || value is not JsonArray { Count: >= 2 and <= MaxOr } branches || branches.Any(b => !IsWhere(b, requireEntry: true, inOr: true))) return false;
                continue;
            }
            // SCRUM-1350: "<lookup>.exists" / "<lookup>.notExists": the membership sub-select asked of the row the lookup points to (Special reads it as any path)
            var path = name.Split('.');
            if (name is Exists or NotExists || path.Length == 2 && RecordSql.IsName(path[0]) && path[1] is Exists or NotExists)
            {
                if (value is not JsonObject e) return false;
                // SCRUM-1250 (ERP round 1): without "match" the member rows are not tied to the row: "a member row with these where values exists at all" (see ExistsSql)
                var match = e["match"] as JsonObject ?? [];
                if (e["match"] is null ? e["where"] is not JsonObject { Count: > 0 } : match.Count is 0 or > RecordRowAccess.MaxMatch) return false;
                var entity = e["entity"] is not null;
                bool Member(string? n) => entity ? IsProperty(n) : Slug.IsValid(n);
                if (entity ? !IsProperty(EntityJson.Str(e["entity"])) || e["model"] is not null : !RecordSql.IsModelKey(EntityJson.Str(e["model"]), out _, out _)) return false;
                if (match.Any(m => !Member(m.Key) || !RecordSql.IsName(EntityJson.Str(m.Value)))) return false;
                if (e.Any(p => !CatalogInputs.Of("where.exists").Contains(p.Key)) || !RecordWhereGroups.ExistsShape(e)) return false;
                if (e["expr"] is { } memberExpr && !(EntityJson.Str(memberExpr) is { Length: > 0 and <= MaxExpr } memberText && ExpressionCompiler.TryCompile(memberText, out var memberCompiled, out _, ["row"]) && CanTranslate(memberCompiled))) return false;   // SCRUM-1250 (wave 2c)
                if (e[RecordRowAccess.ActiveEmployee] is { } activeOnly && !(activeOnly is JsonValue av && av.TryGetValue<bool>(out _))) return false;   // SCRUM-1250 (wave 2)
                if (new[] { "user", "userId", "employee", RecordWhereGroups.Department }.Count(k => e[k] is not null) > 1 || new[] { "user", "userId", "employee", RecordWhereGroups.Department }.Any(k => e[k] is not null && !Member(EntityJson.Str(e[k])))) return false;
                if (e["where"] is { } inner && (inner is not JsonObject w || w.Any(p => !Member(p.Key) || !RecordWhereGroups.MemberShape(p.Value)))) return false;
                continue;
            }
            if (path.Length > 2 || path.Any(part => !RecordSql.IsName(part))) return false;
            if (value is null || Plain(value)) continue;
            if (value is JsonObject byEntry && byEntry.ContainsKey(ByParam)) { if (inOr || !ByParamShape(byEntry)) return false; continue; }   // SCRUM-1250 (wave 2c)
            if (value is not JsonObject ops || ops.Count == 0) return false;
            foreach (var (op, operand) in ops)
            {
                var fits = op switch
                {
                    "in" or "notIn" => operand is JsonArray list && list.Count is >= 1 and <= 50 && list.All(Plain) || RecordWhereLists.IsShape(operand),   // SCRUM-1374: or a list of the request
                    EntityFilters.IsNull => operand is JsonValue b && b.TryGetValue<bool>(out _),
                    RecordThreads.Key => !inOr && ops.Count == 1 && RecordThreads.IsShape(operand),   // SCRUM-1082
                    RecordDateRange.Key => !inOr && ops.Count == 1 && RecordDateRange.IsShape(operand),   // SCRUM-1082
                    LinkedFrom or LinkedTo => ops.Count == 1 && operand is JsonObject link && RecordSql.IsModelKey(EntityJson.Str(link["model"]), out _, out _) && Slug.IsValid(EntityJson.Str(link["field"]))
                        && link.Count == 3 && (Plain(link["id"]) || link["id"] is JsonObject { Count: 1 } by && by["match"] is JsonObject { Count: >= 1 and <= 3 } found && found.All(m => Slug.IsValid(m.Key) && Plain(m.Value))),
                    RecordTreeWhere.Key => !inOr && ops.Count == 1 && RecordTreeWhere.IsShape(operand),   // SCRUM-1250 (ERP round 1): a node of a tree with its ancestors or descendants
                    RecordRowsIn.Key => ops.Count == 1 && RecordRowsIn.IsShape(operand),   // SCRUM-1087
                    RecordPeriodWhere.Key => ops.Count == 1 && RecordPeriodWhere.IsShape(operand),   // SCRUM-1087
                    _ => RecordFilter.WhereOperators.Contains(op) && Plain(operand) || RecordWhereDays.IsShape(op, operand)   // SCRUM-1398: the rows of a day
                        || op == RecordEndlessWhere.Key && !inOr && ops.Count == 1 && RecordEndlessWhere.IsShape(operand)   // SCRUM-1111 (ERP finish B3): the rows in or under a loop of parents
                        || op == RecordOwnTreeWhere.Key && !inOr && ops.Count == 1 && RecordOwnTreeWhere.IsShape(operand),   // SCRUM-1086 (ERP finish B3): the rows of the tree a row stands in
                };
                if (!fits) return false;
            }
        }
        return true;
    }

    /// <summary>
    /// The where a read applies: its parameters bound from the request (<paramref name="parameter"/> gives a value by name; null: the read has no request) and the target models of its
    /// paths given to <paramref name="filter"/>. A missing required parameter makes the filter keep no row and answers null. A where without these parts is answered as it is.
    /// </summary>
    public static async Task<JsonObject?> PrepareAsync(IServiceProvider services, RecordFilter filter, RecordType type, JsonObject? where, Func<string, string?>? parameter, CancellationToken ct)
    {
        if (where is null) return null;
        where = RecordWhereWhen.Apply(where, parameter, await RecordWhereWhen.HeldAsync(services, where));   // SCRUM-1250 (ERP round 1): before the parameters are bound, the inner wheres may hold them
        if (RecordTreeWhere.Has(where)) where = await RecordTreeWhere.ResolveAsync(services, where, parameter, ct);   // SCRUM-1250 (ERP round 1): before the parameters are bound, the entry carries its own
        where = ExpandByParam(where, parameter);   // SCRUM-1250 (wave 2c)
        where = RecordDateRange.Resolve(await RecordThreads.ResolveAsync(services, type, where, parameter, ct), parameter, DateTime.Today);   // SCRUM-1082
        if (where is not null) where = await RecordRowsIn.ResolveAsync(services, filter, RecordPeriodWhere.Resolve(where, parameter, DateTime.Now), parameter, ct);   // SCRUM-1087: before the parameters are bound, both read their own
        if (where is not null && RecordWhereLists.Has(where)) where = RecordWhereLists.Resolve(where, parameter);   // SCRUM-1374: before the parameters are bound, a list reads its own
        if (where is null || EntityFilters.HasParam(where) && (where = EntityFilters.BindParams(where, parameter ?? (_ => null))) is null)
        {
            filter.Add("1 = 0");
            return null;
        }
        if (RecordWhereDays.Has(where) && (where = RecordWhereDays.Resolve(where, DateTime.Today)) is null) { filter.Add("1 = 0"); return null; }   // SCRUM-1398: a text that is no day keeps no row
        if (RecordEndlessWhere.Has(where)) where = await RecordEndlessWhere.ResolveAsync(services, type, where, ct);   // SCRUM-1111 (ERP finish B3)
        if (RecordOwnTreeWhere.Has(where)) where = await RecordOwnTreeWhere.ResolveAsync(services, type, where, ct);   // SCRUM-1086 (ERP finish B3)
        static IEnumerable<string> Keys(JsonObject w) => w.Select(e => e.Key).Concat((w[EntityFilters.OrKey] as JsonArray ?? []).OfType<JsonObject>().SelectMany(b => b.Select(e => e.Key)));
        var paths = Keys(where).Concat(RecordWhereGroups.Groups(where[RecordWhereGroups.AllKey]).SelectMany(Keys)).Where(k => k.Contains('.')).ToList();   // SCRUM-1082: the groups of $all too
        if (paths.Count == 0) return where;
        var targets = new Dictionary<string, RecordType>(StringComparer.Ordinal);
        foreach (var lookup in paths.Select(p => p.Split('.')[0]).Distinct(StringComparer.Ordinal))
            if (type.Field(lookup) is { Type: "lookup", Target: { } targetKey } && RecordSql.IsModelKey(targetKey, out _, out _)
                && await services.GetRequiredService<RecordTypeRegistry>().GetAsync(targetKey, ct) is { } target) targets[lookup] = target;
        filter.Targets = targets;
        return where;
    }

    /// <summary>The value a where entry holds with <c>"$today"</c> replaced by the day of the read (a plain value or the operand of an operator), so the type conversion of the field reads it.</summary>
    internal static JsonNode? Dated(JsonNode? value)
    {
        static string Day() => DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (EntityJson.Str(value) == Today && value is JsonValue) return JsonValue.Create(Day());
        if (value is not JsonObject ops || !ops.Any(o => o.Value is JsonValue && EntityJson.Str(o.Value) == Today)) return value;
        var dated = new JsonObject();
        foreach (var (op, operand) in ops) dated[op] = operand is JsonValue && EntityJson.Str(operand) == Today ? JsonValue.Create(Day()) : operand?.DeepClone();
        return dated;
    }

    /// <summary>
    /// Adds the condition of one where entry when it is one of this file's parts; false when it is a plain or operator entry, which <see cref="RecordFilter.Fixed"/> then reads as before.
    /// A part that is not set up (an unknown member, a path that is not a lookup to a model) keeps no row or is refused: it never widens the read.
    /// </summary>
    internal static bool Special(RecordFilter filter, RecordType type, string name, JsonNode? value, string? userName)
    {
        if (name == ExprKey)   // SCRUM-1250 (G6)
        {
            var compiled = ExpressionCompiler.Compile(EntityJson.Str(value) ?? "", ["row"]);
            var (sql, _) = compiled.ToSql(n => RecordFields.Of(type, n) is { } f ? (RecordSql.Column(type, n), f.Type == "bool") : throw new GridQueryException($"'{n}' is not a field of {type.Key}."), DateTime.Now);
            filter.Add("(" + sql + ")");
            return true;
        }
        if (IsCandidate(name, value)) { filter.Add(RecordRowAccess.CandidateCondition(type, userName, filter.Param)); return true; }   // SCRUM-1069
        if (name == RecordWhereWhen.Key) { filter.Add("1 = 0"); return true; }   // SCRUM-1250 (ERP round 1): a read that did not prepare its where keeps no row (never a wider read)
        if (name == EntityFilters.OrKey)
        {
            var groups = (value as JsonArray ?? []).OfType<JsonObject>().Select(branch =>
            {
                var inner = filter.Branch();
                inner.Fixed(branch, userName);
                return "(" + inner.Condition + ")";
            }).ToList();
            filter.Add(groups.Count == 0 ? "1 = 0" : "(" + string.Join(" OR ", groups) + ")");
            return true;
        }
        if (name == RecordWhereGroups.AllKey)   // SCRUM-1082
        {
            foreach (var group in RecordWhereGroups.Groups(value))
            {
                var inner = filter.Branch();
                inner.Fixed(group, userName);
                filter.Add("(" + inner.Condition + ")");
            }
            return true;
        }
        if (name is Exists or NotExists)
        {
            filter.Add((name == NotExists ? "NOT " : "") + ExistsSql(type, value as JsonObject, userName, filter.Param));
            return true;
        }
        if (name.Contains('.'))
        {
            var parts = name.Split('.');
            if (parts.Length != 2 || type.Field(parts[0]) is not { Type: "lookup" } || filter.Targets?.GetValueOrDefault(parts[0]) is not { } target)
                throw new GridQueryException($"'{name}' is not a field of a model the lookup '{parts[0]}' of {type.Key} points to.");
            var inner = filter.Branch(target);
            inner.Fixed(new JsonObject { [parts[1]] = value?.DeepClone() }, userName);
            filter.Add($"{RecordSql.Column(type, parts[0])} IN (SELECT {RecordSql.Sys(target, "id")} FROM {RecordSql.Quoted(target.Key)} WHERE {inner.Condition})");
            return true;
        }
        if (value is JsonValue && EntityJson.Str(value) is { } userWord && IsUserWord(userWord))
        {
            if (RecordFields.Of(type, name) is null) throw new GridQueryException($"'{name}' is not a field of {type.Key}.");
            filter.Add(UserWordSql(RecordSql.Column(type, name), userWord, userName, filter.Param));
            return true;
        }
        if (value is JsonObject { Count: 1 } inTree && inTree[RecordTreeWhere.Key] is JsonObject tree)   // SCRUM-1250 (ERP round 1)
        {
            if (RecordFields.Of(type, name) is null) throw new GridQueryException($"'{name}' is not a field of {type.Key}.");
            filter.Add(RecordTreeWhere.Sql(RecordSql.Column(type, name), tree));
            return true;
        }
        if (RecordRowsIn.Add(filter, type, name, value, userName)) return true;   // SCRUM-1087
        if (value is JsonObject { Count: 1 } linked && (linked[LinkedFrom] ?? linked[LinkedTo]) is JsonObject link)
        {
            if (RecordFields.Of(type, name) is null) throw new GridQueryException($"'{name}' is not a field of {type.Key}.");
            filter.Add(LinkedSql(RecordSql.Column(type, name), link, from: linked[LinkedFrom] is not null, filter.Param));
            return true;
        }
        if (value is JsonObject { Count: 1 } endless && endless.ContainsKey(RecordEndlessWhere.Key))   // SCRUM-1111 (ERP finish B3)
        {
            filter.Add(RecordEndlessWhere.Sql(RecordSql.Sys(type, "id"), endless[RecordEndlessWhere.Key]));
            return true;
        }
        return false;
    }

    /// <summary>
    /// SCRUM-1250 (P4): the rows a link-list field links: <c>column IN (SELECT value FROM links WHERE key = id)</c> (<paramref name="from"/>), or the reverse (the rows that link to the
    /// record). "1 = 0" when the model has no such link list or the id is not a whole number.
    /// </summary>
    public static string LinkedSql(string column, JsonObject link, bool from, Func<object?, string> param)
    {
        if (EntityJson.Str(link["model"]) is not { } modelKey || ModelAdoptions.TableOf(modelKey) is not { } source || source.Links.GetValueOrDefault(EntityJson.Str(link["field"]) ?? "") is not { } links) return "1 = 0";
        string id;
        if (link["id"] is JsonObject by)
        {
            var conditions = new List<string>();
            foreach (var (field, value) in by["match"] as JsonObject ?? [])
            {
                if (source.Columns.GetValueOrDefault(field) is not { } matched || value is not JsonValue) return "1 = 0";
                conditions.Add($"{matched} = {param(EntityJson.Str(value) ?? value.ToJsonString())}");
            }
            if (conditions.Count == 0 || !source.Columns.TryGetValue("id", out var sourceId)) return "1 = 0";
            id = $"(SELECT TOP (1) {sourceId} FROM {source.Table} WHERE {string.Join(" AND ", conditions)})";
        }
        else if (RecordLookups.Id(EntityJson.Str(link["id"]) ?? link["id"]?.ToJsonString()) is { } given) id = param(given);
        else return "1 = 0";
        return from ? $"{column} IN (SELECT l.{links.Value} FROM {links.Links} l WHERE l.{links.Key} = {id}{links.Only("AND", "l.")})" : $"{column} IN (SELECT l.{links.Key} FROM {links.Links} l WHERE l.{links.Value} = {id}{links.Only("AND", "l.")})";
    }

    /// <summary>
    /// The membership sub-select of an <c>exists</c> on rows of <paramref name="type"/> read from its own table (no alias): a row of the member model or entity matches the row, holds the
    /// <c>where</c> values and, when a user column is named, names the user (the forms of <see cref="RecordRowAccess.ExistsCondition"/>). "1 = 0" for a membership that is not set up, or
    /// names a user column while there is no user (fail closed; under <c>notExists</c> it then keeps every row the rest of the where keeps, as "no such member row" says).
    /// </summary>
    public static string ExistsSql(RecordType type, JsonObject? exists, string? userName, Func<object?, string> param)
    {
        if (exists is null) return "1 = 0";
        // SCRUM-1250 (ERP round 1): no "match" = an existence that does not depend on the row (it needs a where): with "$or" of an exists and such a notExists a list is narrowed by a
        // map table only while the map has a row for the asked value ("no map row means every row")
        if (exists["match"] is not JsonObject match) { if (exists["where"] is not JsonObject { Count: > 0 }) return "1 = 0"; match = []; }
        else if (match.Count == 0) return "1 = 0";
        var userKey = new[] { "user", "userId", "employee", RecordWhereGroups.Department }.FirstOrDefault(k => exists[k] is not null);
        if (userKey is not null && userName is null) return "1 = 0";
        string table;
        Func<string?, string?> memberColumn;
        if (EntityJson.Str(exists["entity"]) is { } entityName)
        {
            if (EntityTable(entityName) is not { } entityTable) return "1 = 0";
            table = entityTable.Table;
            memberColumn = n => n is null ? null : entityTable.Columns.GetValueOrDefault(n);
        }
        else
        {
            if (EntityJson.Str(exists["model"]) is not { } modelKey || !RecordSql.IsModelKey(modelKey, out _, out _)) return "1 = 0";
            table = RecordSql.Quoted(modelKey);
            var adopted = ModelAdoptions.TableOf(modelKey);
            memberColumn = n => !Slug.IsValid(n) ? null : adopted is not null ? adopted.Columns.GetValueOrDefault(n!) : ModelSql.Name(n!);
        }
        // SCRUM-1250 (wave 2c): a stored column that is an expression (an adopted status stored under another name) is read as it is, not as a column of the member table
        static string Member(string column) => column.StartsWith('(') ? column : "w_m." + column;
        var conditions = new List<string>();
        foreach (var (member, own) in match)
        {
            if (memberColumn(member) is not { } memberCol || EntityJson.Str(own) is not { } ownName || RecordFields.Of(type, ownName) is null) return "1 = 0";
            var ownColumn = RecordSql.Column(type, ownName);
            conditions.Add($"{Member(memberCol)} = {(ownColumn.StartsWith('[') ? RecordSql.Quoted(type.Key) + "." : "")}{ownColumn}");
        }
        if (userKey is not null)
        {
            if (memberColumn(EntityJson.Str(exists[userKey])) is not { } userCol) return "1 = 0";
            var who = userKey == "user" ? null : RecordWhereGroups.UserCondition(exists, userName!, param);   // SCRUM-1082: the reader, or who handed their work to the reader
            if (userKey != "user" && who is null) return "1 = 0";
            conditions.Add(userKey switch
            {
                "userId" => $"{Member(userCol)} IN (SELECT w_u.[Id] FROM [AspNetUsers] w_u WHERE {who})",
                "employee" => $"{Member(userCol)} IN (SELECT w_u.[EmployeeId] FROM [AspNetUsers] w_u WHERE {who} AND w_u.[EmployeeId] IS NOT NULL)",
                RecordWhereGroups.Department => $"{Member(userCol)} IN (SELECT w_e.[DepartmentId] FROM [Employees] w_e INNER JOIN [AspNetUsers] w_u ON w_u.[EmployeeId] = w_e.[EmployeeId] WHERE {who})",
                _ => $"{Member(userCol)} = {param(userName)}",
            });
        }
        foreach (var (member, value) in exists["where"] as JsonObject ?? [])
        {
            if (memberColumn(member) is not { } whereCol || !RecordWhereGroups.MemberShape(value)) return "1 = 0";
            if (value is JsonObject operators) { conditions.Add(RecordWhereGroups.MemberCondition(Member(whereCol), operators, param)); continue; }   // SCRUM-1082
            if (value is JsonValue && EntityJson.Str(value) is { } userWord && IsUserWord(userWord)) { conditions.Add(UserWordSql(Member(whereCol), userWord, userName, param)); continue; }   // SCRUM-1133
            object? plain = value is JsonValue v ? (v.TryGetValue<bool>(out var b) ? b : v.TryGetValue<decimal>(out var d) ? d : EntityJson.Str(v)) : null;
            conditions.Add(plain is null ? $"{Member(whereCol)} IS NULL" : $"{Member(whereCol)} = {param(plain)}");
        }
        if (exists[RecordWhereGroups.Under] is JsonObject under)   // SCRUM-1082
        {
            if (memberColumn(EntityJson.Str(under["member"])) is not { } underCol) return "1 = 0";
            conditions.Add(RecordWhereGroups.UnderCondition(under, Member(underCol), userName, param));
        }
        // SCRUM-1250 (wave 2c): "expr": a condition over the member row in the expression language (the subset of ExprKey, columns of the member), e.g. a due date of the member row that has passed
        if (EntityJson.Str(exists["expr"]) is { } memberExpr)
        {
            if (!ExpressionCompiler.TryCompile(memberExpr, out var compiled, out _, ["row"])) return "1 = 0";
            string sql;
            try { (sql, _) = compiled.ToSql(n => memberColumn(n) is { } c ? ($"w_m.{c}", false) : null, DateTime.Now); }
            catch (ExpressionException) { return "1 = 0"; }
            conditions.Add("(" + sql + ")");
        }
        // SCRUM-1250 (wave 2): "activeEmployee": true, as in a row access rule: only while the user's employee is active
        if (exists[RecordRowAccess.ActiveEmployee] is JsonValue aev && aev.TryGetValue<bool>(out var activeEmployee) && activeEmployee) conditions.Add(RecordRowAccess.ActiveEmployeeCondition(userName, param));
        return $"EXISTS (SELECT 1 FROM {table} w_m WHERE {string.Join(" AND ", conditions)})";
    }

    /// <summary>One of the words that stand for the reader: $userEmployee, $userId, $userDepartment, $userDisciplines.</summary>
    private static bool IsUserWord(string word)
        => word is RecordRowAccess.UserEmployee or RecordRowAccess.UserId or RecordRowAccess.UserDepartment or RecordRowAccess.UserDisciplines;

    /// <summary>The column holds what the word says of the reader (the sub-selects of the row access, word for word); nothing without a reader.</summary>
    private static string UserWordSql(string column, string word, string? userName, Func<object?, string> param)
        => userName is null ? "1 = 0" : word switch
        {
            RecordRowAccess.UserDepartment => $"{column} IN (SELECT e.[DepartmentId] FROM [Employees] e INNER JOIN [AspNetUsers] u ON u.[EmployeeId] = e.[EmployeeId] WHERE u.[UserName] = {param(userName)})",
            RecordRowAccess.UserDisciplines => $"{column} IN (SELECT e.[DisciplineId] FROM [Employees] e INNER JOIN [AspNetUsers] u ON u.[EmployeeId] = e.[EmployeeId] WHERE u.[UserName] = {param(userName)})",   // SCRUM-1087
            RecordRowAccess.UserId => $"{column} IN (SELECT u.[Id] FROM [AspNetUsers] u WHERE u.[UserName] = {param(userName)} AND u.[Id] IS NOT NULL)",
            _ => $"{column} IN (SELECT u.[EmployeeId] FROM [AspNetUsers] u WHERE u.[UserName] = {param(userName)} AND u.[EmployeeId] IS NOT NULL)",
        };

    /// <summary>
    /// SCRUM-1250 (wave 2, P7): the distinct values of the member field of a one-pair <c>match</c> over the member rows that hold the <c>where</c> values (an option list leaves the rows
    /// with these values out, <see cref="OptionInputs"/>); null for a membership that is not set up.
    /// </summary>
    public static string? MemberValuesSql(JsonObject? exclude, Func<object?, string> param)
    {
        if (exclude?["match"] is not JsonObject { Count: 1 } match) return null;
        if (SetTable(exclude) is not { } set) return null;
        if (set.Column(match.First().Key) is not { } valueColumn) return null;
        var conditions = new List<string> { $"w_m.{valueColumn} IS NOT NULL" };
        if (SetConditions(exclude["where"] as JsonObject, set.Column, "w_m", param, depth: 0) is not { } more) return null;
        conditions.AddRange(more);
        return $"SELECT DISTINCT w_m.{valueColumn} FROM {set.Table} w_m WHERE {string.Join(" AND ", conditions)};";
    }

    /// <summary>The table of a set (<c>entity</c>, or <c>model</c> module.model) and the column a name gives in it; null for a set that is not set up.</summary>
    private static (string Table, Func<string?, string?> Column)? SetTable(JsonObject set)
    {
        if (EntityJson.Str(set["entity"]) is { } entityName)
            return EntityTable(entityName) is { } entityTable ? (entityTable.Table, n => n is null ? null : entityTable.Columns.GetValueOrDefault(n)) : null;
        if (EntityJson.Str(set["model"]) is not { } modelKey || !RecordSql.IsModelKey(modelKey, out _, out _)) return null;
        var adopted = ModelAdoptions.TableOf(modelKey);
        return (RecordSql.Quoted(modelKey), n => !Slug.IsValid(n) ? null : adopted is not null ? adopted.Columns.GetValueOrDefault(n!) : ModelSql.Name(n!));
    }

    /// <summary>
    /// The conditions of a set's <c>where</c> over the alias: a plain value is equality (<c>null</c> is empty); a request parameter arrives bound as <c>{ "eq": value }</c>.
    /// SCRUM-1250 (wave 2d): <c>{ "from": { entity or model, "pick": field, "where": {...} } }</c> is a value read from another table, <c>column IN (SELECT pick ... WHERE ...)</c>
    /// (one level: the space of a key, the department of a space). Null when a name or a shape is not set up.
    /// </summary>
    private static List<string>? SetConditions(JsonObject? where, Func<string?, string?> column, string alias, Func<object?, string> param, int depth)
    {
        var conditions = new List<string>();
        foreach (var (member, given) in where ?? [])
        {
            if (column(member) is not { } whereCol) return null;
            if (given is JsonObject { Count: 1 } viaObject && viaObject["from"] is JsonObject from)
            {
                if (depth > 0 || SetTable(from) is not { } source || EntityJson.Str(from["pick"]) is not { } pick || source.Column(pick) is not { } pickColumn) return null;
                if (SetConditions(from["where"] as JsonObject, source.Column, "w_s", param, depth + 1) is not { } inner) return null;
                inner.Insert(0, $"w_s.{pickColumn} IS NOT NULL");
                conditions.Add($"{alias}.{whereCol} IN (SELECT w_s.{pickColumn} FROM {source.Table} w_s WHERE {string.Join(" AND ", inner)})");
                continue;
            }
            var value = given is JsonObject { Count: 1 } bound && bound.ContainsKey("eq") ? bound["eq"] : given;   // a request parameter arrives bound as { "eq": value } (EntityFilters.BindParams)
            if (value is JsonObject or JsonArray) return null;
            object? plain = value is JsonValue v ? (v.TryGetValue<bool>(out var b) ? b : v.TryGetValue<decimal>(out var d) ? d : EntityJson.Str(v)) : null;
            conditions.Add(plain is null ? $"{alias}.{whereCol} IS NULL" : $"{alias}.{whereCol} = {param(plain)}");
        }
        return conditions;
    }
}
