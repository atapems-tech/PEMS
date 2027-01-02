using PEMS.Licensing.Formats;

namespace PemsVendorTool.Core;

/// <summary>Every version as it was released, for good (plan/adr/0018). A file of the program lies once in <c>files/&lt;sha256&gt;</c>, however many versions
/// have it; <c>versions/&lt;version&gt;/</c> has the signed list, the notes, the symbols and the installer. A version goes in once and is never changed.</summary>
public sealed class VersionLibrary(string directory, VersionLedger ledger, TimeProvider time)
{
    /// <summary>The parts of a release folder (tools/release/Release.ps1).</summary>
    public const string Program = "program", Symbols = "symbols", Notes = "changes.md";

    public static string SetupOf(string version) => $"PEMS-Setup-{version}.exe";

    public string Root { get; } = Path.GetFullPath(directory);

    /// <summary>Takes in the folder of a release. A list that is not signed yet is signed first, which needs the <paramref name="signer"/>.</summary>
    public LibraryVersion TakeIn(string release, VendorSigner? signer, string operatorName)
    {
        var program = Path.Combine(release, Program);
        if (!Directory.Exists(program))
            throw new InvalidOperationException($"{release} has no folder \"{Program}\". Give the folder a release made, pems-<version>.");
        if (signer is not null) ledger.Know(signer.KeyId, signer.PublicKey, operatorName, time.GetUtcNow());
        var unsigned = Path.Combine(program, ProductListFile.Unsigned);
        if (File.Exists(unsigned))
        {
            RefuseWrong(ListIn(ProductListFile.ReadUnsigned(File.ReadAllBytes(unsigned))).List);
            if (signer is null) throw new InvalidOperationException("The version is not signed yet: give the passphrase of the signing key.");
            ListSigner.SignFolder(program, signer);
        }
        var read = ListIn(ProductFolder.ListOf(program, ledger.Keys()));
        var list = read.List;
        RefuseWrong(list);
        if (ProductFolder.Check(program, list) is { Count: > 0 } wrong)
            throw new InvalidOperationException($"The program is not what its list says: {string.Join(", ", wrong.Take(10).Select(w => $"{w.Path} ({w.Problem})"))}");

        foreach (var file in list.Files) Keep(Path.Combine(program, file.Path), file.Sha256);
        var version = new LibraryVersion(list.Product, list.Tag!, list.Commit, list.BuildDate, read.Hash, read.SignedBy!, time.GetUtcNow());
        var artifacts = Beside(release, list.Product).ToList();
        ledger.Add(version, artifacts, operatorName, () => Place(release, version.Version, artifacts));
        return version;
    }

    /// <summary>Adds the installer, which is made after the signature because it carries the signed list.</summary>
    public void AddSetup(string version, string file, string operatorName)
    {
        var name = SetupOf(version);
        if (ledger.Version(version) is null) throw new InvalidOperationException($"The library has no version {version}.");
        if (FileOf(version, name) is not null) throw new InvalidOperationException($"Version {version} has its installer already; it is never changed.");
        if (!string.Equals(Path.GetFileName(file), name, StringComparison.OrdinalIgnoreCase) || !File.Exists(file))
            throw new InvalidOperationException($"Give the whole path of {name}.");
        ledger.Add(ArtifactOf(version, file, name, "installer"), operatorName, time.GetUtcNow(),
            () => File.Copy(file, Path.Combine(Folder(Root, version), name), overwrite: true));
    }

    /// <summary>The signed list of a version, read with the keys this tool knows.</summary>
    public ProductList ListOf(string version) => Read(version).List;

    /// <summary>The same with the hash of its content.</summary>
    public ReadList Read(string version) => ListIn(ProductFolder.ListOf(Folder(Root, version), ledger.Keys()));

    /// <summary>The signed list as it was released.</summary>
    public string SignedListOf(string version) => File.ReadAllText(Path.Combine(Folder(Root, version), ProductListFile.Signed));

    /// <summary>Where a file of a program lies; one that is missing or changed is refused.</summary>
    public string PathOf(ListFile file) => InFiles(Root, file.Sha256) is var path && IsRight(path, file.Sha256)
        ? path : throw new InvalidOperationException($"{file.Path} is missing or changed in the library: check the library.");

    /// <summary>The modules of a version with their own versions, as a deployment names them; empty for a version the library does not have.</summary>
    public string ModulesOf(string version) => ledger.Version(version) is null
        ? "" : string.Join(", ", ListOf(version).Parts.Where(p => p.Kind == ListPart.Module).Select(p => $"{p.Name} {p.Version}"));

    /// <summary>A file of a version beside its program; null when the version has none with this name.</summary>
    public string? FileOf(string version, string path)
        => ledger.Artifacts(version).Any(a => a.Path == path) ? Path.Combine(Folder(Root, version), path) : null;

    /// <summary>Reads every file of every version again. What is missing, changed or not signed by a known key is named; empty when all is right.</summary>
    public IReadOnlyList<string> Check() => Check(Root);

