using System.Globalization;
using System.Text.Json;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1080 (Robust Flexible DEC, engine extend): what the ids of a link-list field are. A link list (AdoptedLinks) that names its target,
//   "employees": { "links": "GroupMember", "key": "GroupId", "value": "EmployeeId", "target": "entity:Employee", "targetLabel": "{FirstName} {LastName}" }
// is checked on a save (every id is an active row of the target) and is read as names by a grid lookup without a label:
//   "lookups": [ { "name": "employeeNames", "field": "employees" } ]   -> "Sara Amini, Reza Karimi"
// The names are read with the model's read right, as a lookup with "labelWith": "model": only the label the model's definition names is shown.
public static class RecordLinkTargets
{
    private const int Chunk = 500;

    private static readonly TranslatableText Unknown = TranslatableText.Of(("en", "One of the chosen items does not exist or is inactive."), ("fa", "یکی از موردهای انتخاب‌شده وجود ندارد یا غیرفعال است."));

    /// <summary>The link list of a field of an adopted model that names its target; null for every other field.</summary>
    public static AdoptedLinks? Of(RecordType type, string? field)
        => field is not null && type.Adopt?.Links.GetValueOrDefault(field) is { Target: not null } links ? links : null;

    /// <summary>The start check: the target is an entity of the catalog with a whole-number key, and its label is readable there.</summary>
    public static IEnumerable<string> Problems(RecordType type, EntityCatalog catalog)
    {
        foreach (var (slug, links) in type.Adopt?.Links ?? new Dictionary<string, AdoptedLinks>())
            if (RecordEntityLookups.EntityName(links.Target) is { } name && RecordEntityLookups.Problem(catalog, name, links.TargetLabel) is { } problem)
                yield return $"model {type.Key}: the link list '{slug}': {problem}";
    }

    /// <summary>The refusal of a list that holds an id without an active target row, on that field; null when every id is known. A list the save did not change is not asked again.</summary>
    internal static async Task<RecordRule?> CheckAsync(IServiceProvider services, PEMSDbContext db, RecordType type, IReadOnlyDictionary<string, object?> row, IReadOnlyDictionary<string, object?>? stored, CancellationToken ct)
    {
        foreach (var (slug, links) in type.Adopt?.Links ?? new Dictionary<string, AdoptedLinks>())
        {
            if (RecordEntityLookups.EntityName(links.Target) is not { } name || !row.TryGetValue(slug, out var posted)) continue;
            var ids = links.Ids(RecordValues.Shown(posted), 0);
            if (links.Max is { } max && ids.Count > max)
                return new RecordRule("link-max", JsonSerializer.SerializeToNode(TranslatableText.Of(("en", $"At most {max} items can be chosen."), ("fa", $"حداکثر {max} مورد را می‌توان انتخاب کرد.")), PemsJson.Options), slug, null, []);
            if (ids.Count == 0 || stored is not null && links.Ids(RecordValues.Shown(stored.GetValueOrDefault(slug)), 0).SequenceEqual(ids)) continue;
            if (services.GetRequiredService<EntityCatalog>().Get(name) is not { } entity || RecordRowAccess.EntityTable(db.Model, name) is not { } table || table.Columns.GetValueOrDefault(entity.KeyProperty) is not { } key) continue;
            var active = table.Columns.GetValueOrDefault("IsActive") is { } flag ? $" AND {flag} = 1" : "";
            var known = 0;
            foreach (var part in ids.Chunk(Chunk))
                known += Convert.ToInt32(await RecordDb.ScalarAsync(db, $"SELECT COUNT(*) FROM {table.Table} WHERE {key} IN ({string.Join(", ", part.Select((_, i) => "@p" + i.ToString(CultureInfo.InvariantCulture)))}){active};",
                    part.Select(i => (object?)i).ToList(), ct), CultureInfo.InvariantCulture);
            if (known != ids.Count) return new RecordRule("link-target", JsonSerializer.SerializeToNode(Unknown, PemsJson.Options), slug, null, []);
        }
        return null;
    }

    /// <summary>Writes the names of the ids of <paramref name="field"/> into the column <paramref name="column"/> of the rows, in the order of the names; an id without a row shows as #id.</summary>
    internal static async Task FillAsync(IServiceProvider services, AdoptedLinks links, string field, string column, IReadOnlyList<Dictionary<string, object?>> rows, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        var entity = RecordEntityLookups.EntityName(links.Target);
        if (entity is null || links.TargetLabel is not { } label) throw new GridQueryException($"The lookup '{column}' is not set up.");
        var names = new Dictionary<int, string?>();
        foreach (var part in rows.SelectMany(r => links.Ids(r.GetValueOrDefault(field), 0)).Distinct().Chunk(Chunk))
            foreach (var (id, values) in await RecordEntityLookups.ValuesAsync(services, entity, RecordLookups.Names(label), part, roles, ct, byModel: true) ?? [])
                names[id] = EntityLabel.IsTemplate(label) ? RecordLookups.Compose(label, n => values.GetValueOrDefault(n)) : EntityJson.Show(values.GetValueOrDefault(label));
        Fill(links, field, column, rows, names);
    }

    /// <summary>The pure part of <see cref="FillAsync"/>.</summary>
    public static void Fill(AdoptedLinks links, string field, string column, IReadOnlyList<Dictionary<string, object?>> rows, IReadOnlyDictionary<int, string?> names)
    {
        foreach (var row in rows)
        {
            var shown = links.Ids(row.GetValueOrDefault(field), 0).Select(id => names.GetValueOrDefault(id) is { Length: > 0 } name ? name : "#" + id.ToString(CultureInfo.InvariantCulture)).Order(StringComparer.CurrentCulture).ToList();
            row[column] = shown.Count == 0 ? null : string.Join(", ", shown);
        }
    }
}
