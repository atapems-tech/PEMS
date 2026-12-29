using System.Text.Json.Nodes;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// "via" on a lookup of a record source: the label of a row two steps away.
public static class RecordLookupVia
{
    public const string Property = "via";

    /// <summary>The definition check of the two names; null when the lookup has no via.</summary>
    public static bool? Check(JsonObject lookup, IEnumerable<string> fields)
        => lookup[Property] is null ? null : fields.Contains(Str(lookup[Property]) ?? "") && RecordSql.IsName(Str(lookup["field"]))
            && lookup["columns"] is null && lookup["visibleAs"] is null;

    /// <summary>Writes the label of <paramref name="lookup"/> into <paramref name="rows"/>.</summary>
    internal static async Task ApplyAsync(IServiceProvider services, PEMSDbContext db, RecordModel type, JsonObject lookup,
        IReadOnlyList<Dictionary<string, object?>> rows,
        IReadOnlyCollection<string> roles, string? userName, string culture, CancellationToken ct)
    {
        string column = Str(lookup["name"])!, via = Str(lookup[Property])!, field = Str(lookup["field"])!;
        if (type.Field(via) is not { Type: "lookup", Target: { } targetKey } || !RecordSql.IsTypeKey(targetKey)
            || await services.GetRequiredService<RecordModelRegistry>().GetAsync(targetKey, ct) is not { } target || target.Field(field) is not { } held)
            throw new PEMS.Application.Grids.GridQueryException($"The lookup '{column}' is not set up.");
        target = await RecordRowAccess.BindAsync(services, target, roles, ct);
        Dictionary<int, Dictionary<string, object?>> middle = [];
        if (await RecordAccess.CanReadAsync(services, target, roles, ct) && held.CanRead(roles))
        {
            var ids = rows.Select(r => RecordLookups.Id(r.GetValueOrDefault(via))).OfType<int>().Distinct().Take(RecordLookups.MaxIds).ToList();
            middle = (await RecordLookups.LabelsAsync(db, target, field, ids, roles, userName, culture, ct))
                .ToDictionary(v => v.Key, v => new Dictionary<string, object?>(StringComparer.Ordinal) { [field] = v.Value });
            var second = (JsonObject)lookup.DeepClone();
            second.Remove(Property);
            await RecordLookups.ApplyAsync(services, db, target, middle.Values.ToList(), new JsonArray(second).ToJsonString(), roles, userName, culture, ct);
        }
        foreach (var row in rows)
            row[column] = RecordLookups.Id(row.GetValueOrDefault(via)) is { } id ? middle.GetValueOrDefault(id)?.GetValueOrDefault(column) : null;
    }
}
