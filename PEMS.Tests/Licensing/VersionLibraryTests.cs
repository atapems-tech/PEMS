extern alias VendorTool;
using PEMS.Licensing.Formats;
using PEMS.Tests.TestSupport;
using VendorTool::PemsVendorTool.Core;

namespace PEMS.Tests.Licensing;

/// <summary>The library of versions in the vendor tool: a release goes in once and signed, equal files lie once, and it comes out byte by byte. The releases and
/// the key are made in the test.</summary>
public sealed class VersionLibraryTests : IDisposable
{
    private readonly TestSigningKey _key = new();
    private readonly VendorSide _vendor = new();
    private readonly VersionLedger _ledger;
    private readonly VersionLibrary _library;

    public VersionLibraryTests()
    {
        _ledger = new VersionLedger(_vendor.Ledger);
        _library = new VersionLibrary(Path.Combine(_vendor.Dir, "library"), _ledger, _vendor.Time);
    }

    public void Dispose()
    {
        _key.Dispose();
        _vendor.Dispose();
    }

    /// <summary>A release folder as tools/release makes it: two program files, of which one is the same in every version, a symbol file and the notes.</summary>
    private string Release(string version, string? tag = "")
    {
        var release = Path.Combine(_vendor.Dir, "pems-" + version);
        ListFile Write(string path, string text)
        {
            var at = Path.Combine(release, path);
            Directory.CreateDirectory(Path.GetDirectoryName(at)!);
            File.WriteAllText(at, text);
            return new ListFile(path[(path.IndexOf('/') + 1)..], new FileInfo(at).Length, ProductFolder.HashOf(at));
        }
        Write("symbols/PEMS.Web.pdb", "symbols of " + version);
        Write("changes.md", "## " + version);
        var list = new ProductList
        {
            Kind = PackageKind.Version, Product = version, Tag = tag == "" ? "v" + version : tag, BuildDate = new DateOnly(2027, 1, 20),
            Parts = [new ListPart(ListPart.Core, ListPart.Core, version), new ListPart("desk", ListPart.Module, "1.0.0")],
            Files = [Write("program/PEMS.Web.exe", "program " + version), Write("program/wwwroot/site.css", "the same style")],
            Changes = new ListChanges("Something new", "Something new", ["SCRUM-1"]),
        };
        File.WriteAllBytes(Path.Combine(release, "program", ProductListFile.Unsigned), ProductListFile.ToBytes(list));
        return release;
    }

