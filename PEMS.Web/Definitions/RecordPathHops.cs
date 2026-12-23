using Microsoft.Extensions.DependencyInjection;

namespace PEMS.Web.Definitions;

// SCRUM-1250 (ERP round 1): a path of a row access where, of a gate or of a condition may take one more step: lookup.lookup.field
//   "rowAccess": { "default": "none", "rules": [ { "permission": "Member.View", "where": { "unit.group.branch": "$userDisciplines" } } ] }
// The row's lookup points to a model, a lookup of that model points to the next one, and the field of the next one holds the value (a value of the field, a $user value, null, in, notIn).
// The bind of the record gives the first target the model of the second step; a step that is not a lookup to a model lets no row through (fail closed).
public static class RecordPathHops
{
    /// <summary>The parts of the longest path: lookup.lookup.field.</summary>
    public const int MaxParts = 3;

    /// <summary>Binds the model of the second step of <paramref name="path"/> to the first target in <paramref name="targets"/> (the targets of <paramref name="type"/>, by key).</summary>
    internal static async Task BindHopAsync(IServiceProvider services, RecordType type, Dictionary<string, RecordType> targets, string[] path, CancellationToken ct)
    {
        if (path.Length != MaxParts || type.Field(path[0]) is not { Type: "lookup", Target: { } firstKey } || !targets.TryGetValue(firstKey, out var first)) return;
        if (first.Field(path[1]) is not { Type: "lookup", Target: { } secondKey } || secondKey == first.Key || first.RowBound?.Targets.ContainsKey(secondKey) == true) return;
        if (await services.GetRequiredService<RecordTypeRegistry>().GetAsync(secondKey, ct) is not { } second) return;
        var bound = first.RowBound ?? new RowAccessBound(new HashSet<string>(StringComparer.Ordinal), new Dictionary<string, AdoptedTable?>(StringComparer.Ordinal));
        targets[firstKey] = first with { RowBound = bound with { Targets = new Dictionary<string, RecordType>(bound.Targets, StringComparer.Ordinal) { [secondKey] = second } } };
    }
}
