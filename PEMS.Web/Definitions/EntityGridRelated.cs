using System.Globalization;
using System.Linq.Expressions;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Persistence.Context;
using static PEMS.Web.Definitions.EntityExpressions;

namespace PEMS.Web.Definitions;

/// <summary>The columns of an entity grid that are read for the rows of one page: counts, joined texts and labels of related rows, each one query for the whole page under the reader's own rights.</summary>
public sealed partial class EntityGridProvider
{
    /// <summary>SCRUM-1153: the most child rows one joined cell lists.</summary>
    public const int MaxJoined = 100;

    /// <summary>The rows of one page and who reads them.</summary>
    private sealed record GridPage(IServiceProvider Services, PEMSDbContext Db, EntityRegistration Entity, GridDataRequest Request, SignedInUser User, List<Dictionary<string, object?>> Rows,
        CancellationToken Ct)
    {
        /// <summary>SCRUM-1171: what the reader may read of a related entity, under that entity's own rights (a grant may cover it).</summary>
        public Task<IReadOnlySet<string>?> ReadableAsync(EntityRegistration related) => EntityAccess.ReadableAsync(Services, related, Request.Roles, Ct);

        public Task<LambdaExpression?> VisibleAsync(EntityRegistration related, EntityCatalog catalog)
            => EntityRows.VisibleAsync(Services, Db, related, Request.Roles, Request.UserName, Ct, catalog: catalog);

        /// <summary>A column the reader may not read: empty in every row.</summary>
        public void Hide(string column) => Set(column, _ => null);

        public void Set(string column, Func<Dictionary<string, object?>, object?> value)
        {
            foreach (var row in Rows) row[column] = value(row);
        }
    }

    /// <summary>The related rows of a page: those whose <c>ForeignKey</c> is one of <c>Keys</c>, that pass the where and that the reader may see.</summary>
    private sealed record ChildRows(EntityRegistration Entity, EntityCatalog Catalog, IReadOnlySet<string> Readable, LambdaExpression? Visible, SignedInUser User, List<object> Keys, string ForeignKey,
        JsonObject? Where);

    private async Task FillAsync(GridPage page)
    {
        var p = page.Request.Parameters;
        if (page.Rows.Count == 0) return;
        foreach (var count in Entries(p, "counts"))
            if (EntityJson.Str(count["model"]) is { } model) await CountModelAsync(page, count, model);
            else await CountAsync(page, count);
        foreach (var join in Entries(p, "joins")) await JoinAsync(page, join);
        foreach (var lookup in Entries(p, "lookups")) await LookUpAsync(page, lookup);
        // SCRUM-1054 (E2): composed text columns from the row's own fields (already read and covered above)
        foreach (var label in Entries(p, "labels"))
        {
            var template = EntityJson.Str(label["template"]) ?? "";
            page.Set(EntityJson.Str(label["name"])!, row => EntityLabel.Format(template, f => EntityJson.Show(row.GetValueOrDefault(EntityCatalog.Camel(f)))));
        }
        // SCRUM-1146: the {{name}} tokens of the template fields, filled from the definition's values (fields already read and covered above)
        if (JsonNode.Parse(p.GetValueOrDefault("template") ?? "null") is JsonObject text)
            foreach (var row in page.Rows) TextTemplate.Fill(text, row, page.Request.Culture);
    }

    // ------------------------------------------------------------------ counts

    // the column of the page a count matches: the key, or SCRUM-932: another field (a relation kept by a name)
    private static string ParentKey(GridPage page, JsonObject count) => EntityCatalog.Camel(EntityJson.Str(count["parentKey"]) ?? page.Entity.KeyProperty);

