using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Grids;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>The read-time columns of a record grid (data source <c>provider: record</c>), worked out for the rows of the page after they are read, in this
/// order. <c>"on"</c> totals the child rows whose <c>parent</c> field (a lookup, or a number field) holds the value of the row's field <c>on</c> (the id when
/// it is "id"), so a count may follow a number that names a record by its id with the kind of record in <c>where</c>.</summary>
public static partial class RecordReadColumns
{
    public const int MaxColumns = 30, MaxLimit = 5000;
    public static readonly IReadOnlySet<string> Measures = new HashSet<string>(StringComparer.Ordinal) { "count", "sum", "min", "max", "latest", "list",
        Running };
    /// <summary><c>site</c> is the installation, as in <c>values.compute</c> (<see cref="ValuesComputeStep.Site"/>): its name, and <c>site.mail</c>, whether
    /// e-mail is switched on.</summary>
    public static readonly string[] Roots = ["row", "user", "site"];
    /// <summary><c>"measure": "running"</c>, on a source of the same model and with <c>on</c> = the field of <c>parent</c>.</summary>
    public const string Running = "running";
    /// <summary><c>"parent": "id"</c> with <c>on</c>: the row the field <c>on</c> points to itself, counted under the where (1 when it holds, else
    /// 0).</summary>
    private const string Itself = "id";
    private static string ParentColumn(RecordModel child, string parent) => parent == Itself ? RecordSql.Column(child, "id") : RecordSql.Column(child, parent);
    private static readonly CatalogInputs CountProperties = CatalogInputs.Of("count");

    /// <summary><c>"texts": { "Lead": { "fa": "...", "en": "..." } }</c> on a computed column: the text shown for a value of the expression, in the reader's
    /// language (a code as its name, a flag as a word).</summary>
    public static object? Text(JsonObject column, object? value, string? culture)
    {
        if (value is null || column["texts"] is not JsonObject texts) return value;
        var key = value switch { bool b => b ? "true" : "false", IFormattable f => f.ToString(null, CultureInfo.InvariantCulture), _ => value.ToString()
            ?? "" };
        if (texts[key] is not JsonObject text) return value is false ? null : value;   // a flag that is off and has no text shows nothing
        var fa = culture is not null && culture.StartsWith("fa", StringComparison.OrdinalIgnoreCase);
        return Str(text[fa ? "fa" : "en"]) ?? Str(text[fa ? "en" : "fa"]) ?? value;
    }

    public static object? Text(JsonObject column, object? value, string? culture, IReadOnlyDictionary<string, object?> row)
        => Text(column, value, culture) is var shown && shown is string text && !ReferenceEquals(shown, value)
            ? Slot.Replace(text, m => row.TryGetValue(m.Groups[1].Value, out var given) ? RowsPipelineStages.Text(given) ?? "" : m.Value) : shown;

    internal static readonly Regex Slot = new(@"\{([A-Za-z_][A-Za-z0-9_-]*)\}", RegexOptions.Compiled);

    private static RecordField? ParentField(RecordModel child, string? named, IReadOnlyDictionary<string, RecordModel> types)
    {
        if (RecordCountThrough.Of(named) is not { } path) return child.Field(named);
        return child.Field(path.Lookup) is { Type: "lookup", Target: { } middle } && types.TryGetValue(middle, out var between) ? between.Field(path.Field)
            : null;
    }

