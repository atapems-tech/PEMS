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
        var seed = Read("PEMS.Persistence", "Servises", "PermissionService.cs");
        Assert.Contains("New(SystemRoles.EngineeringManager, \"VDR\", create: true, edit: true, del: true, approve: true, hold: true, releaseHold: true)", seed);
        Assert.Contains("New(SystemRoles.EngineeringSupervisor, \"VDR\", hold: true, releaseHold: true)", seed);
        Assert.Contains("New(SystemRoles.DocumentController, \"VDR\", create: true, edit: true, hold: true, releaseHold: true)", seed);
        Assert.Contains("New(SystemRoles.DisciplineEngineer, \"VDR\", edit: true, approve: true, hold: true)", seed);

        var file = Directory.GetFiles(Path.Combine(SupportedReleases.RepoRoot(), "PEMS.Migrations", "Migrations"), "*_Scrum559VdrHoldGrants.cs")
            .Single(f => !f.EndsWith(".Designer.cs", StringComparison.Ordinal));
        var sql = File.ReadAllText(file).Replace("\r\n", "\n");
        Assert.Contains("SET [CanHold] = 1, [CanReleaseHold] = 1\nWHERE [ModuleName] = N'VDR' AND [RoleName] IN (N'EngineeringManager', N'DocumentController', N'EngineeringSupervisor')", sql);
        Assert.Contains("SET [CanHold] = 1\nWHERE [ModuleName] = N'VDR' AND [RoleName] = N'DisciplineEngineer'", sql);
        Assert.DoesNotContain("DELETE FROM", sql, StringComparison.OrdinalIgnoreCase);
    }
}