    /// <summary>SCRUM-1250 (wave 2g): a count over the rows of a model; the read permission of this source is its access (the rows are not scoped again).</summary>
    private static async Task CountModelAsync(GridPage page, JsonObject count, string model)
    {
        var parentKey = ParentKey(page, count);
        int? IdOf(Dictionary<string, object?> row) => int.TryParse(EntityJson.Show(row[parentKey]), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;
        var rows = page.Services.GetRequiredService<PEMS.Application.Interfaces.IRecordRows>();
        var counts = await rows.CountByAsync(model, EntityJson.Str(count["foreignKey"])!, page.Rows.Select(IdOf).OfType<int>().ToList(), count["where"] as JsonObject, page.Ct);
        page.Set(EntityJson.Str(count["name"])!, row => IdOf(row) is int id ? counts.GetValueOrDefault(id) : null);
    }

    /// <summary>The number of related rows per row of the page.</summary>
    private async Task CountAsync(GridPage page, JsonObject count)
    {
        var column = EntityJson.Str(count["name"])!;
        var parentKey = ParentKey(page, count);
        if (await ChildRowsAsync(page, count, parentKey, []) is not { } related) { page.Hide(column); return; }
        var counts = await Call<Task<Dictionary<string, int>>>(typeof(EntityGridProvider), nameof(CountsAsync), [related.Entity.ClrType], page.Db, related, page.Ct);
        page.Set(column, row => counts.GetValueOrDefault(EntityJson.Show(row[parentKey])));
    }

    private static async Task<Dictionary<string, int>> CountsAsync<T>(PEMSDbContext db, ChildRows related, CancellationToken ct) where T : class
        => (await Query<T>(db, related).Select(Value<T>(related.ForeignKey)).ToListAsync(ct)).GroupBy(EntityJson.Show).ToDictionary(g => g.Key, g => g.Count());

    // ------------------------------------------------------------------ the related rows, under their own rights

    /// <summary>
    /// The related rows a count or a join reads; null when the reader may not read them: the foreign key, the plain entries of the where and <paramref name="properties"/> under the rights of the
    /// related entity (SCRUM-1171), and under a read grant what a path or a "none" test of the where goes through (<see cref="CountNavigationsReadableAsync"/>).
    /// </summary>
    private async Task<ChildRows?> ChildRowsAsync(GridPage page, JsonObject column, string parentKey, IEnumerable<string> properties)
    {
        var related = catalog.Get(EntityJson.Str(column["entity"]))!;
        var foreignKey = EntityJson.Str(column["foreignKey"])!;
        var where = column["where"] as JsonObject;
        // SCRUM-1051 (B10): like the grid where, a path, a "none" test and "$expr" are not names of the entity ("$expr" reads only the readable fields)
        var conditions = where?.Where(w => w.Key != EntityFilters.ComputedKey && !IsNavigation(w.Key, w.Value)).Select(w => w.Key) ?? [];
        if (await page.ReadableAsync(related) is not { } readable || !EntityAccess.Covers(readable, related, properties.Append(foreignKey).Concat(conditions))) return null;
        if (where is not null && !ReferenceEquals(readable, related.Readable) && !await CountNavigationsReadableAsync(page, related, readable, where)) return null;
        return new ChildRows(related, catalog, readable, await page.VisibleAsync(related, catalog), page.User, page.Rows.Select(r => r[parentKey]!).ToList(), foreignKey, where);
    }

    // a where entry that goes through a navigation: a path to a parent (Crew.IsActive) or a "none" test on a list (Submissions: { none: ... })
    private static bool IsNavigation(string name, JsonNode? node) => name.Contains('.') || node is JsonObject test && test.ContainsKey(EntityFilters.None);

    /// <summary>
    /// SCRUM-1051 (B10): B9's rule for a related label (SCRUM-1177), applied to the paths and "none" tests of a count's where under a read grant: the reader may use one when the key it goes
    /// through is in the grant and every related field it reads is covered by the related entity's own rights (its full read or its grant), and the related entity has no row scope. A path
    /// is one step (<c>Crew.IsActive</c>); the conditions of a "none" test are plain values or operators (no path, "none" or "$expr" inside), and the related rows' key back to this entity
    /// (<c>Review.OrderId</c>) is one of the fields it reads. Anything else is refused, as before.
    /// </summary>
    private async Task<bool> CountNavigationsReadableAsync(GridPage page, EntityRegistration entity, IReadOnlySet<string> readable, JsonObject where)
    {
        foreach (var (name, node) in where.Where(w => IsNavigation(w.Key, w.Value)))
        {
            var (target, reads) = name.Contains('.') ? PathReads(entity, readable, name, node) : NoneReads(entity, name, (JsonObject)node!);
            if (target is null || target.RowScope is not null) return false;   // a count never reads through related rows its reader may not see
            if (await page.ReadableAsync(target) is not { } targetReadable || !EntityAccess.Covers(targetReadable, target, reads)) return false;
        }
        return true;
    }

    // the related entity and its field a path reads; no entity when the path is refused
    private (EntityRegistration? Target, IEnumerable<string> Reads) PathReads(EntityRegistration entity, IReadOnlySet<string> readable, string name, JsonNode? node)
    {
        var dot = name.IndexOf('.');
        var property = name[(dot + 1)..];
        var target = EntityFilters.Reference(entity, name[..dot], catalog, out _, out var key);
        var refused = key is null || property.Contains('.') || property == EntityFilters.ComputedKey || node is JsonObject inner && inner.ContainsKey(EntityFilters.None) || !readable.Contains(key);
        return (refused ? null : target, [property]);
    }

    // the related entity and the fields a "none" test reads: its conditions and the key back to this entity; no entity when the test is refused
    private (EntityRegistration? Target, IEnumerable<string> Reads) NoneReads(EntityRegistration entity, string name, JsonObject test)
    {
        var target = EntityFilters.ListOf(entity.ClrType, name, catalog);
        var back = target?.ClrType.GetProperties().Where(p => p.PropertyType == entity.ClrType).ToList();
        if (target is null || back is not { Count: 1 } || EntityFilters.Reference(target, back[0].Name, catalog, out _, out var key) is null || key is null) return (null, []);
        var conditions = test[EntityFilters.None] as JsonObject ?? [];
        return (conditions.Any(w => w.Key == EntityFilters.ComputedKey || IsNavigation(w.Key, w.Value)) ? null : target, conditions.Select(w => w.Key).Append(key));
    }

    /// <summary>
    /// The related rows of a page (shared by counts and joins): a plain value of the where is equality; SCRUM-1051 (B10) the other forms (operators, "none", "$now", "$user.*", a path, "$expr") go
    /// through <see cref="EntityFilters.Apply{T}"/> over the user's readable set of the related entity, exactly as the grid where does.
    /// </summary>
    private static IQueryable<T> Query<T>(PEMSDbContext db, ChildRows related) where T : class
    {
        var x = Expression.Parameter(typeof(T), "x");
        var query = EntityRows.Of<T>(db, related.Visible).Where(Where<T>(In(x, typeof(T).GetProperty(related.ForeignKey)!, related.Keys), x));
        if (AllSame(x, EntityFilters.PlainEntries(related.Where)) is { } plain) query = query.Where(Where<T>(plain, x));
        // a path and a "none" test were checked against the reader's rights (CountNavigationsReadableAsync), so they read under the registrations; the rest under the reader's set
        var filters = EntityFilters.FromWhere(related.Where, related.User).ToLookup(f => f.Op == EntityFilters.None || f.Field.Contains('.'));
        query = EntityFilters.Apply(query, related.Entity, filters[true].ToList(), related.Catalog);
        return EntityFilters.Apply(query, related.Entity, filters[false].ToList(), related.Catalog, related.Readable);
    }

    // ------------------------------------------------------------------ joins

    /// <summary>
    /// SCRUM-1153: one entry of <c>joins</c>: <c>{ "name": "members", "entity": "CrewMember", "foreignKey": "CrewId", "where": { "IsActive": true }, "sort": "-EmployeeId",
    /// "text": "{employee} ({role})", "lookups": [{ "name": "employee", "entity": "Employee", "foreignKey": "EmployeeId", "label": "{FirstName} {LastName}" }], "separator": ", ", "limit": 20 }</c>.
    /// The text is a readable property of the child or a template over its readable properties and the names of its own lookups. One query per join (and one per lookup of a join) for all the
    /// page's rows; a join the reader may not read is null.
    /// </summary>
    private async Task JoinAsync(GridPage page, JsonObject join)
    {
        var column = EntityJson.Str(join["name"])!;
        var text = EntityJson.Str(join["text"])!;
        var sort = EntityJson.Str(join["sort"]);
        var parentKey = EntityCatalog.Camel(page.Entity.KeyProperty);
        var lookups = (join["lookups"] as JsonArray ?? []).OfType<JsonObject>().DistinctBy(l => EntityJson.Str(l["name"])).ToDictionary(l => EntityJson.Str(l["name"])!, StringComparer.Ordinal);
        var properties = EntityLabel.Fields(text).Where(f => !lookups.ContainsKey(f)).Concat(lookups.Values.Select(l => EntityJson.Str(l["foreignKey"])!)).ToList();
        if (await ChildRowsAsync(page, join, parentKey, sort is null ? properties : [.. properties, sort.TrimStart('-')]) is not { } related) { page.Hide(column); return; }
        properties.Add(related.ForeignKey);
        var rows = await Call<Task<List<Dictionary<string, object?>>>>(typeof(EntityGridProvider), nameof(ChildrenAsync), [related.Entity.ClrType], page.Db, related, sort, properties, page.Ct);
        foreach (var (name, lookup) in lookups)
        {
            var target = catalog.Get(EntityJson.Str(lookup["entity"]))!;
            var label = EntityJson.Str(lookup["label"])!;
            if (await page.ReadableAsync(target) is not { } readable || !EntityAccess.Covers(readable, target, EntityLabel.Fields(label))) { page.Hide(column); return; }
            var foreignKey = EntityJson.Str(lookup["foreignKey"])!;
            var labels = await LabelsAsync(page.Db, target, rows.Select(r => r[foreignKey]), label, null, await page.VisibleAsync(target, catalog), page.Ct);
            foreach (var row in rows) row["{" + name + "}"] = row[foreignKey] is { } key ? labels.GetValueOrDefault(EntityJson.Show(key)) : null;   // a lookup may have the name of a property
        }
        string TextOf(Dictionary<string, object?> row) => EntityLabel.Format(text, f => EntityJson.Show(row[lookups.ContainsKey(f) ? "{" + f + "}" : f]));
        var limit = KindChecks.Int(join["limit"]) ?? MaxJoined;
        var separator = EntityJson.Str(join["separator"]) ?? ", ";
        var texts = rows.GroupBy(r => EntityJson.Show(r[related.ForeignKey])).ToDictionary(g => g.Key, g => string.Join(separator, g.Take(limit).Select(TextOf).Where(t => t.Length > 0)));
        page.Set(column, row => texts.GetValueOrDefault(EntityJson.Show(row[parentKey])) is { Length: > 0 } joined ? joined : null);
    }

    /// <summary>SCRUM-1153: the child rows of a join, in its sort (then the child key), as the named properties.</summary>
    private static async Task<List<Dictionary<string, object?>>> ChildrenAsync<T>(PEMSDbContext db, ChildRows related, string? sort, List<string> properties, CancellationToken ct) where T : class
    {
        var key = related.Entity.KeyProperty;
        var query = Ordered(Ordered(Query<T>(db, related), string.IsNullOrEmpty(sort) ? key : sort), key, then: true);
        var read = properties.Distinct().Select(p => typeof(T).GetProperty(p)!).ToList();
        return (await query.ToListAsync(ct)).Select(r => read.ToDictionary(p => p.Name, p => p.GetValue(r), StringComparer.Ordinal)).ToList();
    }

    // ------------------------------------------------------------------ labels of related rows

    /// <summary>The label of a related row (a department name for a department id), one query per lookup for the ids of this page.</summary>
    private async Task LookUpAsync(GridPage page, JsonObject lookup)
    {
        var target = catalog.Get(EntityJson.Str(lookup["entity"]))!;
        var column = EntityJson.Str(lookup["name"])!;
        var (label, fallback) = (EntityJson.Str(lookup["label"]) ?? "", EntityJson.Str(lookup["labelFallback"]));
        // SCRUM-1155: "labelAccess": "grid" reads only the label of the referenced rows under the grid's permission (the reader may read this list, not the related entity)
        var underGrid = EntityJson.Str(lookup["labelAccess"]) == "grid";
        // SCRUM-1054: every property the label reads (a template's placeholders and the fallback) under the target's rights
        var reads = EntityLabel.Fields(label).Append(fallback ?? "").Where(f => f.Length > 0).DefaultIfEmpty("");
        if ((underGrid ? target.Readable : await page.ReadableAsync(target)) is not { } readable || !EntityAccess.Covers(readable, target, reads)) { page.Hide(column); return; }
        var chained = EntityJson.Str(lookup["from"]);   // SCRUM-1250 (ERP round 1): the key is the text of an earlier lookup column
        var key = chained ?? EntityCatalog.Camel(EntityJson.Str(lookup["foreignKey"])!);
        var keys = page.Rows.Select(r => r.GetValueOrDefault(key)).Where(v => chained is null || v is not null && FitsKey(target, v));
        var labels = await LabelsAsync(page.Db, target, keys, label, fallback, underGrid ? null : await page.VisibleAsync(target, catalog), page.Ct);
        page.Set(column, row => row.GetValueOrDefault(key) is { } v ? labels.GetValueOrDefault(EntityJson.Show(v)) : null);
    }

    /// <summary>SCRUM-1250 (ERP round 1): whether a text an earlier lookup gave reads as a key of <paramref name="target"/> (an empty or foreign text labels nothing).</summary>
    public static bool FitsKey(EntityRegistration target, object value)
    {
        var key = Plain(target.ClrType.GetProperty(target.KeyProperty)!.PropertyType);
        try { return value is not string { Length: 0 } && Convert.ChangeType(value, key, CultureInfo.InvariantCulture) is not null; }
        catch (Exception e) when (e is FormatException or InvalidCastException or OverflowException) { return false; }
    }

    /// <summary>
    /// SCRUM-1054 (E2): the labels of the rows with these keys (none is asked twice, an empty one never), by the text of the key; <paramref name="label"/> is a property or an
    /// <see cref="EntityLabel"/> template, with an optional fallback property. The caller has checked the rights.
    /// </summary>
    internal static async Task<Dictionary<string, string>> LabelsAsync(PEMSDbContext db, EntityRegistration target, IEnumerable<object?> keys, string label, string? fallback, LambdaExpression? visible,
        CancellationToken ct)
    {
        var asked = keys.OfType<object>().Distinct().ToList();
        if (asked.Count == 0) return [];
        return await Call<Task<Dictionary<string, string>>>(typeof(EntityGridProvider), nameof(LabelsOfAsync), [target.ClrType], db, asked, target.KeyProperty, label, fallback, visible, ct);
    }

    private static async Task<Dictionary<string, string>> LabelsOfAsync<T>(PEMSDbContext db, List<object> keys, string keyProperty, string label, string? fallback, LambdaExpression? visible,
        CancellationToken ct) where T : class
    {
        var x = Expression.Parameter(typeof(T), "x");
        var key = typeof(T).GetProperty(keyProperty)!;
        var rows = await EntityRows.Of<T>(db, visible).Where(Where<T>(In(x, key, keys), x)).ToListAsync(ct);
        return rows.ToDictionary(r => EntityJson.Show(key.GetValue(r)), r => EntityLabel.Format(label, f => EntityJson.Show(typeof(T).GetProperty(f)!.GetValue(r)), fallback));
    }
}
