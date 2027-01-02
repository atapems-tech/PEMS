using PEMS.Application.Definitions;
using PEMS.Application.Migration;
using PEMS.Licensing.Formats;
using PEMS.Tests.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.UI.Abstractions;
using PEMS.Web.Services;

namespace PEMS.Tests.Deployment;

/// <summary>Which modules work with which core, what a refusal says, and where an installation can go next.</summary>
public sealed class CoreFitTests
{
    private static ListPart Module(string name, string from, string? to = null) => new(name, ListPart.Module, "1.2.0", new CoreRange(from, to));
    private static ListPart Core(string version) => new(ListPart.Core, ListPart.Core, version);

    private static ProductList Version(string product, string? oldest = null, params ListPart[] modules)
        => new() { Kind = PackageKind.Version, Product = product, OldestOrigin = oldest, Parts = [Core(product), .. modules] };

    [Theory]
    [InlineData("2027.1.0", null, "2027.1.0", true)]
    [InlineData("2027.1.0", null, "2031.1.0", true)]
    [InlineData("2027.2.0", null, "2027.1.9", false)]
    [InlineData("2027.1.0", "2027.10.3", "2027.9.5", true)]   // numbers, not text
    [InlineData("2027.1.0", "2027.2.0", "2027.2.0", true)]
    [InlineData("2027.1.0", "2027.2.0", "2027.2.1", false)]
    public void A_module_fits_the_cores_of_its_range(string from, string? to, string core, bool fits)
    {
        Assert.Equal(fits, VersionOrder.Fits(new CoreRange(from, to), core));
        Assert.Equal(fits, CoreFit.Problem([Core(core), Module("shop", from, to)], core) is null);
    }

    [Fact]
    public void A_refusal_names_the_module_its_range_and_the_core_in_both_languages()
    {
        foreach (var language in new[] { "en", "fa" })
        {
            var open = DefaultTexts.In(CoreFit.Problem([Module("desk", "2027.1.0"), Module("shop", "2027.3.0")], "2027.2.0")!, language);
            Assert.All(new[] { "shop", "1.2.0", "2027.3.0", "2027.2.0" }, part => Assert.Contains(part, open));
            var closed = DefaultTexts.In(CoreFit.Problem([Module("shop", "2026.1.0", "2026.9.0")], "2027.2.0")!, language);
            Assert.All(new[] { "shop", "2026.1.0", "2026.9.0", "2027.2.0" }, part => Assert.Contains(part, closed));
        }
    }

    [Fact]
    public void A_package_is_measured_by_the_core_it_brings_else_by_the_installed_one()
    {
        ListPart shop = Module("shop", "2027.2.0");
        Assert.Null(CoreFit.Problem(Version("2027.2.0", null, shop), "2027.1.0"));
        Assert.Null(CoreFit.Problem(new ProductList { Kind = PackageKind.Update, Product = "2027.2.0", Parts = [shop] }, "2027.1.0"));
        Assert.NotNull(CoreFit.Problem(new ProductList { Kind = PackageKind.Definitions, Product = "2027.2.0", Parts = [shop] }, "2027.1.0"));
    }

    [Fact]
    public void The_next_versions_are_newer_reached_in_one_step_and_right_for_every_module()
    {
        ProductList[] library =
        [
            Version("2027.1.0"), Version("2027.9.0"), Version("2027.10.0"),
            Version("2028.1.0", oldest: "2027.9.0"),                                     // not in one step
            Version("2027.11.0", null, Module("shop", "2027.1.0", "2027.10.0")),         // a module of its own does not fit
            Version("2027.12.0", null, Module("shop", "2027.1.0")),
        ];
        IEnumerable<string> After(params ListPart[] installed) => VersionOrder.Next(installed, library).Select(v => v.Product);
        Assert.Equal(["2027.12.0", "2027.10.0", "2027.9.0"], After(Core("2027.2.0")));
        Assert.Equal(["2027.9.0"], After(Core("2027.2.0"), Module("desk", "2027.1.0", "2027.9.9")));   // the version does not bring it, so it stays as it is
        Assert.Equal(["2027.12.0", "2027.10.0", "2027.9.0"], After(Core("2027.2.0"), Module("shop", "2027.1.0", "2027.10.0")));
        Assert.Empty(After(Core("2028.1.0")));
    }

    [Fact]
    public async Task A_package_with_a_module_that_does_not_fit_here_is_not_read()
    {
        DefinitionPackageItem Shop(string from) => new("module", "shop", "core", """{"en":"Shop","fa":"فروشگاه"}""", null,
            $$$$"""{"module":{"slug":"shop"},"release":{"version":"1.2.0","fits":{"from":"{{{{from}}}}"},"changes":{"en":"New.","fa":"تازه."}}}""", "h", 1);
        using var key = new TestSigningKey();
        var desk = (await HeldMemberWorld.ShippedAsync()).New();
        var packages = new DefinitionPackages(desk.Definitions, desk.Db, key.Trust);
        DefinitionPackageFile Read(string from) => packages.Read(MigrationPackage.Build(new ProductList
        {
            Kind = PackageKind.Definitions, Product = DefinitionPackages.ProductVersion, Definitions = ["module/shop"],
            Parts = DefinitionPackages.PartsOf([Shop(from)]),
        }, packages.Files([Shop(from)])));

        Assert.Equal("1.2.0", Assert.Single(Read(DefinitionPackages.ProductVersion).Package!.List.Parts).Version);
        var refused = Read("2099.1.0");
        Assert.Contains("2099.1.0", refused.Problem!.En);
        Assert.Contains("2099.1.0", refused.Problem!.Fa);
    }
}
