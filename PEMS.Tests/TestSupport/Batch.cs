namespace PEMS.Tests.TestSupport;

/// <summary>
/// SCRUM-1510: which definitions a check over all of them takes. A batch names the definitions it changed (PEMS_TEST_CHANGED, given by tools/test-gates/gates.py) and gets these and a fixed
/// sample of the others; without the variable, as in the big test, every one is taken.
/// </summary>
internal static class Batch
{
    private const int OneIn = 12;
    private static readonly HashSet<string>? Changed = Environment.GetEnvironmentVariable("PEMS_TEST_CHANGED") is { } keys
        ? keys.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal) : null;

    /// <summary>True when every definition is taken.</summary>
    public static bool Whole => Changed is null;

    public static bool Takes(string key) => Whole || Changed!.Contains(key) || Sampled(key);

    /// <summary>A group is taken for a changed definition in it.</summary>
    public static bool TakesGroup(string group, Func<string, string> groupOf) => Whole || Sampled(group) || Changed!.Any(key => groupOf(key) == group);

    // the same ones in every run: a sum of the letters, not the hash of a run
    private static bool Sampled(string key) => key.Sum(c => c) % OneIn == 0;
}