    /// <summary>The one read of a count for the parents <paramref name="ids"/>: a row per parent that has child rows (<c>k</c> the parent id, <c>v</c> the
    /// value), under the fixed where and the row access of the child.</summary>
    public static string CountSql(RecordModel child, JsonObject count, IReadOnlyCollection<int>? ids, IReadOnlyCollection<string> roles, string? userName,
        List<object?> parameters,
        IReadOnlyDictionary<string, RecordModel>? targets = null, RecordModel? between = null, RecordModel? own = null,
            IReadOnlyDictionary<string, RecordModel>? models = null)
    {
        var tree = own is null ? null : Str(count["tree"]);
        // the rows below each row, first so its parameters come first
        var nodes = tree is null ? null : TreeSql(own!, tree, ids ?? [], roles, userName, parameters);
        var filter = new RecordFilter(child, parameters) { Targets = targets };
        // a total of every child row shows a number, never a row
        if (!EveryRow(count)) RecordRowAccess.Apply(filter, child, roles, userName);
        filter.Fixed(count["where"] as JsonObject, userName);
        var measure = Str(count["measure"]) ?? "count";
        if (between is not null)   // the child rows name the record through another one
            return RecordCountThrough.Sql(child, between, Str(count["parent"])!, measure, Str(count["field"]), filter.Sql, ids, filter.Param);
        var parent = ParentColumn(child, Str(count["parent"])!);
        if (nodes is null) filter.Add(ids is null ? $"{parent} IS NOT NULL" : $"{parent} IN ({string.Join(", ", ids.Select(id => filter.Param(id)))})");
        // or the sum's expression
        var column = Str(count["field"]) is { } field ? RecordSql.Column(child, field) : RecordMeasureAction.SumSql(child, Str(count["expr"]));
        var id = RecordSql.Column(child, "id");
        var from = RecordSql.Quoted(child.Key) + filter.Sql;
        if (measure == Running)   // a row per row of the source: k is its own id
            return $"SELECT {id} AS [k], COALESCE(SUM({column}) OVER (PARTITION BY {parent} ORDER BY {id} ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), "
                + $"0) AS [v] FROM {from};";
        if (nodes is not null)
        {
            var counted = (Distinct(count) ? "DISTINCT " : "") + "x.[v]";
            return $"{nodes} SELECT t.[root] AS [k], COUNT({counted}) AS [v] FROM [t] t "
                + $"INNER JOIN (SELECT {parent} AS [k], {column ?? id} AS [v] FROM {from}) x ON x.[k] = t.[node] GROUP BY t.[root];";
        }
        if (measure == "latest") return LatestSql(child, count, parent, column, from);
        if (measure == "list" && Str(count["text"]) is { } text) return TextsSql(child, count, text, parent, from, filter, models);
        // the values of the field of the child rows of each parent as one comma list (the ids a card may be dropped on)
        if (measure == "list")
            return $"SELECT {parent} AS [k], STRING_AGG(CONVERT(nvarchar(60), {column}), ',') WITHIN GROUP (ORDER BY {column}) AS [v] FROM {from} GROUP BY "
                + $"{parent};";
        return $"SELECT {parent} AS [k], {Aggregate(count, measure, column)} AS [v] FROM {from} GROUP BY {parent};";
    }

    private static string Aggregate(JsonObject count, string measure, string? column) => measure switch
    {
        "count" => Distinct(count) ? $"COUNT(DISTINCT {column})" : "COUNT(*)",
        "sum" => $"COALESCE(SUM({column}), 0)",
        "min" => $"MIN({column})",
        _ => $"MAX({column})",
    };

    // the field of the newest child row by order, then by id (as the stored rollup)
    private static string LatestSql(RecordModel child, JsonObject count, string parent, string? column, string from)
    {
        var order = Str(count["order"]) is { } by ? RecordSql.Column(child, by) + " DESC, " : "";
        var newest = $"ROW_NUMBER() OVER (PARTITION BY {parent} ORDER BY {order}{RecordSql.Column(child, "id")} DESC)";
        return $"SELECT x.[k], x.[v] FROM (SELECT {parent} AS [k], {column} AS [v], {newest} AS [n] FROM {from}) x WHERE x.[n] = 1;";
    }

    // one composed text per child row, in the order of the child rows; the texts are worked out in an inner select: an aggregate cannot be over an expression
    // that holds a sub-select (a property of a looked-up row)
    private static string TextsSql(RecordModel child, JsonObject count, string text, string parent, string from, RecordFilter filter,
        IReadOnlyDictionary<string, RecordModel>? models)
    {
        var by = Str(count["order"]) is { } order ? RecordSql.Column(child, order) : "NULL";
        var separator = filter.Param(Str(count["separator"]) ?? ", ");
        var composed = RecordListTexts.Sql(child, text, filter.Param, models);
        return $"SELECT x.[k], STRING_AGG(CONVERT(nvarchar(max), x.[v]), {separator}) WITHIN GROUP (ORDER BY x.[o], x.[i], x.[v]) AS [v] "
            + $"FROM (SELECT {parent} AS [k], {composed} AS [v], {by} AS [o], {RecordSql.Column(child, "id")} AS [i] FROM {from}) x GROUP BY x.[k];";
    }

