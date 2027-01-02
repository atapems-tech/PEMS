extern alias VendorTool;
using System.Text;
using PEMS.Application.Migration;
using PEMS.Licensing.Formats;
using PEMS.Tests.TestSupport;
using VendorTool::PemsVendorTool.Core;

namespace PEMS.Tests.Licensing;

/// <summary>SCRUM-47, SCRUM-302: a module goes to a client alone, in a signed package that fits the core there.</summary>
public sealed class PackageSignerTests : IDisposable
{
    private readonly VendorSide _vendor = new();
    private readonly TestSigningKey _key = new();

    public void Dispose()
    {
        _key.Dispose();
        _vendor.Dispose();
    }

    private static byte[] Module(string from) => MigrationPackage.Build(new ProductList
    {
        Kind = PackageKind.Definitions, Product = "2027.2.0", Definitions = ["module/desk"], Parts = [new ListPart("desk", ListPart.Module, "1.3.0", new CoreRange(from, null))],
    }, new Dictionary<string, byte[]> { [MigrationPackage.DefinitionsFolder + "0001-core.module.desk.json"] = Encoding.UTF8.GetBytes("{}") });

    [Fact]
    public void A_module_is_signed_for_a_site_it_fits_and_refused_for_another_core()
    {
        var versions = new VersionLedger(_vendor.Ledger);
        var clients = new ClientLedger(_vendor.Ledger, versions, _vendor.Time);
        var signer = new PackageSigner(versions, clients, _vendor.Time);
        var site = new VendorTool::PemsVendorTool.Core.Deployment("CUST-0001", "Main site", null, "2027.1.0", "", new DateOnly(2026, 11, 1));
        var folder = Path.Combine(_vendor.Dir, "packages");

        var file = signer.Sign(site, Module("2027.1.0"), _key.Signer, folder, "tester");
        var read = MigrationPackage.Read(File.ReadAllBytes(file), versions.Keys());
        Assert.True(read.IsSigned);
        var delivery = Assert.Single(clients.Deliveries());
        Assert.Equal(read.Hash, delivery.Sha256);   // what the client's installation records and reports

        Assert.Throws<InvalidOperationException>(() => signer.Sign(site, Module("2027.2.0"), _key.Signer, folder, "tester"));
        Assert.Single(clients.Deliveries());
    }
}
