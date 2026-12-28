namespace PEMS.Web.Definitions;

// A path of a row access where, of a gate or of a condition may take more steps: lookup.lookup.field; And lookup.lookup.lookup.field "rowAccess".
public static class RecordPathHops
{
    /// <summary>The parts of the longest path: lookup.lookup.lookup.field.</summary>
    public const int MaxParts = 4;

    /// <summary>Binds the models of the steps of <paramref name="path"/> after the first to the first target in <paramref name="targets"/> (the targets of
    /// <paramref name="type"/>, by key).</summary>
    internal static async Task BindHopAsync(IServiceProvider services, RecordType type, Dictionary<string, RecordType> targets, string[] path,
        CancellationToken ct)
    {
        if (path.Length is < 3 or > MaxParts || type.Field(path[0]) is not { Type: "lookup", Target: { } firstKey }
            || !targets.TryGetValue(firstKey, out var first)) return;
        targets[firstKey] = await BoundAsync(services, first, path[1..], ct);
    }

    private static async Task<RecordType> BoundAsync(IServiceProvider services, RecordType first, string[] path, CancellationToken ct)
    {
        if (first.Field(path[0]) is not { Type: "lookup", Target: { } secondKey } || secondKey == first.Key) return first;
        var known = first.RowBound?.Targets.GetValueOrDefault(secondKey);
        if (known is not null && path.Length == 2) return first;
        if ((known ?? await services.GetRequiredService<RecordTypeRegistry>().GetAsync(secondKey, ct)) is not { } second) return first;
        if (path.Length > 2) second = await BoundAsync(services, second, path[1..], ct);
        var bound = first.RowBound ?? new RowAccessBound(new HashSet<string>(StringComparer.Ordinal),
            new Dictionary<string, AdoptedTable?>(StringComparer.Ordinal));
        return first with { RowBound = bound with { Targets = new Dictionary<string, RecordType>(bound.Targets,
            StringComparer.Ordinal) { [secondKey] = second } } };
    }
}