    private static string TreeSql(RecordModel own, string tree, IReadOnlyCollection<int> ids, IReadOnlyCollection<string> roles, string? userName,
        List<object?> parameters)
    {
        var filter = new RecordFilter(own, parameters);
        RecordRowAccess.Apply(filter, own, roles, userName);
        filter.Add(RecordSql.Column(own, "is-active") + " = 1");
        return $"WITH [n] AS (SELECT {RecordSql.Column(own, "id")} AS [id], {RecordSql.Column(own, tree)} AS [parent] FROM "
            + $"{RecordSql.Quoted(own.Key)}{filter.Sql}), "
            + $"[t] AS (SELECT [id] AS [root], [id] AS [node], 0 AS [level] FROM [n] WHERE [id] IN ({string.Join(", ", ids.Select(id => filter.Param(id)))}) "
            + $"UNION ALL SELECT t.[root], n.[id], t.[level] + 1 FROM [t] t INNER JOIN [n] n ON n.[parent] = t.[node] WHERE t.[level] < "
                + $"{RecordTrees.MaxDepth.ToString(CultureInfo.InvariantCulture)})";
    }

    /// <summary>Writes a count into the rows: the value read for the row's id, else 0 for a count or a sum and nothing for the others;
    /// <paramref name="values"/> null (the reader may not read the child) gives 0 for a count and nothing else.</summary>
    public static void FillCount(IReadOnlyList<Dictionary<string, object?>> rows, string name, string measure, IReadOnlyDictionary<int, object?>? values,
        string? on = null)
    {
        var zero = measure == "count" || measure is "sum" or Running && values is not null;
        foreach (var row in rows)
        {
            row[name] = zero ? 0 : null;
            if (values is not null && RecordLookups.Id(row.GetValueOrDefault(on ?? "id")) is { } id && values.TryGetValue(id, out var value)) row[name] = value;
        }
    }

    /// <summary>Writes the composed text columns into the rows (an empty text reads as nothing).</summary>
    public static void FillLabels(IReadOnlyList<Dictionary<string, object?>> rows, JsonArray? labels)
    {
        foreach (var l in (labels ?? []).OfType<JsonObject>())
            if (Str(l["name"]) is { } name && Str(l["template"]) is { } template)
                foreach (var row in rows) row[name] = RecordLookups.Compose(template, n => row.GetValueOrDefault(n));
    }

    /// <summary>Writes the computed columns into the rows, in order (a later one may read an earlier one).</summary>
    public static void FillComputed(IReadOnlyList<Dictionary<string, object?>> rows, JsonArray? computed, IReadOnlyDictionary<string, object?> user,
        IReadOnlyCollection<string> permissions, DateTime now, string? culture = null,
        IReadOnlyDictionary<string, object?>? site = null)
    {
        site ??= ValuesComputeStep.Site(null);
        foreach (var c in (computed ?? []).OfType<JsonObject>())
        {
            if (Str(c["name"]) is not { } name) continue;
            var compiled = ExpressionCompiler.TryCompile(Str(c["expression"]) ?? "", out var e, out _, Roots) ? e : null;
            foreach (var row in rows)
            {
                var roots = new Dictionary<string, object?> { ["row"] = new Dictionary<string, object?>(row, StringComparer.Ordinal), ["user"] = user,
                    ["site"] = site };
                row[name] = Text(c, Cell(compiled, new ExpressionContext(roots, now) { Permissions = permissions }), culture, row);
            }
        }
    }

    private static object? Cell(CompiledExpression? expression, ExpressionContext context)
    {
        try
        {
            return expression?.Evaluate(context) switch
            {
                double n when double.IsFinite(n) => n == Math.Floor(n) && Math.Abs(n) < 1e15 ? (object)(long)n : Math.Round((decimal)n, 6),
                bool b => b,
                string t => t,
                _ => null,
            };
        }
        catch (Exception e) when (e is ExpressionException or OverflowException) { return null; }
    }

