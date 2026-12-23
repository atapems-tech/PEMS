using Microsoft.Extensions.DependencyInjection;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1): a path of a row access where, of a gate or of a condition may take more steps: lookup.lookup.field; SCRUM-1111 (ERP finish B3): and lookup.lookup.lookup.field
//   "rowAccess": { "default": "none", "rules": [ { "permission": "Member.View", "where": { "unit.group.branch": "$userDisciplines" } } ] }
// The row's lookup points to a model, a lookup of that model points to the next one, and the field of the next one holds the value (a value of the field, a $user value, null, in, notIn).
// The bind of the record gives the first target the model of the second step; a step that is not a lookup to a model lets no row through (fail closed).
public static class RecordPathHops
{
    /// <summary>The parts of the longest path: lookup.lookup.lookup.field.</summary>
    public const int MaxParts = 4;

    /// <summary>Binds the models of the steps of <paramref name="path"/> after the first to the first target in <paramref name="targets"/> (the targets of <paramref name="type"/>, by key).</summary>
    internal static async Task BindHopAsync(IServiceProvider services, RecordType type, Dictionary<string, RecordType> targets, string[] path, CancellationToken ct)
    {
        if (path.Length is < 3 or > MaxParts || type.Field(path[0]) is not { Type: "lookup", Target: { } firstKey } || !targets.TryGetValue(firstKey, out var first)) return;
        targets[firstKey] = await BoundAsync(services, first, path[1..], ct);
    }

    /// <summary><paramref name="first"/> with the model its lookup <c>path[0]</c> points to bound to it, and so on along the path; as it is when the step is not a lookup to another model.</summary>
    private static async Task<RecordType> BoundAsync(IServiceProvider services, RecordType first, string[] path, CancellationToken ct)
    {
        if (first.Field(path[0]) is not { Type: "lookup", Target: { } secondKey } || secondKey == first.Key) return first;
        var known = first.RowBound?.Targets.GetValueOrDefault(secondKey);
        if (known is not null && path.Length == 2) return first;
        if ((known ?? await services.GetRequiredService<RecordTypeRegistry>().GetAsync(secondKey, ct)) is not { } second) return first;
        if (path.Length > 2) second = await BoundAsync(services, second, path[1..], ct);
        var bound = first.RowBound ?? new RowAccessBound(new HashSet<string>(StringComparer.Ordinal), new Dictionary<string, AdoptedTable?>(StringComparer.Ordinal));
        return first with { RowBound = bound with { Targets = new Dictionary<string, RecordType>(bound.Targets, StringComparer.Ordinal) { [secondKey] = second } } };
    }
}