    /// <summary>Brings a second copy up to date, with the ledger but without any key, and checks it as the library itself is checked.</summary>
    public IReadOnlyList<string> CopyTo(string folder)
    {
        var copy = Path.GetFullPath(folder);
        if ((copy + Path.DirectorySeparatorChar).StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The second copy needs a folder of its own, best on another disk.");
        foreach (var file in Directory.Exists(Root) ? Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories) : [])
        {
            var target = Path.Combine(copy, Path.GetRelativePath(Root, file));
            if (File.Exists(target) && new FileInfo(target).Length == new FileInfo(file).Length) continue;
            CopyFile(file, target);
        }
        Directory.CreateDirectory(copy);
        ledger.CopyTo(Path.Combine(copy, "ledger.sqlite"));
        return Check(copy);
    }

    /// <summary>Writes a version into an empty folder, byte by byte as the release made it and signed.</summary>
    public void TakeOut(string version, string folder)
    {
        if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
            throw new InvalidOperationException($"{folder} is not empty.");
        var list = ListOf(version);
        var program = Path.Combine(folder, Program);
        foreach (var file in list.Files) CopyFile(InFiles(Root, file.Sha256), Path.Combine(program, file.Path));
        CopyFile(Path.Combine(Folder(Root, version), ProductListFile.Signed), Path.Combine(program, ProductListFile.Signed));
        var beside = ledger.Artifacts(version);
        foreach (var artifact in beside) CopyFile(Path.Combine(Folder(Root, version), artifact.Path), Path.Combine(folder, artifact.Path));
        if (ProductFolder.Check(program, list).Count > 0 || beside.Any(a => !IsRight(Path.Combine(folder, a.Path), a.Sha256)))
            throw new InvalidOperationException($"{folder} is not version {version}: check the library.");
    }

    private void RefuseWrong(ProductList list)
    {
        if (list.Kind != PackageKind.Version) throw new InvalidOperationException("This is a package, not a version: the library holds versions.");
        if (list.Tag is null) throw new InvalidOperationException($"Version {list.Product} has no tag: it is a trial, and only a release goes into the library.");
        if (ledger.Version(list.Product) is not null)
            throw new InvalidOperationException($"Version {list.Product} is in the library already; it is never changed.");
    }

    private static ReadList ListIn(LicenseResult<ReadList> read)
        => read.Ok ? read.Value! : throw new InvalidOperationException($"The list is not right: {read.Failure} {read.Detail}");

    private static IEnumerable<Artifact> Beside(string release, string version)
    {
        var symbols = Path.Combine(release, Symbols);
        if (Directory.Exists(symbols))
            foreach (var file in Directory.EnumerateFiles(symbols, "*", SearchOption.AllDirectories))
                yield return ArtifactOf(version, file, Path.GetRelativePath(release, file).Replace('\\', '/'), "symbols");
        foreach (var (name, type) in new[] { (Notes, "changes"), (SetupOf(version), "installer") })
            if (Path.Combine(release, name) is var file && File.Exists(file))
                yield return ArtifactOf(version, file, name, type);
    }

    private static Artifact ArtifactOf(string version, string file, string path, string type)
        => new(version, path, type, new FileInfo(file).Length, ProductFolder.HashOf(file));

    /// <summary>The folder of a version, built beside its place so that it is there whole or not at all.</summary>
    private void Place(string release, string version, IReadOnlyList<Artifact> artifacts)
    {
        var half = Folder(Root, version) + ".half";
        if (Directory.Exists(half)) Directory.Delete(half, recursive: true);
        CopyFile(Path.Combine(release, Program, ProductListFile.Signed), Path.Combine(half, ProductListFile.Signed));
        foreach (var artifact in artifacts) CopyFile(Path.Combine(release, artifact.Path), Path.Combine(half, artifact.Path));
        Directory.Move(half, Folder(Root, version));
    }

    private void Keep(string source, string sha256)
    {
        var target = InFiles(Root, sha256);
        if (File.Exists(target)) return;
        CopyFile(source, target + ".half");
        File.Move(target + ".half", target);
    }

    private IReadOnlyList<string> Check(string root)
    {
        var wrong = new List<string>();
        var files = new Dictionary<string, bool>();   // a file of several versions is read once
        foreach (var version in ledger.Versions())
        {
            var folder = Folder(root, version.Version);
            var read = ProductFolder.ListOf(folder, ledger.Keys());
            if (!read.Ok || read.Value!.Hash != version.ListHash) wrong.Add($"{version.Version}: {ProductListFile.Signed}");
            else
                foreach (var file in read.Value.List.Files)
                {
                    if (!files.TryGetValue(file.Sha256, out var right)) files[file.Sha256] = right = IsRight(InFiles(root, file.Sha256), file.Sha256);
                    if (!right) wrong.Add($"{version.Version}: {file.Path}");
                }
            wrong.AddRange(ledger.Artifacts(version.Version).Where(a => !IsRight(Path.Combine(folder, a.Path), a.Sha256))
                .Select(a => $"{version.Version}: {a.Path}"));
        }
        return wrong;
    }

    private static bool IsRight(string file, string sha256) => File.Exists(file) && ProductFolder.HashOf(file) == sha256;

    private static string Folder(string root, string version) => Path.Combine(root, "versions", version);

    private static string InFiles(string root, string sha256) => Path.Combine(root, "files", sha256);

    private static void CopyFile(string from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Copy(from, to, overwrite: true);
    }
}
