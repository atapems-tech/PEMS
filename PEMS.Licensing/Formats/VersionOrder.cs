namespace PEMS.Licensing.Formats;

/// <summary>Which version is newer, and which one an installation can go to (docs/guidelines/17).</summary>
public static class VersionOrder
{
    /// <summary>Compares number by number; a missing number counts as 0.</summary>
    public static int Compare(string? a, string? b)
    {
        var (one, other) = ((a ?? "").Split('.'), (b ?? "").Split('.'));
        for (var i = 0; i < Math.Max(one.Length, other.Length); i++)
        {
            var (x, y) = (i < one.Length ? one[i] : "0", i < other.Length ? other[i] : "0");
            var order = long.TryParse(x, out var nx) && long.TryParse(y, out var ny) ? nx.CompareTo(ny) : string.CompareOrdinal(x, y);
            if (order != 0) return order;
        }
        return 0;
    }

    public static bool Fits(CoreRange range, string core) => Compare(core, range.From) >= 0 && (range.To is null || Compare(core, range.To) <= 0);

    /// <summary>The first part that does not work with this core; null when all do.</summary>
    public static ListPart? Misfit(IEnumerable<ListPart> parts, string core) => Misfits(parts, core).FirstOrDefault();

    public static IEnumerable<ListPart> Misfits(IEnumerable<ListPart> parts, string core) => parts.Where(p => p.Fits is { } range && !Fits(range, core));

    /// <summary>The versions an installation with these parts can go to next, the newest first: newer, reached from its version in one step, and right for
    /// every module, also for one the version does not bring.</summary>
    public static IReadOnlyList<ProductList> Next(IReadOnlyCollection<ListPart> installed, IEnumerable<ProductList> versions)
    {
        var core = installed.First(p => p.Kind == ListPart.Core).Version;
        return versions.Where(v => Compare(v.Product, core) > 0 && (v.OldestOrigin is null || Compare(core, v.OldestOrigin) >= 0)
                && Misfit(v.Parts.Concat(installed.Where(p => p.Kind != ListPart.Core && v.Parts.All(n => n.Name != p.Name))), v.Product) is null)
            .OrderByDescending(v => v.Product, Comparer<string>.Create(Compare)).ToList();
    }
}
