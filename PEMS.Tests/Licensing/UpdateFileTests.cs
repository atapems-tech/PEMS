extern alias VendorTool;
using System.IO.Compression;
using PEMS.Licensing.Formats;
using PEMS.Tests.TestSupport;
using VendorTool::PemsVendorTool.Core;

namespace PEMS.Tests.Licensing;

/// <summary>SCRUM-1576: the one file of an update, from the library of the vendor tool to the new program folder at the client. The versions and the key are made in the test.</summary>
public sealed class UpdateFileTests : IDisposable
{
    private readonly TestUpdateKey _key = new();
    private readonly VendorSide _vendor = new();
    private readonly VersionLedger _versions;
    private readonly VersionLibrary _library;
    private readonly ClientLedger _clients;
    private readonly UpdateBuilder _updates;

    public UpdateFileTests()
    {
        _versions = new VersionLedger(_vendor.Ledger);
        _library = new VersionLibrary(Path.Combine(_vendor.Dir, "library"), _versions, _vendor.Time);
        _clients = new ClientLedger(_vendor.Ledger, _versions, _vendor.Time);
        _updates = new UpdateBuilder(_library, _versions, _clients, _vendor.Time);
        TakeIn("2027.1.0", null, ("PEMS.Web.exe", "one"), ("wwwroot/site.css", "the same"), ("old.dll", "goes"));
        TakeIn("2027.2.0", "2027.1.0", ("PEMS.Web.exe", "two"), ("wwwroot/site.css", "the same"), ("new.dll", "comes"));
        TakeIn("2028.1.0", "2027.2.0", ("PEMS.Web.exe", "three"));
    }

    public void Dispose()
    {
        _key.Dispose();
        _vendor.Dispose();
    }

    private void TakeIn(string version, string? oldestOrigin, params (string Path, string Text)[] files)
    {
        var program = Path.Combine(_vendor.Dir, "pems-" + version, VersionLibrary.Program);
        var list = new ProductList
        {
            Kind = PackageKind.Version, Product = version, Tag = "v" + version, OldestOrigin = oldestOrigin, Parts = [new ListPart(ListPart.Core, ListPart.Core, version)],
            Files = files.Select(f =>
            {
                var at = Path.Combine(program, f.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(at)!);
                File.WriteAllText(at, f.Text);
                return new ListFile(f.Path, new FileInfo(at).Length, ProductFolder.HashOf(at));
            }).ToList(),
        };
        File.WriteAllBytes(Path.Combine(program, ProductListFile.Unsigned), ProductListFile.ToBytes(list));
        _library.TakeIn(Path.GetDirectoryName(program)!, _key.Signer, "tester");
    }

    private string Made(string folder) => _updates.Build("CUST-0001", "2027.1.0", "2027.2.0", _key.Signer, Path.Combine(_vendor.Dir, folder), "tester");

    private string Installed(string version)
    {
        var folder = Path.Combine(_vendor.Dir, "installed-" + version);
        _library.TakeOut(version, folder);
        return Path.Combine(folder, VersionLibrary.Program);
    }

    [Fact]
    public void The_same_choice_gives_the_same_bytes_and_only_what_is_different_goes_along()
    {
        Assert.Equal(["2027.2.0"], _updates.Targets("2027.1.0"));   // 2028.1.0 does not take it in one step
        Assert.Throws<InvalidOperationException>(() => _updates.Plan("2027.1.0", "2028.1.0"));
        var file = Made("one");
        Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(Made("two")));
        using (var zip = ZipFile.OpenRead(file))
            Assert.Equal(["files/PEMS.Web.exe", "files/new.dll", "files/pems-list.json", "pems-list.json"], zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
        Assert.Equal(("2027.2.0", "pems-2027.1.0-2027.2.0.pemsupdate"), (_clients.Deliveries()[0].Version, _clients.Deliveries()[0].File));
    }

    [Fact]
    public void The_new_folder_is_the_target_byte_by_byte()
    {
        var (file, old, made) = (Made("one"), Installed("2027.1.0"), Path.Combine(_vendor.Dir, "made"));
        Assert.Null(UpdateFile.Check(file, old, _key.Trust));
        Assert.Null(UpdateFile.Unpack(file, old, made, _key.Trust));
        var target = Installed("2027.2.0");
        Assert.Equal(Directory.GetFiles(target, "*", SearchOption.AllDirectories).ToDictionary(f => Path.GetRelativePath(target, f), ProductFolder.HashOf),
            Directory.GetFiles(made, "*", SearchOption.AllDirectories).ToDictionary(f => Path.GetRelativePath(made, f), ProductFolder.HashOf));
    }

    [Fact]
    public void A_file_for_another_version_with_another_key_or_changed_is_refused()
    {
        var (file, old) = (Made("one"), Installed("2027.1.0"));
        Assert.Equal(UpdateProblem.List, UpdateFile.Read(file, TestUpdateKey.Nobody).Refusal!.Problem);
        Assert.Equal(UpdateProblem.OtherOrigin, UpdateFile.Check(file, Installed("2027.2.0"), _key.Trust)!.Problem);

        File.AppendAllText(Path.Combine(old, "wwwroot/site.css"), "!");
        Assert.Equal(new UpdateRefusal(UpdateProblem.FileMissing, "wwwroot/site.css"), UpdateFile.Check(file, old, _key.Trust));
        File.WriteAllText(Path.Combine(old, "wwwroot/site.css"), "the same");

        using (var zip = ZipFile.Open(file, ZipArchiveMode.Update)) zip.CreateEntry("files/more.dll");
        Assert.Equal(new UpdateRefusal(UpdateProblem.NotListed, "files/more.dll"), UpdateFile.Check(file, old, _key.Trust));
        using (var zip = ZipFile.Open(file, ZipArchiveMode.Update))
        {
            zip.GetEntry("files/more.dll")!.Delete();
            zip.GetEntry("files/new.dll")!.Delete();
            using var changed = new StreamWriter(zip.CreateEntry("files/new.dll").Open());
            changed.Write("cames");
        }
        Assert.Equal(new UpdateRefusal(UpdateProblem.FileChanged, "new.dll"), UpdateFile.Check(file, old, _key.Trust));
        File.WriteAllText(file, "no zip");
        Assert.Equal(UpdateProblem.NotAFile, UpdateFile.Check(file, old, _key.Trust)!.Problem);
    }
}
