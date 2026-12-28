namespace PEMS.Application.Definitions;

/// <summary>One grant of a role to a definition.</summary>
public sealed record DefinitionGrantRecord(string Kind, string Key, string RoleName, string Effect);

/// <summary>Reads the grants of a definition (stage 2 of the pipeline asks for them).</summary>
public interface IDefinitionGrantStore
{
    Task<IReadOnlyList<DefinitionGrantRecord>> ForAsync(string kind, string key, CancellationToken ct = default);
}

/// <summary>The decision of stage 2 with grants.</summary>
public static class DefinitionGrantRules
{
    public const string Allow = "allow";
    public const string Deny = "deny";

    public static bool Decide(bool permissionAllows, IReadOnlyCollection<string> roles, IEnumerable<DefinitionGrantRecord> grants)
    {
        var mine = grants.Where(g => roles.Contains(g.RoleName, StringComparer.OrdinalIgnoreCase)).ToList();
        if (mine.Any(g => g.Effect == Deny)) return false;
        return permissionAllows || mine.Any(g => g.Effect == Allow);
    }
}
