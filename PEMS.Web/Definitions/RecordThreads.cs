using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1082: the whole thread of a record whose rows answer each other (a lookup to its own type names the row that is answered): up to the first row, then down to every answer.
/// <para>In a where: <c>"id": { "thread": { "parent": "answers", "of": "param:id" } }</c> keeps the rows of the thread the row <c>of</c> is in. Top level of a where only.</para>
/// <para>SCRUM-1080: with <c>"up": true</c> only the row <c>of</c> and the rows above it: what it answers, what that answers, and so on.</para>
/// <para>In the counts of a record grid: <c>{ "name": "inThread", "recordType": "m.note", "parent": "answers", "thread": true }</c>: how many rows of its thread the reader may see (at least 1).</para>
/// Inactive rows are not walked, a loop in the data ends the walk, and at most <see cref="MaxLevels"/> levels are read each way. The rows shown or counted are always those the row access keeps.
/// </summary>
public static class RecordThreads
{
    public const string Key = "thread";
    public const int MaxLevels = 12;

    public static bool IsShape(JsonNode? operand) => operand is JsonObject o && o.All(p => CatalogInputs.Of("where.thread").Contains(p.Key)) && RecordSql.IsName(EntityJson.Str(o["parent"])) && o["of"] is JsonValue && (o["up"] is null || o["up"] is JsonValue u && u.TryGetValue<bool>(out _));

    public static bool On(JsonObject count) => count[Key] is JsonValue v && v.TryGetValue<bool>(out var on) && on;

    /// <summary>The rows of each asked row's thread (the first row included), given the reads up (id to parent) and down (the active children of some rows). Pure over the two reads.</summary>
    public static async Task<Dictionary<int, IReadOnlySet<int>>> WalkAsync(IReadOnlyCollection<int> ids, Func<IReadOnlyCollection<int>, Task<IReadOnlyDictionary<int, int?>>> parents, Func<IReadOnlyCollection<int>, Task<IReadOnlyList<(int Id, int Parent)>>> children)
    {
        var parentOf = new Dictionary<int, int?>();
        var open = ids.Distinct().ToList();
        for (var level = 0; level < MaxLevels && open.Count > 0; level++)
        {
            foreach (var (id, parent) in await parents(open)) parentOf[id] = parent;
            open = open.Select(i => parentOf.GetValueOrDefault(i)).OfType<int>().Where(p => !parentOf.ContainsKey(p)).Distinct().ToList();
        }
        int First(int id)
        {
            var seen = new HashSet<int>();
            while (parentOf.GetValueOrDefault(id) is { } parent && seen.Add(id)) id = parent;
            return id;
        }
        var firstOf = ids.Distinct().ToDictionary(id => id, First);
        var members = firstOf.Values.Distinct().ToDictionary(r => r, r => new HashSet<int> { r });
        var owner = members.Keys.ToDictionary(r => r, r => r);
        open = members.Keys.ToList();
        for (var level = 0; level < MaxLevels && open.Count > 0; level++)
        {
            var next = new List<int>();
            foreach (var (id, parent) in await children(open))
                if (owner.TryAdd(id, owner[parent])) { members[owner[parent]].Add(id); next.Add(id); }
            open = next;
        }
        return firstOf.ToDictionary(f => f.Key, f => (IReadOnlySet<int>)members[f.Value]);
    }

    /// <summary>SCRUM-1080: the row and the rows above it, at most <see cref="MaxLevels"/> of them; a loop in the data ends the walk. Pure over the read up.</summary>
    public static async Task<IReadOnlySet<int>> UpAsync(int id, Func<IReadOnlyCollection<int>, Task<IReadOnlyDictionary<int, int?>>> parents)
    {
        var rows = new HashSet<int>();
        for (int? at = id; at is { } row && rows.Count < MaxLevels && !rows.Contains(row);)
        {
            if (!(await parents([row])).TryGetValue(row, out var above)) break;
            rows.Add(row);
            at = above;
        }
        return rows;
    }

