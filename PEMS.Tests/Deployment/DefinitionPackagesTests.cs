using System.Text;
using PEMS.Application.Definitions;
using PEMS.Application.Migration;
using PEMS.Licensing.Crypto;
using PEMS.Licensing.Formats;
using PEMS.Tests.TestSupport;
using PEMS.Web.Services;

namespace PEMS.Tests.Deployment;

/// <summary>
/// SCRUM-1272: the one service of definition packages writes the definition files of a migrator package in order and reads them back from a definitions package, from a signed vendor package and
/// from the older pems.definitions/1 JSON file; anything else is refused in both languages. Keys are made in the test.
/// </summary>
public sealed class DefinitionPackagesTests : IDisposable
{
    private readonly TestUpdateKey _key = new();

    public void Dispose() => _key.Dispose();

    private static DefinitionPackages Service(UpdateKeys? trust = null) => new(null!, null!, trust ?? TestUpdateKey.Nobody);   // reading needs neither the definitions nor the database

    private static readonly DefinitionPackageItem[] Items =
    [
        new("model", "hse.incident", "core", """{"en":"Incident","fa":"رخداد"}""", null, """{"fields":[]}""", "hash-1", 2),
        new("screen", "hse.incident.list", "core", """{"en":"Incidents","fa":"رخدادها"}""", null, """{"type":"list"}""", "hash-2", 1),
        new("menu", "hse", "core", """{"en":"HSE","fa":"ایمنی"}""", null, """{"items":[]}""", "hash-3", 5),
    ];

    [Fact]
    public void The_files_keep_the_order_and_a_definitions_package_reads_back_the_same_items()
    {
        var service = Service();
        var files = service.Files(Items);
        Assert.Equal(new[] { "definitions/0001-core.model.hse.incident.json", "definitions/0002-core.screen.hse.incident.list.json", "definitions/0003-core.menu.hse.json" }, files.Keys.Order(StringComparer.Ordinal));
        var package = MigrationPackage.Build(new ProductList { Kind = PackageKind.Definitions, Product = "1.0.0", Definitions = Items.Select(DefinitionPackages.ListName).ToList() }, files);

        var read = service.Read(package);
        Assert.True(read.Ok);
        Assert.Equal(PackageKind.Definitions, read.Package!.List.Kind);
        Assert.Equal(Items, read.Definitions);
    }

    [Fact]
    public void A_signed_vendor_package_gives_its_definitions_and_needs_the_vendor_key()
    {
        var files = Service().Files(Items.Take(1).ToList());
        var package = _key.Sign(MigrationPackage.Build(new ProductList { Kind = PackageKind.Update, Product = "1.1.0", From = new ListOrigin("1.0.0"), Definitions = ["model/hse.incident"] }, files));

        var read = Service(_key.Trust).Read(package);
        Assert.True(read.Ok);
        Assert.Equal(PackageKind.Update, read.Package!.List.Kind);
        Assert.Equal(Items[0], Assert.Single(read.Definitions));

        var untrusted = Service().Read(package);
        Assert.False(untrusted.Ok);
        Assert.Contains("trusts no key", untrusted.Problem!.En);
        Assert.False(string.IsNullOrWhiteSpace(untrusted.Problem.Fa));
    }

    [Fact]
    public void The_older_json_package_is_still_read()
    {
        var json = """
            {"format":"pems.definitions/1","exportedAt":"2026-12-01T10:00:00Z","items":[
              {"kind":"model","key":"hse.incident","appKey":"core","title":{"en":"Incident","fa":"رخداد"},"payload":{"fields":[]},"contentHash":"hash-1","versionNumber":2}]}
            """;
        var read = Service().Read(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(json)).ToArray());   // with a byte order mark
        Assert.True(read.Ok);
        Assert.Null(read.Package);
        var item = Assert.Single(read.Definitions);
        Assert.Equal(("model", "hse.incident", "core", "hash-1", 2), (item.Kind, item.Key, item.AppKey, item.ContentHash, item.VersionNumber));
        Assert.Equal("""{"fields":[]}""", item.PayloadJson);
    }

    [Theory]
    [InlineData("hello")]
    [InlineData("""{"format":"pems.definitions/9","items":[]}""")]
    [InlineData("")]
    public void Anything_else_is_refused_in_both_languages(string text)
    {
        var read = Service().Read(Encoding.UTF8.GetBytes(text));
        Assert.False(read.Ok);
        Assert.False(string.IsNullOrWhiteSpace(read.Problem!.En));
        Assert.False(string.IsNullOrWhiteSpace(read.Problem.Fa));
    }
}
