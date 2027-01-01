using System.IO.Compression;
using System.Text;
using PEMS.Application.Migration;
using PEMS.Licensing.Crypto;
using PEMS.Licensing.Formats;
using PEMS.Tests.TestSupport;
using PEMS.UI.Abstractions;

namespace PEMS.Tests.Deployment;

/// <summary>A package of each kind is classified by the detector, and an unknown, unsigned, unlisted or changed package is refused. Keys are made in the
/// test; nothing is read from a file.</summary>
public sealed class MigrationPackageTests : IDisposable
{
    private const string DataFile = "data/departments.json", Definition = "definitions/0001-core.page.departments.json";
    private readonly TestUpdateKey _key = new();

    public void Dispose() => _key.Dispose();

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);
    private static Dictionary<string, byte[]> Data() => new() { [DataFile] = Bytes("[{\"code\":\"D1\"}]") };

    private static ProductList List(PackageKind kind, string to = "1.1.0", string? from = null) => new()
    {
        Kind = kind, Product = to, From = from is null ? null : new ListOrigin(from), Definitions = ["page/departments"],
        DataSets = [new PackageDataSet("Department", "append", DataFile, 1)],
    };

    private byte[] Signed(PackageKind kind, string to = "1.1.0", string? from = null) => _key.Sign(MigrationPackage.Build(List(kind, to, from), Data()));

    private static byte[] Unsigned() => MigrationPackage.Build(
        new ProductList { Kind = PackageKind.Definitions, Product = "1.1.0", Definitions = ["page/departments"] },
        new Dictionary<string, byte[]> { [Definition] = Bytes("{\"kind\":\"page\"}") });

    private static DatabaseState Empty() => new(true, null, new HashSet<string>());
    private static DatabaseState Installed(string version = "1.0.0", params string[] fed) => new(false, version, fed.ToHashSet());

    private PackageAction Action(byte[] package, DatabaseState db) => MigrationPackage.Detect(MigrationPackage.Read(package, _key.Trust), db).Action;

    private string Refusal(byte[] package, UpdateKeys? trust = null)
        => Assert.Throws<PackageRefusedException>(() => MigrationPackage.Read(package, trust ?? _key.Trust)).Message;

    [Fact]
    public void An_install_package_installs_an_empty_database_and_is_refused_on_a_used_one()
    {
        Assert.Equal(PackageAction.Install, Action(Signed(PackageKind.Install), Empty()));
        Assert.Equal(PackageAction.Refused, Action(Signed(PackageKind.Install), Installed()));
    }

    [Fact]
    public void An_update_needs_its_from_version_and_a_newer_target()
    {
        Assert.Equal(PackageAction.Update, Action(Signed(PackageKind.Update, "1.1.0", "1.0.0"), Installed("1.0.0")));
        Assert.Equal(PackageAction.Refused, Action(Signed(PackageKind.Update, "1.1.0", "1.0.0"), Installed("0.9.0")));   // another version is installed
        Assert.Equal(PackageAction.Refused, Action(Signed(PackageKind.Update, "1.0.0", "1.0.0"), Installed("1.0.0")));   // not newer
        Assert.Equal(PackageAction.Refused, Action(Signed(PackageKind.Update, "1.1.0", "1.0.0"), Empty()));              // nothing to update
        Assert.Equal(PackageAction.Refused, Action(Signed(PackageKind.Update), Installed()));                            // names no origin
    }

    [Fact]
    public void A_feed_is_a_feed_the_first_time_and_a_refeed_when_its_hash_was_fed_before()
    {
        var package = Signed(PackageKind.Feed);
        var hash = MigrationPackage.Read(package, _key.Trust).Hash;
        Assert.Equal(PackageAction.Feed, Action(package, Installed()));
        Assert.Equal(PackageAction.Refeed, Action(package, Installed("1.0.0", hash)));
        Assert.Equal(PackageAction.Refused, Action(package, Empty()));
    }

    [Fact]
    public void A_package_signed_by_a_key_nobody_trusts_is_refused()
    {
        using var other = new TestUpdateKey();   // the same name, another key
        Assert.Contains("signature", Refusal(other.Sign(MigrationPackage.Build(List(PackageKind.Feed), Data()))));
        Assert.Contains("not trusted", Refusal(Signed(PackageKind.Feed), new UpdateKeys([new TrustedKey("another", _key.Signer.PublicKey)])));
        Assert.Contains("trusts no key", Refusal(Signed(PackageKind.Feed), TestUpdateKey.Nobody));
    }

    [Fact]
    public void A_changed_file_a_missing_file_and_an_unlisted_file_are_refused()
    {
        var good = Signed(PackageKind.Feed);
        const string file = ProductListFile.FilesFolder + DataFile;
        Assert.Contains("checksum", Refusal(Rewrite(good, z => z[file] = Bytes("[{\"code\":\"D2\"}]"))));
        Assert.Contains("not in the package", Refusal(Rewrite(good, z => z.Remove(file))));
        Assert.Contains("not in the list", Refusal(Rewrite(good, z => z["files/extra.sql"] = Bytes("select 1"))));
        Assert.Contains("not in the list", Refusal(Rewrite(good, z => z["extra.sql"] = Bytes("select 1"))));
        Assert.Contains("not allowed", Refusal(Rewrite(good, z => z["files/../extra.sql"] = Bytes("select 1"))));
    }

    [Fact]
    public void A_package_without_a_list_with_two_lists_or_that_is_no_zip_is_refused_in_both_languages()
    {
        var good = Signed(PackageKind.Feed);
        Assert.Contains("one list", Refusal(Rewrite(good, z => z[ProductListFile.Unsigned] = z[ProductListFile.Signed])));
        Assert.Contains("not a package", Refusal(Bytes("hello")));
        var none = Assert.Throws<PackageRefusedException>(() => MigrationPackage.Read(Rewrite(good, z => z.Remove(ProductListFile.Signed)), _key.Trust));
        Assert.Contains("one list", DefaultTexts.In(none.Reason, "en"));
        Assert.Matches("[؀-ۿ]", DefaultTexts.In(none.Reason, "fa"));
    }

    [Fact]
    public void A_definitions_package_may_be_unsigned_and_becomes_an_import_into_the_change_set()   // SCRUM-1272
    {
        var content = MigrationPackage.Read(Unsigned(), TestUpdateKey.Nobody);   // no key is needed
        Assert.False(content.IsSigned);
        Assert.Equal([Definition], content.Files.Keys);
        Assert.Equal(PackageAction.Import, MigrationPackage.Detect(content, Installed()).Action);
        Assert.Equal(PackageAction.Refused, MigrationPackage.Detect(content, Empty()).Action);
        Assert.Contains("checksum", Refusal(Rewrite(Unsigned(), z => z[ProductListFile.FilesFolder + Definition] = Bytes("{\"kind\":\"form\"}"))));
    }

    [Fact]
    public void Another_kind_without_a_signature_and_a_definitions_package_with_data_are_refused()   // SCRUM-1272
    {
        foreach (var kind in new[] { PackageKind.Feed, PackageKind.Install, PackageKind.Update, PackageKind.Version })
            Assert.Contains("not signed", Refusal(MigrationPackage.Build(List(kind), Data())));
        Assert.Contains("only definitions",
            Assert.Throws<PackageRefusedException>(() => MigrationPackage.Build(List(PackageKind.Definitions), Data())).Message);
    }

    [Theory]
    [InlineData("1.10.0", "1.9.0", 1)]
    [InlineData("1.0", "1.0.0", 0)]
    [InlineData("2.0.0", "10.0.0", -1)]
    public void Versions_compare_by_number(string a, string b, int sign) => Assert.Equal(sign, Math.Sign(MigrationPackage.CompareVersions(a, b)));

    /// <summary>The same zip after the test changed its files.</summary>
    private static byte[] Rewrite(byte[] zipBytes, Action<Dictionary<string, byte[]>> change)
    {
        var files = new Dictionary<string, byte[]>();
        using (var zip = new ZipArchive(new MemoryStream(zipBytes)))
            foreach (var e in zip.Entries) { using var s = e.Open(); using var ms = new MemoryStream(); s.CopyTo(ms); files[e.FullName] = ms.ToArray(); }
        change(files);
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
            foreach (var f in files) { using var s = zip.CreateEntry(f.Key).Open(); s.Write(f.Value); }
        return output.ToArray();
    }
}