    private static Task<Dictionary<int, IReadOnlySet<int>>> ReadAsync(PEMSDbContext db, RecordType type, string parent, IReadOnlyCollection<int> ids, CancellationToken ct, bool upOnly = false)
    {
        var (table, id, up, active) = (RecordSql.Quoted(type.Key), RecordSql.Sys(type, "id"), RecordSql.Column(type, parent), RecordSql.Sys(type, "isActive"));
        async Task<List<Dictionary<string, object?>>> Rows(string column, IReadOnlyCollection<int> of)
        {
            var parameters = of.Select(o => (object?)o).ToList();
            return await RecordDb.RowsAsync(db, $"SELECT {id} AS [k], {up} AS [p] FROM {table} WHERE {active} = 1 AND {column} IN ({string.Join(", ", of.Select((_, i) => "@p" + i.ToString(CultureInfo.InvariantCulture)))});", parameters, ["k", "p"], ct);
        }
        async Task<IReadOnlyDictionary<int, int?>> Parents(IReadOnlyCollection<int> of) => (await Rows(id, of)).ToDictionary(r => RecordLookups.Id(r["k"])!.Value, r => RecordLookups.Id(r["p"]));
        async Task<Dictionary<int, IReadOnlySet<int>>> Up()
        {
            var rows = new Dictionary<int, IReadOnlySet<int>>();
            foreach (var one in ids) rows[one] = await UpAsync(one, Parents);
            return rows;
        }
        return upOnly ? Up() : WalkAsync(ids,
            Parents,
            async of => (await Rows(up, of)).Select(r => (RecordLookups.Id(r["k"])!.Value, RecordLookups.Id(r["p"])!.Value)).ToList());
    }

    /// <summary>The where with each thread entry replaced by the ids of its rows. A required parameter without a value, or an entry that is not set up, keeps no row.</summary>
    internal static async Task<JsonObject> ResolveAsync(IServiceProvider services, RecordType type, JsonObject where, Func<string, string?>? parameter, CancellationToken ct)
    {
        if (!where.Any(w => w.Value is JsonObject { Count: 1 } o && o.ContainsKey(Key))) return where;
        var resolved = new JsonObject();
        foreach (var (name, value) in where)
        {
            if (value is not JsonObject { Count: 1 } entry || entry[Key] is not JsonObject thread) { resolved[name] = value?.DeepClone(); continue; }
            var of = EntityJson.Str(thread["of"]) ?? thread["of"]?.ToJsonString();
            if (of is not null && of.StartsWith(EntityFilters.ParamPrefix, StringComparison.Ordinal)) of = parameter?.Invoke(of[EntityFilters.ParamPrefix.Length..].TrimEnd('?'))?.Trim();
            IReadOnlyCollection<int> ids = [-1];   // no row has this id
            if (IsShape(thread) && EntityJson.Str(thread["parent"]) is { } parent && RecordFields.Of(type, parent) is not null && int.TryParse(of, NumberStyles.None, CultureInfo.InvariantCulture, out var row))
                ids = (await ReadAsync(services.GetRequiredService<PEMSDbContext>(), type, parent, [row], ct, thread["up"] is JsonValue up && up.TryGetValue<bool>(out var above) && above))[row].Order().ToList();
            resolved[name] = new JsonObject { ["in"] = new JsonArray(ids.Select(i => (JsonNode)JsonValue.Create(i)).ToArray()) };
        }
        return resolved;
    }

    /// <summary>For each asked row how many rows of its thread the reader may see.</summary>
    internal static async Task<IReadOnlyDictionary<int, object?>> CountAsync(PEMSDbContext db, RecordType type, string parent, IReadOnlyCollection<int> ids, IReadOnlyCollection<string> roles, string? userName, CancellationToken ct)
    {
        if (ids.Count == 0) return new Dictionary<int, object?>();
        var threads = await ReadAsync(db, type, parent, ids, ct);
        var seen = new HashSet<int>();
        foreach (var part in threads.Values.SelectMany(t => t).Distinct().Chunk(1000))
        {
            var parameters = new List<object?>();
            var filter = new RecordFilter(type, parameters);
            RecordRowAccess.Apply(filter, type, roles, userName);
            filter.Add($"{RecordSql.Sys(type, "id")} IN ({string.Join(", ", part.Select(i => filter.Param(i)))})");
            foreach (var row in await RecordDb.RowsAsync(db, $"SELECT {RecordSql.Sys(type, "id")} AS [k] FROM {RecordSql.Quoted(type.Key)}{filter.Sql};", parameters, ["k"], ct))
                if (RecordLookups.Id(row["k"]) is { } id) seen.Add(id);
        }
        return threads.ToDictionary(t => t.Key, t => (object?)Math.Max(1, t.Value.Count(seen.Contains)));
    }
}
