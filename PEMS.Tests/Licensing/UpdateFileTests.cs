using System.IO.Compression;
using PEMS.Licensing.Formats;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Licensing;

/// <summary>SCRUM-1576: the one file of an update, from the library of the vendor tool to the new program folder at the client. The versions and the key are made in the test.</summary>
public sealed class UpdateFileTests : IDisposable
{
    private readonly MadeVersions _made = new();

    public void Dispose() => _made.Dispose();

    [Fact]
    public void The_same_choice_gives_the_same_bytes_and_only_what_is_different_goes_along()
    {
        Assert.Equal(["2027.2.0"], _made.Updates.Targets("2027.1.0"));   // 2028.1.0 does not take it in one step
        Assert.Throws<InvalidOperationException>(() => _made.Updates.Plan("2027.1.0", "2028.1.0"));
        var file = _made.File("one");
        Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(_made.File("two")));
        using (var zip = ZipFile.OpenRead(file))
            Assert.Equal(["files/PEMS.Web.exe", "files/new.dll", "files/pems-list.json", "pems-list.json"], zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
        Assert.Equal(("2027.2.0", "pems-2027.1.0-2027.2.0.pemsupdate"), (_made.Clients.Deliveries()[0].Version, _made.Clients.Deliveries()[0].File));
    }

    [Fact]
    public void Only_a_file_marked_as_a_security_repair_says_it_is_free()   // SCRUM-293
    {
        var free = _made.Updates.Build("CUST-0001", "2027.1.0", "2027.2.0", _made.Key.Signer, Path.Combine(_made.Dir, "free"), "tester", free: true);
        Assert.Equal((null, true), (UpdateFile.Read(_made.File("one"), _made.Key.Trust).List!.List.Free, UpdateFile.Read(free, _made.Key.Trust).List!.List.Free));
    }

    [Fact]
    public void The_new_folder_is_the_target_byte_by_byte()
    {
        var (file, old, made) = (_made.File("one"), _made.Installed("2027.1.0"), Path.Combine(_made.Dir, "made"));
        Assert.Empty(UpdateFile.Check(file, old, _made.Key.Trust));
        Assert.Null(UpdateFile.Unpack(file, old, made, _made.Key.Trust));
        var target = _made.Installed("2027.2.0");
        Assert.Equal(Directory.GetFiles(target, "*", SearchOption.AllDirectories).ToDictionary(f => Path.GetRelativePath(target, f), ProductFolder.HashOf),
            Directory.GetFiles(made, "*", SearchOption.AllDirectories).ToDictionary(f => Path.GetRelativePath(made, f), ProductFolder.HashOf));
    }

    [Fact]
    public void A_file_for_another_version_with_another_key_or_changed_is_refused()
    {
        var (file, old) = (_made.File("one"), _made.Installed("2027.1.0"));
        Assert.Equal(UpdateProblem.List, UpdateFile.Read(file, TestSigningKey.Nobody).Refusal!.Problem);
        Assert.Equal(UpdateProblem.OtherOrigin, Assert.Single(UpdateFile.Check(file, _made.Installed("2027.2.0"), _made.Key.Trust)).Problem);

        File.AppendAllText(Path.Combine(old, "wwwroot/site.css"), "!");
        Assert.Equal(new UpdateRefusal(UpdateProblem.FileMissing, "wwwroot/site.css"), Assert.Single(UpdateFile.Check(file, old, _made.Key.Trust)));
        File.WriteAllText(Path.Combine(old, "wwwroot/site.css"), "the same");

        using (var zip = ZipFile.Open(file, ZipArchiveMode.Update)) zip.CreateEntry("files/more.dll");
        Assert.Equal(new UpdateRefusal(UpdateProblem.NotListed, "files/more.dll"), Assert.Single(UpdateFile.Check(file, old, _made.Key.Trust)));
        using (var zip = ZipFile.Open(file, ZipArchiveMode.Update))
        {
            zip.GetEntry("files/more.dll")!.Delete();
            zip.GetEntry("files/new.dll")!.Delete();
            using var changed = new StreamWriter(zip.CreateEntry("files/new.dll").Open());
            changed.Write("cames");
        }
        Assert.Equal(new UpdateRefusal(UpdateProblem.FileChanged, "new.dll"), Assert.Single(UpdateFile.Check(file, old, _made.Key.Trust)));
        File.WriteAllText(file, "no zip");
        Assert.Equal(UpdateProblem.NotAFile, Assert.Single(UpdateFile.Check(file, old, _made.Key.Trust)).Problem);
    }
}
