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
        var rights = PEMS.Tests.TestSupport.ShippedDefinitions.Rights("vdr-defaults");
        foreach (var role in new[] { "EngineeringManager", "EngineeringSupervisor", "DocumentController", "DisciplineEngineer" })
            Assert.Contains("VDR.Hold", rights[role]);
        foreach (var role in new[] { "EngineeringManager", "EngineeringSupervisor", "DocumentController" })
            Assert.Contains("VDR.ReleaseHold", rights[role]);
        Assert.DoesNotContain("VDR.ReleaseHold", rights["DisciplineEngineer"]);

        var file = Directory.GetFiles(Path.Combine(SupportedReleases.RepoRoot(), "PEMS.Migrations", "Migrations"), "*_Scrum559VdrHoldGrants.cs")
            .Single(f => !f.EndsWith(".Designer.cs", StringComparison.Ordinal));
        var sql = File.ReadAllText(file).Replace("\r\n", "\n");
        Assert.Contains("SET [CanHold] = 1, [CanReleaseHold] = 1\nWHERE [ModuleName] = N'VDR' AND [RoleName] IN (N'EngineeringManager', N'DocumentController', N'EngineeringSupervisor')", sql);
        Assert.Contains("SET [CanHold] = 1\nWHERE [ModuleName] = N'VDR' AND [RoleName] = N'DisciplineEngineer'", sql);
        Assert.DoesNotContain("DELETE FROM", sql, StringComparison.OrdinalIgnoreCase);
    }
}
