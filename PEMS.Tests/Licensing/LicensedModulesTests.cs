using PEMS.Application.Definitions;
using PEMS.Licensing.Evaluation;
using PEMS.Tests.TestSupport;
using PEMS.Web.Licensing;

namespace PEMS.Tests.Licensing;

/// <summary>SCRUM-133: a module the licence does not hold is treated like one that is switched off.</summary>
public class LicensedModulesTests
{
    private static LicenseStatus Licence(LicenseState state, params string[] modules) => LicenseStatus.NotEnforced with { State = state, Modules = modules };

    [Fact]
    public void The_licence_leaves_out_the_modules_it_does_not_name()
    {
        var missing = LicensedModules.Missing(Licence(LicenseState.Active, "supply")).ToList();
        Assert.Contains("quality", missing);
        Assert.DoesNotContain("supply", missing);
        Assert.Empty(missing.Intersect(["admin", "core", "definition-studio", "help", "organization", "workspace"]));   // the platform itself
    }

    [Theory]
    [InlineData(LicenseState.Active, "*")]              // every module
    [InlineData(LicenseState.NotEnforced, "supply")]    // nothing is checked
    [InlineData(LicenseState.ActivationRequired, "")]   // the gate of the requests is closed anyway
    public void Nothing_is_left_out(LicenseState state, string module) => Assert.Empty(LicensedModules.Missing(Licence(state, module)));

    [Fact]
    public async Task A_new_licence_opens_its_modules_at_once()
    {
        var state = new LicenseStateHolder();
        var modules = new ModuleSwitch { Unlicensed = () => LicensedModules.Missing(state.Current) };
        state.Set(Licence(LicenseState.Active, "quality"));
        await modules.RefreshAsync(ShippedFiles.Store);
        Assert.True(modules.IsDisabledPath("/api/v1/supply/vendor"));
        Assert.False(modules.IsDisabledPath("/quality"));

        state.Set(Licence(LicenseState.Active, "quality", "supply"));
        modules.Changed();
        await modules.RefreshAsync(ShippedFiles.Store);
        Assert.False(modules.IsDisabledPath("/api/v1/supply/vendor"));
    }
}
