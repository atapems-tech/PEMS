extern alias VendorTool;
using System.Text;
using PEMS.Licensing.Crypto;
using PEMS.Licensing.Formats;
using PEMS.Tests.TestSupport;
using VendorTool::PemsVendorTool.Core;

namespace PEMS.Tests.Licensing;

/// <summary>The signed list of a version (plan/adr/0018): who may sign it, what it refuses, what is different between two versions and whether a folder is
/// what its list says. Keys and folders are made in the test.</summary>
public sealed class ProductListTests : IDisposable
{
    private readonly TestUpdateKey _key = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("pems-list-").FullName;

    public void Dispose()
    {
        _key.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private static ListFile FileOf(string path, string text)
        => new(path, Encoding.UTF8.GetByteCount(text), ProductListFile.Hash(Encoding.UTF8.GetBytes(text)), ListPart.Core);

    private static ProductList Version(string product, params ListFile[] files) => new()
    {
        Kind = PackageKind.Version, Product = product, Tag = "v" + product, BuildDate = new DateOnly(2027, 1, 20), Files = files,
        Parts = [new ListPart(ListPart.Core, ListPart.Core, product), new ListPart("shop", ListPart.Module, "1.0.0", new CoreRange("2027.1.0"))],
        Migrations = ["20270101000000_First"],
    };

    private void Write(string path, string text)
    {
        var at = Path.Combine(_folder, path);
        Directory.CreateDirectory(Path.GetDirectoryName(at)!);
        File.WriteAllText(at, text);
    }

    private LicenseFailure Refused(ProductList list, UpdateKeys? trust = null)
        => ProductListFile.ReadSigned(ListSigner.Sign(ProductListFile.ToBytes(list), _key.Signer), trust ?? _key.Trust).Failure;

    [Fact]
    public void A_signed_list_reads_back_with_its_hash_and_its_signer()
    {
        var content = ProductListFile.ToBytes(Version("2027.1.0", FileOf("PEMS.Web.exe", "program")));
        var read = ProductListFile.ReadSigned(ListSigner.Sign(content, _key.Signer), _key.Trust).Value!;
        Assert.Equal(content, ProductListFile.ToBytes(read.List));
        Assert.Equal((ProductListFile.Hash(content), TestUpdateKey.KeyId), (read.Hash, read.SignedBy));
        Assert.Equal(read.Hash, ProductListFile.ReadUnsigned(content).Value!.Hash);   // the signature does not change it
    }

    [Fact]
    public void The_list_the_release_writes_is_read_here()   // the same file is the expectation of tools/release/test_release.py
    {
        var content = File.ReadAllBytes(Path.Combine(SupportedReleases.RepoRoot(), "tools", "release", "sample-list.json"));
        var list = ProductListFile.ReadUnsigned(content).Value!.List;
        Assert.Equal((PackageKind.Version, "2027.2.0", "v2027.2.0", (DateOnly?)new DateOnly(2027, 2, 3), "2027.1.0"),
            (list.Kind, list.Product, list.Tag, list.BuildDate, list.OldestOrigin));
        Assert.Equal(new ListPart(ListPart.Core, ListPart.Core, "2027.2.0"), list.Parts[0]);
        Assert.Equal(new ListPart("shop", ListPart.Module, "1.1.0", new CoreRange("2027.1.0", "2027.9.9")), list.Parts[1]);
        Assert.Equal(["core", "shop", "core", "shop"], list.Files.Select(f => f.Part));
        Assert.Equal((FileOf("PEMS.Web.exe", "PEMS.Web.exe"), "20270101000000_First"), (list.Files[0], list.Migrations.Single()));
        Assert.Equal(("Shop 1.1.0: New.", "SCRUM-7"), (list.Changes!.En, list.Changes.Issues.Single()));
    }

    [Fact]
    public void An_update_key_and_a_licence_key_never_stand_in_for_each_other()
    {
        var content = ProductListFile.ToBytes(Version("2027.1.0"));
        var asLicence = SignedFileCodec.Create(FileFormats.Licence, content, FileFormats.AlgVendor, _key.Signer.KeyId, _key.Signer.Sign);
        Assert.Equal(LicenseFailure.UnknownFormat, ProductListFile.ReadSigned(asLicence, _key.Trust).Failure);

        // the same key and content, only the name of the format changed: the prefix below the signature is another one
        var renamed = asLicence.Replace($"\"{FileFormats.Licence}\"", $"\"{FileFormats.List}\"");
        Assert.Equal(LicenseFailure.BadSignature, ProductListFile.ReadSigned(renamed, _key.Trust).Failure);
        var licenceKeys = new TrustedKeySet([new TrustedKey(_key.Signer.KeyId, _key.Signer.PublicKey)]);
        var list = ListSigner.Sign(content, _key.Signer).Replace($"\"{FileFormats.List}\"", $"\"{FileFormats.Licence}\"");
        Assert.Equal(LicenseFailure.BadSignature, licenceKeys.Open(list, FileFormats.Licence).Failure);

        // a key that is only in the licence list signs no version
        using var licence = new TestUpdateKey();
        Assert.Equal(LicenseFailure.UnknownKey, Refused(Version("2027.1.0"), new UpdateKeys([new TrustedKey("another", licence.Signer.PublicKey)])));
        Assert.Empty(TrustedKeySet.LoadEmbedded().Keys.Select(k => k.PublicKey).Intersect(UpdateKeys.Embedded.Keys.Select(k => k.PublicKey)));
    }

    [Fact]
    public void A_retired_key_signs_only_what_was_built_before()
    {
        UpdateKeys Until(int day) => new([new TrustedKey(TestUpdateKey.KeyId, _key.Signer.PublicKey, new DateTimeOffset(2027, 1, day, 0, 0, 0, TimeSpan.Zero))]);
        Assert.Equal(LicenseFailure.None, Refused(Version("2027.1.0"), Until(21)));
        Assert.Equal(LicenseFailure.KeyRetired, Refused(Version("2027.1.0"), Until(19)));
        Assert.Equal(LicenseFailure.KeyRetired, Refused(Version("2027.1.0") with { BuildDate = null }, Until(21)));
    }

    [Fact]
    public void A_list_with_a_wrong_place_is_refused_although_its_signature_is_right()
    {
        var good = Version("2027.1.0", FileOf("a.dll", "a"));
        Assert.Equal(LicenseFailure.None, Refused(good));
        Assert.Equal(LicenseFailure.UnknownVersion, Refused(good with { Form = 3 }));
        ProductList[] wrong =
        [
            good with { Product = "2027.01.0" }, good with { Product = "2027.1" }, good with { OldestOrigin = "first" },
            good with { Files = [FileOf("a.dll", "a"), FileOf("A.dll", "b")] }, good with { Files = [FileOf("a.dll", "a") with { Sha256 = "00" }] },
            good with { Files = [FileOf("a.dll", "a") with { Part = "nobody" }] }, good with { Parts = [good.Parts[0], good.Parts[0]] },
        ];
        Assert.All(wrong, list => Assert.Equal(LicenseFailure.BadEncoding, Refused(list)));
        foreach (var path in new[] { "../a.dll", "/a.dll", "x/../a.dll", "c:/a.dll", "x\\a.dll", "x//a.dll", "a.dll.", "" })
            Assert.Equal(LicenseFailure.BadEncoding, Refused(good with { Files = [FileOf(path, "a")] }));
        foreach (var text in new[] { "{}", "[]", "null", "no json", """{"form":2,"kind":1,"product":"2027.1.0"}""",
            """{"form":2,"kind":"version","product":"2027.1.0","files":null}""" })
            Assert.False(ProductListFile.ReadUnsigned(Encoding.UTF8.GetBytes(text)).Ok);
    }

    [Fact]
    public void The_difference_names_new_changed_and_gone_files_parts_and_migrations()
    {
        var from = Version("2027.1.0", FileOf("same.dll", "1"), FileOf("changed.dll", "1"), FileOf("gone.dll", "1"));
        var to = Version("2027.2.0", FileOf("same.dll", "1"), FileOf("changed.dll", "2"), FileOf("new.dll", "1")) with
        {
            Migrations = ["20270101000000_First", "20270201000000_Second"],
            Parts = [new ListPart(ListPart.Core, ListPart.Core, "2027.2.0"), new ListPart("desk", ListPart.Module, "1.0.0")],
        };
        var difference = ListDifference.Between(from, to);
        Assert.Equal(["new.dll"], difference.NewFiles.Select(f => f.Path));
        Assert.Equal([to.Files[1]], difference.ChangedFiles);
        Assert.Equal(["gone.dll"], difference.GoneFiles.Select(f => f.Path));
        Assert.Equal(["desk"], difference.NewParts.Select(p => p.Name));
        Assert.Equal(["2027.2.0"], difference.ChangedParts.Select(p => p.Version));
        Assert.Equal(["shop"], difference.GoneParts.Select(p => p.Name));
        Assert.Equal(["20270201000000_Second"], difference.NewMigrations);
    }

    [Fact]
    public void A_folder_is_signed_only_when_it_is_what_its_list_says_and_then_reads_its_own_list()
    {
        Write("PEMS.Web.exe", "program");
        Write("wwwroot/site.css", "style");
        var list = Version("2027.1.0", FileOf("PEMS.Web.exe", "program"), FileOf("wwwroot/site.css", "style"));
        File.WriteAllBytes(Path.Combine(_folder, ProductListFile.Unsigned), ProductListFile.ToBytes(list));

        Write("wwwroot/extra.js", "x");
        Assert.Equal([("wwwroot/extra.js", FileProblem.NotListed)], ProductFolder.Check(_folder, list));
        Assert.Contains("extra.js", Assert.Throws<InvalidOperationException>(() => ListSigner.SignFolder(_folder, _key.Signer)).Message);
        File.Delete(Path.Combine(_folder, "wwwroot/extra.js"));

        ListSigner.SignFolder(_folder, _key.Signer);
        Assert.Equal("2027.1.0", ProductFolder.ListOf(_folder, _key.Trust).Value!.List.Product);
        Assert.Empty(ProductFolder.Check(_folder, list));

        Write("PEMS.Web.exe", "another");   // the same length
        File.Delete(Path.Combine(_folder, "wwwroot/site.css"));
        Assert.Equal([("PEMS.Web.exe", FileProblem.Changed), ("wwwroot/site.css", FileProblem.Missing)], ProductFolder.Check(_folder, list));
    }

    [Fact]
    public void The_sign_command_says_when_there_is_no_key_and_asks_no_passphrase()
    {
        static string Never() => throw new InvalidOperationException("asked");
        string Told(params string[] args)
        {
            var told = new StringWriter();
            Assert.Equal(1, SignCommand.Run(args, Never, told));
            return told.ToString();
        }
        Assert.Contains("No key was given", Told());
        Assert.Contains("No key was given", Told(_folder));
        Assert.Contains("does not exist", Told(_folder, "--key", Path.Combine(_folder, "none.json")));
    }
}
