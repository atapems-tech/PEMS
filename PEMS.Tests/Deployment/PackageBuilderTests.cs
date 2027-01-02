using Microsoft.Extensions.Logging.Abstractions;
using PEMS.Application.Migration;
using PEMS.Licensing.Formats;
using PEMS.Tests.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Services;

namespace PEMS.Tests.Deployment;

/// <summary>SCRUM-584: the vendor panel builds a package that the migrator accepts after the vendor tool signed it, and not before.</summary>
public sealed class PackageBuilderTests : IDisposable
{
    private readonly TestSigningKey _key = new();

    public void Dispose() => _key.Dispose();

    private static PackageBuilder Builder(IDefinitionPackages? packages = null) => new(packages!, NullLogger<PackageBuilder>.Instance);

    [Fact]
    public async Task A_feed_package_built_in_the_panel_is_read_by_the_migrator_after_it_was_signed()
    {
        var result = await Builder().BuildFeedAsync("1.1.0", "Department", "append", "[{\"Code\":\"D1\",\"Name\":\"One\"}]");
        Assert.True(result.Success, result.Error);
        Assert.EndsWith(".unsigned.zip", result.FileName);
        Assert.Contains("not signed", Assert.Throws<PackageRefusedException>(() => MigrationPackage.Read(result.Bytes!, _key.Trust)).Message);

        var content = MigrationPackage.Read(_key.Sign(result.Bytes!), _key.Trust);
        Assert.Equal((PackageKind.Feed, 1, 1), (content.List.Kind, content.List.DataSets[0].Rows, content.Files.Count));
        Assert.Equal(PackageAction.Feed, MigrationPackage.Detect(content, new DatabaseState(false, "1.0.0", new HashSet<string>())).Action);
    }

    [Fact]
    public async Task A_package_of_definitions_is_a_feed_that_any_installed_site_accepts_again()
    {
        var desk = (await HeldMemberWorld.ShippedAsync()).New();
        var packages = new DefinitionPackages(desk.Definitions, desk.Db, _key.Trust);
        var result = await Builder(packages).BuildDefinitionsAsync("core:screen:desk.board,\r\ncore:model:desk.item\r\n");
        Assert.True(result.Success, result.Error);

        var read = packages.Read(_key.Sign(result.Bytes!));
        Assert.True(read.IsOfVendor);
        Assert.Equal((PackageKind.Feed, null, 0), (read.Package!.List.Kind, read.Package.List.From, read.Package.List.DataSets.Count));
        Assert.Equal(["screen desk.board", "model desk.item"], read.Definitions.Select(d => $"{d.Kind} {d.Key}"));
        PackageAction Detected(params string[] applied) => MigrationPackage.Detect(read.Package, new DatabaseState(false, "0.0.1", applied.ToHashSet())).Action;
        Assert.Equal((PackageAction.Feed, PackageAction.Refeed), (Detected(), Detected(read.Package.Hash)));

        foreach (var refs in new[] { "", " , ", "desk.board", "core:screen:desk.none" })
            Assert.False((await Builder(packages).BuildDefinitionsAsync(refs)).Success);
    }

    [Theory]
    [InlineData("")]
    [InlineData("one")]
    [InlineData("1.01.0")]
    public async Task A_version_that_is_not_three_numbers_is_refused(string version)
        => Assert.False((await Builder().BuildFeedAsync(version, "Department", "append", "[{\"Code\":\"D1\"}]")).Success);

    [Theory]
    [InlineData("delete", "[{\"Code\":\"D1\"}]")]
    [InlineData("append", "not json")]
    [InlineData("append", "[]")]
    [InlineData("append", "[1,2]")]
    public async Task A_bad_mode_or_bad_rows_are_refused_before_a_package_is_made(string mode, string rows)
    {
        var result = await Builder().BuildFeedAsync("1.1.0", "Department", mode, rows);
        Assert.False(result.Success);
        Assert.Null(result.Bytes);
    }
}
