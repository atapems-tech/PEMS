using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Authorization;

/// <summary>A page, step or action works for somebody (SCRUM-1542): each right a definition asks is held by a shipped role. With the administrator alone every fault of this kind stays hidden,
/// because that role is asked nothing.</summary>
public sealed partial class AskedRightsTests
{
    /// <summary>What only the administrator may do as shipped. A new line needs the owner's word, a line that is no longer true is taken out.</summary>
    private static readonly string[] AdministratorOnly =
    [
        "CMFinding.Create", "CMFinding.View", "ConditionReadingImport.Approve", "ConditionReadingImport.Create", "ConditionReadingImport.Delete", "ConditionReadingImport.View",
        "CorpStrategy.Committee", "CorpStrategy.Council", "CorpStrategy.Office", "CorpStrategy.UnitManager", "CorpStrategy.UnitRep", "CorpStrategy.Viewer", "Correspondence.Delete",
        "DCC.View", "Definitions.Approve", "DocumentRegister.View", "Erm.Auditor", "Erm.Committee", "Erm.RiskExpert", "Erm.RiskManager", "Erm.RiskOwner",
        "ExecutionGate.EmergencyOverride", "Knowledge.Committee", "Knowledge.Contributor", "Knowledge.ExpertReviewer", "Knowledge.Hr", "Knowledge.ProcessOwner",
        "Knowledge.Specialist", "Knowledge.SuggestionCommittee", "Knowledge.SuggestionSecretary", "Knowledge.UnitManager", "MDB.View", "Services.Requester", "Survey.Analyst",
        "Survey.Manager", "Survey.Respondent",
    ];

    [GeneratedRegex(@"^[A-Z]\w+\.[A-Z]\w+$")]
    private static partial Regex Right();

    private static IEnumerable<string> Asked(JsonNode? node, bool inside = false) => node switch
    {
        JsonObject o => o.SelectMany(p => Asked(p.Value, inside || p.Key is "permission" or "permissions" or "access")),
        JsonArray a => a.SelectMany(n => Asked(n, inside)),
        JsonValue v when inside && v.TryGetValue<string>(out var text) => text.Split('|').Where(t => Right().IsMatch(t)),
        _ => [],
    };

    [Fact]
    public async Task Every_right_a_definition_asks_is_held_by_a_role()
    {
        await using var db = PemsDbContextFactory.CreateInMemory("asked-rights-" + Guid.NewGuid());
        foreach (var role in BaseRoles.Names) db.Roles.Add(new ApplicationRole(role) { NormalizedName = role.ToUpperInvariant() });
        await db.SaveChangesAsync();
        await ShippedPermissionSets.ApplyAsync(db);   // every set of the package
        var held = (await StoredRights.RowsAsync(db)).Where(r => r.Held && r.Role != "SystemAdmin").Select(r => $"{r.Resource}.{r.Action}").ToHashSet(StringComparer.OrdinalIgnoreCase);

        var asked = from container in ShippedDefinitions.Containers("model", "module")
                    from right in Asked(new JsonObject(container.Where(p => p.Key != "permissions").Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone()))))
                    where !held.Contains(right)
                    select right;
        var open = asked.Distinct().Order(StringComparer.Ordinal).ToList();
        Assert.True(open.SequenceEqual(AdministratorOnly), $"held by no role: {string.Join(", ", open.Except(AdministratorOnly))}; no longer so: {string.Join(", ", AdministratorOnly.Except(open))}");
    }
}
