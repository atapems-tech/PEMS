extern alias VendorTool;
using PEMS.Licensing.Formats;
using PEMS.Tests.Licensing;
using VendorTool::PemsVendorTool.Core;

namespace PEMS.Tests.TestSupport;

/// <summary>Three made-up versions in a library of the vendor tool, with a key made in memory: 2027.1.0, 2027.2.0 that follows it, and 2028.1.0.</summary>
public sealed class MadeVersions : IDisposable
{
    private readonly VendorSide _vendor = new();
    private readonly VersionLibrary _library;

    public TestSigningKey Key { get; } = new();
    public ClientLedger Clients { get; }
    public UpdateBuilder Updates { get; }
    public string Dir => _vendor.Dir;

    public MadeVersions()
    {
        var versions = new VersionLedger(_vendor.Ledger);
        _library = new VersionLibrary(Path.Combine(Dir, "library"), versions, _vendor.Time);
        Clients = new ClientLedger(_vendor.Ledger, versions, _vendor.Time);
        Updates = new UpdateBuilder(_library, versions, Clients, _vendor.Time);
        TakeIn("2027.1.0", null, ("PEMS.Web.exe", "one"), ("PEMS.Updater.exe", "one"), ("wwwroot/site.css", "the same"), ("old.dll", "goes"));
        TakeIn("2027.2.0", "2027.1.0", ("PEMS.Web.exe", "two"), ("PEMS.Updater.exe", "one"), ("wwwroot/site.css", "the same"), ("new.dll", "comes"));
        TakeIn("2028.1.0", "2027.2.0", ("PEMS.Web.exe", "three"));
    }

    public void Dispose()
    {
        Key.Dispose();
        _vendor.Dispose();
    }

    private void TakeIn(string version, string? oldestOrigin, params (string Path, string Text)[] files)
    {
        var program = Path.Combine(Dir, "pems-" + version, VersionLibrary.Program);
        var list = new ProductList
        {
            Kind = PackageKind.Version, Product = version, Tag = "v" + version, OldestOrigin = oldestOrigin, Parts = [new ListPart(ListPart.Core, ListPart.Core, version)],
            Files = files.Select(f =>
            {
                var at = Path.Combine(program, f.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(at)!);
                System.IO.File.WriteAllText(at, f.Text);
                return new ListFile(f.Path, new FileInfo(at).Length, ProductFolder.HashOf(at));
            }).ToList(),
        };
        System.IO.File.WriteAllBytes(Path.Combine(program, ProductListFile.Unsigned), ProductListFile.ToBytes(list));
        _library.TakeIn(Path.GetDirectoryName(program)!, Key.Signer, "tester");
    }

    /// <summary>The update file from 2027.1.0 to 2027.2.0.</summary>
    public string File(string folder) => Updates.Build("CUST-0001", "2027.1.0", "2027.2.0", Key.Signer, Path.Combine(Dir, folder), "tester");

    /// <summary>The program folder of a version, as a client has it.</summary>
    public string Installed(string version)
    {
        var folder = Path.Combine(Dir, "installed-" + version);
        _library.TakeOut(version, folder);
        return Path.Combine(folder, VersionLibrary.Program);
    }
}
