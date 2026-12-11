using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using PEMS.Application.Definitions;
using PEMS.Application.Migration;
using PEMS.Web.Services;

namespace PEMS.Tests.Deployment;

/// <summary>
/// SCRUM-1272: the one service of definition packages writes the definition files of a migrator package in order and reads them back from a definitions package, from a signed vendor package and
/// from the older pems.definitions/1 JSON file; anything else is refused in both languages. Keys are made in the test.
/// </summary>
public sealed class DefinitionPackagesTests : IDisposable
{
    private readonly ECDsa _vendor = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public void Dispose() => _vendor.Dispose();

    private DefinitionPackages Service(bool trustVendor = false)
    {
        var settings = new Dictionary<string, string?>();
        if (trustVendor) settings["Migrator:TrustedKeys:vendor-1"] = Convert.ToBase64String(_vendor.ExportSubjectPublicKeyInfo());
        return new DefinitionPackages(new ConfigurationBuilder().AddInMemoryCollection(settings).Build(), null!, null!);   // reading needs neither the definitions nor the database
    }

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
        var package = MigrationPackageBuilder.Build(PackageKind.Definitions, null, "1.0.0", null, Items.Select(DefinitionPackages.ManifestName).ToList(), [], files, null, null);

        var read = service.Read(package);
        Assert.True(read.Ok);
        Assert.Equal(PackageKind.Definitions, read.Manifest!.Kind);
        Assert.Equal(Items, read.Definitions);
    }

    [Fact]
    public void A_signed_vendor_package_gives_its_definitions_and_needs_the_vendor_key()
    {
        var files = Service().Files(Items.Take(1).ToList());
        var package = MigrationPackageBuilder.Build(PackageKind.Update, "1.0.0", "1.1.0", null, ["model/hse.incident"], [], files, "vendor-1", _vendor);

        var read = Service(trustVendor: true).Read(package);
        Assert.True(read.Ok);
        Assert.Equal(PackageKind.Update, read.Manifest!.Kind);
        Assert.Equal(Items[0], Assert.Single(read.Definitions));

        var untrusted = Service().Read(package);
        Assert.False(untrusted.Ok);
        Assert.Contains("No vendor key", untrusted.Problem!.En);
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
        Assert.Null(read.Manifest);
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