    public static int? Limit(string? limit) => RecordLookups.Id(limit) is { } cap && cap is >= 1 and <= MaxLimit ? cap : null;

    /// <summary>The FROM of a capped read: the first <paramref name="cap"/> rows under the fixed conditions (<paramref name="fixedSql"/>: row access and the
    /// fixed where) in the default order, as a table of the same name parts, so the user's filters, search, sort and paging (<paramref name="userSql"/>) work
    /// within them.</summary>
    public static string CappedFrom(RecordModel type, int cap, string fixedSql, string defaultOrder, string userSql)
        => $" FROM (SELECT TOP ({cap.ToString(CultureInfo.InvariantCulture)}) * FROM {RecordSql.Quoted(type.Key)}{fixedSql} ORDER BY {defaultOrder}) AS "
            + $"[capped]{userSql}";

    /// <summary>Adds the counts, labels and computed columns of the request to the rows of the page.</summary>
    internal static async Task ApplyAsync(IServiceProvider services, PEMSDbContext db, IReadOnlyList<Dictionary<string, object?>> rows,
        IReadOnlyDictionary<string, string?> parameters,
        IReadOnlyCollection<string> roles, string? userName, Func<string, string?> parameter, CancellationToken ct)
    {
        JsonArray? List(string key) => parameters.Json(key) as JsonArray;
        var counts = List("counts");
        var labels = List("labels");
        var computed = List("computed");
        var sourced = List(RecordSourceCounts.Property);
        var nearest = List(RecordNearest.Property);
        if (rows.Count == 0 || counts is null && sourced is null && nearest is null && labels is null && computed is null) return;

        List<int> Ids(string column) => rows.Select(r => RecordLookups.Id(r.GetValueOrDefault(column))).OfType<int>().Distinct().ToList();
        var registry = services.GetRequiredService<RecordModelRegistry>();
        var ids = Ids("id");
        foreach (var c in (counts ?? []).OfType<JsonObject>())
        {
            var name = Str(c["name"])!;
            var measure = Str(c["measure"]) ?? "count";
            var on = Str(c["on"]);   // the parent lookup is matched to this field of the row instead of its id
            var keys = on is null ? ids : Ids(on);
            if (registry.IsOff(Str(c["model"]))) { FillCount(rows, name, measure, null, measure == Running ? null : on); continue; }
            var child = await registry.GetAsync(Str(c["model"]), ct) ?? throw new GridQueryException($"The count '{name}' is not set up.");
            // a tree count reads the rows' own type too, under the reader's access to it
            var own = c["tree"] is not null && await registry.GetAsync(parameters.GetValueOrDefault("model"), ct) is { } rowType
                ? await RecordRowAccess.BindAsync(services, rowType, roles, ct) : null;
            Dictionary<int, object?>? values = null;
            // The child's own read right, row grant and field rights: a reader without them sees no total of it or the permission the count names
            var shown = RecordListTexts.Fields(Str(c["text"])).Append(Str(c["field"])).OfType<string>();
            if (await RecordFieldGrants.ReaderAsync(services, child, c, RecordFieldGrants.CountNames(c), roles, ct) is { } seen
                && shown.All(n => child.Field(n)?.CanRead(roles) != false))
                values = await TotalsAsync(services, db, seen, c, keys, own, roles, userName, parameter, ct);
            FillCount(rows, name, measure, values, measure == Running ? null : on);
        }
        await RecordSourceCounts.FillAsync(services, rows, sourced, roles, userName, ct);
        await RecordNearest.FillAsync(services, db, rows, nearest, roles, userName, ct);
        FillLabels(rows, labels);
        if (computed is null) return;
        computed = await FillGatesAsync(services, db, rows, computed, parameters.GetValueOrDefault("model"), ids, roles, userName, ct);
        // a parameter column holds what the request gives, so an expression after it can compare a row with it (the row that is open in a thread)
        foreach (var c in Naming(computed, "param")) Fill(rows, c, _ => parameter(Str(c["param"])!));
        await FillRelationsAsync(services, db, rows, Naming(computed, "relation"), roles, userName, ct);
        computed = Without(computed, "param", "relation");
        var context = await RecordComputedSql.ContextAsync(services, db, computed.OfType<JsonObject>(), roles, userName, ct);
        FillComputed(rows, computed, (IReadOnlyDictionary<string, object?>)context.Roots["user"]!, context.Permissions!, context.Now,
            CultureInfo.CurrentUICulture.Name, (IReadOnlyDictionary<string, object?>)context.Roots["site"]!);
    }

