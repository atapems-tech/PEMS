using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// A model may adopt the dbo table of a platform entity instead of having a table of its own. A read gives the slug of a listed stored value (an unlisted one as
// stored).

/// <summary>The <c>adopt</c> of a model: the catalog entity, its field and system columns (slug to property), and whether the record engine may write
/// it.</summary>
public sealed record ModelAdoption(string Entity, IReadOnlyDictionary<string, string> Columns, IReadOnlyDictionary<string, string> System, bool Write)
{
    /// <summary>The adoption of a valid <c>adopt</c> node; null when the model has none.</summary>
    public static ModelAdoption? Parse(JsonNode? node)
    {
        if (node is not JsonObject o) return null;
        var store = AdoptedStore.Parse(o["table"]) ?? (o["table"] is null ? AdoptedStore.Of(Str(o["entity"])) : null);   // a table named by the definition
        if ((Str(o["entity"]) ?? store?.Name) is not { } entity) return null;
        static Dictionary<string, string> Map(JsonNode? n) => (n as JsonObject ?? []).Where(p => Str(p.Value) is not null)
            .ToDictionary(p => p.Key, p => Str(p.Value)!, StringComparer.Ordinal);
        var references = (o["columns"] as JsonObject ?? []).Select(p => (p.Key, Reference: AdoptedReference.Parse(p.Value))).Where(p => p.Reference is not null)
            .ToDictionary(p => p.Key, p => p.Reference!, StringComparer.Ordinal);
        var values = (o["columns"] as JsonObject ?? []).Select(p => (p.Key, Values: AdoptedValues.Parse(p.Value))).Where(p => p.Values is not null)
            .ToDictionary(p => p.Key, p => p.Values!, StringComparer.Ordinal);
        var children = (o["columns"] as JsonObject ?? []).Select(p => (p.Key, Child: AdoptedChild.Parse(p.Value))).Where(p => p.Child is not null)
            .ToDictionary(p => p.Key, p => p.Child!, StringComparer.Ordinal);
        var links = (o["columns"] as JsonObject ?? []).Select(p => (p.Key, Links: AdoptedLinks.Parse(p.Value))).Where(p => p.Links is not null)
            .ToDictionary(p => p.Key, p => p.Links!, StringComparer.Ordinal);
        return new ModelAdoption(entity, Map(o["columns"]), Map(o["system"]), On(o["write"]))
        {
            Named = (o["columns"] as JsonObject ?? []).Select(p => p.Key).ToHashSet(StringComparer.Ordinal),
            References = references, Values = values, Children = children, Links = links, Store = store,
            Base = Str(o["base"]),
            Absent = (o["system"] as JsonObject ?? []).Where(p => p.Value is null).Select(p => p.Key).ToHashSet(StringComparer.Ordinal),
        };
    }

    /// <summary>Every field <c>columns</c> has an entry for, also one that is not well formed (it is refused, never taken for a field without an
    /// entry).</summary>
    public IReadOnlySet<string> Named { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>The adoption with the old columns of the fields whose type changed (<see cref="FieldChange"/>) as they were mapped before; null when no field
    /// left its column.</summary>
    public ModelAdoption? Earlier { get; init; }

    /// <summary>Whether the field is none of the old table's columns, so it has a column of its own there (<see cref="ModelSql.OwnColumn"/>).</summary>
    public bool IsOwn(string field) => !Named.Contains(field) && !Columns.ContainsKey(field) && !Values.ContainsKey(field) && !References.ContainsKey(field)
        && !IsSide(field);

    /// <summary>The table the definition names (no CLR entity); null for an adoption of a catalog entity.</summary>
    public AdoptedStore? Store { get; init; }

    /// <summary>The mapped base entity of a table-per-type <see cref="Entity"/> (its base table holds part of the columns); null for an entity on one
    /// table.</summary>
    public string? Base { get; init; }

    /// <summary>The system slugs mapped to null: the table has no such column.</summary>
    public IReadOnlySet<string> Absent { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>The fields stored in a row of a side table, slug to their map (property names).</summary>
    public IReadOnlyDictionary<string, AdoptedChild> Children { get; init; } = new Dictionary<string, AdoptedChild>(StringComparer.Ordinal);

    /// <summary>The fields that list the ids a join table links the record to, slug to their map (property names).</summary>
    public IReadOnlyDictionary<string, AdoptedLinks> Links { get; init; } = new Dictionary<string, AdoptedLinks>(StringComparer.Ordinal);

    /// <summary>Whether the field is stored outside the record's own row (a side row or link rows), so the record's INSERT and UPDATE leave it out.</summary>
    public bool IsSide(string field) => Children.ContainsKey(field) || Links.ContainsKey(field);

    /// <summary>The fields that keep the entity's stored values, slug to their map (a property name and slug to stored value).</summary>
    public IReadOnlyDictionary<string, AdoptedValues> Values { get; init; } = new Dictionary<string, AdoptedValues>(StringComparer.Ordinal);

    /// <summary>The reference fields mapped to two columns of the entity, slug to their map (property names).</summary>
    public IReadOnlyDictionary<string, AdoptedReference> References { get; init; } = new Dictionary<string, AdoptedReference>(StringComparer.Ordinal);
}
