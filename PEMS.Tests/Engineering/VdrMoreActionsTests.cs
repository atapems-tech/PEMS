using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Engineering;

/// <summary>
/// SCRUM-559 (owner decision 2026-11-10): VDR details gets a More actions menu: edit item details, generate numbers (link to Admin),
/// hold / release (the shared document hold) and deactivate (soft delete). A held or deactivated item takes no review step (the flow guards of vdr.item).
/// </summary>
public class VdrMoreActionsTests
{
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine(new[] { SupportedReleases.RepoRoot() }.Concat(parts).ToArray()));

    [Fact]
    public void Hold_grants_follow_engineering_documents_for_new_and_existing_databases()
    {
        // SCRUM-1250: the VDR matrix rows are data of the module vdr (permission set vdr-defaults), not the C# seed of PermissionService
        var seed = System.Text.Json.Nodes.JsonNode.Parse(Read("PEMS.Persistence", "Definitions", "System", "module", "core", "vdr.json"))!["payload"]!["permissions"]!.ToJsonString();
        var rows = System.Text.Json.Nodes.JsonNode.Parse(seed)!.AsObject().Select(p => p.Value!["payload"]!["matrix"]!.AsArray()).First(m => m.Any(r => r!["module"]!.GetValue<string>() == "VDR"));
        System.Text.Json.Nodes.JsonNode Row(string role) => rows.Single(r => r!["role"]!.GetValue<string>() == role)!;
        foreach (var role in new[] { "EngineeringManager", "EngineeringSupervisor", "DocumentController", "DisciplineEngineer" })
            Assert.True(Row(role)["hold"]!.GetValue<bool>(), role);
        foreach (var role in new[] { "EngineeringManager", "EngineeringSupervisor", "DocumentController" })
            Assert.True(Row(role)["releaseHold"]!.GetValue<bool>(), role);
        Assert.Null(Row("DisciplineEngineer")["releaseHold"]);

        var file = Directory.GetFiles(Path.Combine(SupportedReleases.RepoRoot(), "PEMS.Migrations", "Migrations"), "*_Scrum559VdrHoldGrants.cs")
            .Single(f => !f.EndsWith(".Designer.cs", StringComparison.Ordinal));
        var sql = File.ReadAllText(file).Replace("\r\n", "\n");
        Assert.Contains("SET [CanHold] = 1, [CanReleaseHold] = 1\nWHERE [ModuleName] = N'VDR' AND [RoleName] IN (N'EngineeringManager', N'DocumentController', N'EngineeringSupervisor')", sql);
        Assert.Contains("SET [CanHold] = 1\nWHERE [ModuleName] = N'VDR' AND [RoleName] = N'DisciplineEngineer'", sql);
        Assert.DoesNotContain("DELETE FROM", sql, StringComparison.OrdinalIgnoreCase);
    }
}