    private static List<JsonObject> Naming(JsonArray columns, string key) => columns.OfType<JsonObject>().Where(c => Str(c[key]) is not null).ToList();

    private static JsonArray Without(JsonArray columns, params string[] keys)
        => new(columns.OfType<JsonObject>().Where(c => keys.All(k => c[k] is null)).Select(c => c.DeepClone()).ToArray());

    private static void Fill(IReadOnlyList<Dictionary<string, object?>> rows, JsonObject column, Func<Dictionary<string, object?>, object?> value)
    {
        var name = Str(column["name"])!;
        foreach (var row in rows) row[name] = value(row);
    }

    private static async Task<JsonArray> FillGatesAsync(IServiceProvider services, PEMSDbContext db, IReadOnlyList<Dictionary<string, object?>> rows,
        JsonArray computed, string? recordModel, List<int> ids,
        IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
    {
        var gates = Naming(computed, "gate");
        if (gates.Count == 0) return computed;
        var own = await services.GetRequiredService<RecordModelRegistry>().GetAsync(recordModel, ct);
        foreach (var c in gates)
        {
            var allowed = own is null ? new HashSet<int>() : await RecordGates.AllowedAsync(services, db, own, Str(c["gate"])!, ids, roles, userName, ct);
            Fill(rows, c, row => Text(c, RecordLookups.Id(row.GetValueOrDefault("id")) is { } id && allowed.Contains(id), CultureInfo.CurrentUICulture.Name));
        }
        return Without(computed, "gate");
    }

    private static async Task FillRelationsAsync(IServiceProvider services, PEMSDbContext db, IReadOnlyList<Dictionary<string, object?>> rows,
        List<JsonObject> columns, IReadOnlyCollection<string> roles,
        string? userName, CancellationToken ct)
    {
        if (columns.Count == 0) return;
        var me = RecordLookups.Id((await UserAsync(db, userName, roles, ["user.employee"], ct))["employee"]);
        var resolver = services.GetService<PEMS.Application.Organization.IOrganizationSubordinateResolver>();
        var chart = me is { } own && resolver is not null ? await resolver.GetRelationsAsync(own, ct: ct) : null;
        foreach (var c in columns)
            Fill(rows, c, row => Relation(RecordLookups.Id(row.GetValueOrDefault(Str(c["relation"])!)), me, chart?.ManagerEmployeeIds, chart?.SubordinateIds));
    }

    private static async Task<Dictionary<int, object?>> TotalsAsync(IServiceProvider services, PEMSDbContext db, RecordModel child, JsonObject c,
        List<int> keys,
        RecordModel? own, IReadOnlyCollection<string> roles, string? userName,
        Func<string, string?> parameter, CancellationToken ct)
    {
        var between = await RecordCountThrough.BetweenAsync(child, Str(c["parent"]),
            async key => await services.GetRequiredService<RecordModelRegistry>().GetAsync(key, ct));
        if (RecordThreads.On(c)) return new(await RecordThreads.CountAsync(db, child, Str(c["parent"])!, keys, roles, userName, ct));
        var values = new Dictionary<int, object?>();
        if (keys.Count == 0 || !EveryRow(c) && !RecordRowAccess.Reaches(child, roles)) return values;
        // the where of a count is bound as the where of the source (param:name from the request; a missing required one reads no row)
        var probe = new RecordFilter(child, []);
        var where = await RecordWhere.PrepareAsync(services, probe, child, c["where"] as JsonObject, parameter, ct);
        if (probe.Sql.Length > 0) return values;
        var bound = new JsonObject(c.Where(p => p.Key != "where")
            .Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone()))) { ["where"] = where?.DeepClone() };
        var p = new List<object?>();
        var models = Str(c["text"]) is { } text ? await RecordListTexts.ReadableAsync(services, child, text, RecordLookups.UnderGrid(c), roles, ct) : null;
        foreach (var found in await RecordDb.RowsAsync(db, CountSql(child, bound, keys, roles, userName, p, probe.Targets, between, own, models), p, ["k", "v"],
            ct))
            if (RecordLookups.Id(found["k"]) is { } parent) values[parent] = RecordValues.Shown(RecordFields.Local(child, Str(c["field"]) ?? "", found["v"]));
        return values;
    }

    /// <summary>The <c>site</c> root of a computed column, from the settings and the mail sender of the server.</summary>
    internal static Dictionary<string, object?> SiteOf(IServiceProvider services)
        => ValuesComputeStep.Site(services.GetService<IConfiguration>(), services.GetService<IEmailSender>());

    /// <summary>Who <paramref name="employee"/> is to the reader <paramref name="me"/>. Pure.</summary>
    public static string? Relation(int? employee, int? me, IEnumerable<int>? managers, IReadOnlySet<int>? subordinates)
    {
        if (employee is not { } id || me is null) return null;
        if (id == me) return "me";
        if (managers?.Contains(id) == true) return "manager";
        return subordinates?.Contains(id) == true ? "subordinate" : null;
    }

    /// <summary>The facts of the user's person: the account's full name, the employee's name (empty without an employee), position, department name, e-mail and
    /// phone.</summary>
    public static readonly string[] PersonFacts = ["fullName", "employeeName", "position", "departmentName", "email", "phone"];

    /// <summary>The <c>user</c> root of a computed column: name and roles, and the user's id, employee, department and discipline when an expression names one
    /// of them (one read).</summary>
    internal static async Task<Dictionary<string, object?>> UserAsync(PEMSDbContext db, string? userName, IReadOnlyCollection<string> roles,
        IReadOnlyList<string> expressions, CancellationToken ct)
    {
        string[] ids = ["id", "employee", "department", "discipline"];
        var user = new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = userName, ["roles"] = roles.ToList() };
        foreach (var name in ids) user[name] = null;
        // who the user is, for a letter head or a form's sender
        if (userName is not null && expressions.Any(x => PersonFacts.Any(f => x.Contains("user." + f, StringComparison.Ordinal))))
        {
            var person = await RecordDb.RowsAsync(db, """
                SELECT TOP (1) COALESCE(NULLIF(u.[FullName], N''), u.[UserName]), NULLIF(LTRIM(RTRIM(CONCAT(e.[FirstName], N' ', e.[LastName]))), N''),
                    COALESCE(p.[Title], e.[Position]), d.[Name], COALESCE(e.[Email], u.[Email]), COALESCE(e.[Phone], u.[PhoneNumber])
                FROM [AspNetUsers] u LEFT JOIN [Employees] e ON e.[EmployeeId] = u.[EmployeeId]
                    LEFT JOIN [Positions] p ON p.[PositionId] = e.[PositionId] LEFT JOIN [Departments] d ON d.[DepartmentId] = e.[DepartmentId]
                WHERE u.[UserName] = @p0;
                """, [userName], PersonFacts, ct);
            if (person.Count == 1) foreach (var (k, v) in person[0]) user[k] = RecordValues.Shown(v);
        }
        string[] asking = ["user.id", "employee", "department", "discipline"];
        if (userName is null || !expressions.Any(x => asking.Any(a => x.Contains(a, StringComparison.Ordinal)))) return user;
        var found = await RecordDb.RowsAsync(db, """
            SELECT TOP (1) u.[Id], u.[EmployeeId], e.[DepartmentId], e.[DisciplineId]
            FROM [AspNetUsers] u LEFT JOIN [Employees] e ON e.[EmployeeId] = u.[EmployeeId] WHERE u.[UserName] = @p0;
            """, [userName], ids, ct);
        if (found.Count == 1) foreach (var (k, v) in found[0]) user[k] = RecordValues.Shown(v);
        return user;
    }
}