    private static Dictionary<string, string> ContentOf(string folder)
        => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).ToDictionary(f => Path.GetRelativePath(folder, f), ProductFolder.HashOf);

    [Fact]
    public void A_release_is_signed_when_it_goes_in_and_comes_out_byte_by_byte()
    {
        var release = Release("2027.1.0");
        Assert.Contains("not signed", Assert.Throws<InvalidOperationException>(() => _library.TakeIn(release, null, "tester")).Message);
        _library.TakeIn(release, _key.Signer, "tester");
        _library.TakeIn(Release("2027.2.0"), _key.Signer, "tester");

        Assert.Equal(3, Directory.GetFiles(Path.Combine(_library.Root, "files")).Length);   // the style lies there once
        var setup = Path.Combine(release, VersionLibrary.SetupOf("2027.1.0"));
        File.WriteAllText(setup, "installer");
        _library.AddSetup("2027.1.0", setup, "tester");
        Assert.Throws<InvalidOperationException>(() => _library.AddSetup("2027.1.0", setup, "tester"));

        var taken = Path.Combine(_vendor.Dir, "taken");
        _library.TakeOut("2027.1.0", taken);
        Assert.Equal(ContentOf(release), ContentOf(taken));
        Assert.True(ProductFolder.ListOf(Path.Combine(taken, VersionLibrary.Program), _key.Trust).Ok);
        Assert.Throws<InvalidOperationException>(() => _library.TakeOut("2027.1.0", taken));
        Assert.True(_vendor.Ledger.VerifyAuditChain());
    }

    [Fact]
    public void A_version_goes_in_once_and_only_whole_and_from_a_tag()
    {
        string Refused(string release) => Assert.Throws<InvalidOperationException>(() => _library.TakeIn(release, _key.Signer, "tester")).Message;
        Assert.Contains("trial", Refused(Release("2027.1.0", tag: null)));
        var release = Release("2027.1.0");
        File.AppendAllText(Path.Combine(release, "program", "PEMS.Web.exe"), "!");
        Assert.Contains("PEMS.Web.exe", Refused(release));
        Assert.Empty(_ledger.Versions());

        _library.TakeIn(Release("2027.1.0"), _key.Signer, "tester");
        Assert.Contains("already", Refused(Release("2027.1.0")));
        Assert.Equal("2027.1.0", Assert.Single(_ledger.Versions()).Version);
    }

    [Fact]
    public void The_ledger_says_who_got_a_file_and_what_runs_where_and_keeps_what_stood_there_before()
    {
        var release = Release("2027.1.0");
        File.WriteAllText(Path.Combine(release, VersionLibrary.SetupOf("2027.1.0")), "installer");
        _library.TakeIn(release, _key.Signer, "tester");
        var clients = new ClientLedger(_vendor.Ledger, _ledger, _vendor.Time);
        var day = new DateOnly(2027, 2, 1);

        clients.Deliver("CUST-0001", "2027.1.0", VersionLibrary.SetupOf("2027.1.0"), day, "on a stick", "tester");
        clients.SetResult(clients.Deliveries().Single().Id, "installed", "tester");
        Assert.Equal(("installed", day), (clients.Deliveries().Single().Result, clients.Deliveries().Single().Date));
        Assert.Throws<InvalidOperationException>(() => clients.Deliver("CUST-0001", "2027.1.0", "another.exe", day, "on a stick", "tester"));
        Assert.Throws<InvalidOperationException>(() => clients.Deliver("CUST-9999", "2027.1.0", VersionLibrary.SetupOf("2027.1.0"), day, "on a stick", "tester"));

        var deployed = new VendorTool::PemsVendorTool.Core.Deployment("CUST-0001", "Main site", null, "2027.1.0", _library.ModulesOf("2027.1.0"), day);
        clients.Deploy(deployed, "tester");
        clients.Deploy(deployed with { Version = "2027.1.1" }, "tester");
        Assert.Equal(("2027.1.1", "desk 1.0.0"), (clients.Deployments().Single().Version, clients.Deployments().Single().Modules));
        Assert.Contains("before=Main site, 2027.1.0", _vendor.Ledger.AuditLog().Last().Detail);
        Assert.Equal(["SCRUM-1"], _library.ListOf("2027.1.0").Changes!.Issues);

        Assert.True(_vendor.Ledger.VerifyAuditChain());
        using (var c = _vendor.Ledger.Open())
        using (var cmd = c.CreateCommand()) { cmd.CommandText = "UPDATE audit SET detail='another' WHERE seq=1"; cmd.ExecuteNonQuery(); }
        Assert.False(_vendor.Ledger.VerifyAuditChain());
    }

    [Fact]
    public void The_check_names_each_file_that_is_not_as_it_was_and_the_second_copy_is_whole()
    {
        _library.TakeIn(Release("2027.1.0"), _key.Signer, "tester");
        var copy = Path.Combine(_vendor.Dir, "copy");
        Assert.Empty(_library.CopyTo(copy));
        Assert.Equal("2027.1.0", new VersionLedger(new Ledger(Path.Combine(copy, "ledger.sqlite"))).Versions().Single().Version);

        var style = _library.ListOf("2027.1.0").Files.Single(f => f.Path == "wwwroot/site.css");
        File.WriteAllText(Path.Combine(_library.Root, "files", style.Sha256), "another");
        File.Delete(Path.Combine(_library.Root, "versions", "2027.1.0", "symbols", "PEMS.Web.pdb"));
        Assert.Equal(["2027.1.0: wwwroot/site.css", "2027.1.0: symbols/PEMS.Web.pdb"], _library.Check());
        Assert.Throws<InvalidOperationException>(() => _library.CopyTo(Path.Combine(_library.Root, "copy")));
    }
}
