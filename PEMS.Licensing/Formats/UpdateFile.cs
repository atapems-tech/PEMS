using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using PEMS.Licensing.Crypto;

namespace PEMS.Licensing.Formats;

public enum UpdateProblem { NotAFile, List, NotAnUpdate, OtherOrigin, FileMissing, FileChanged, NotListed, UserData }

/// <summary>Why an update file is not taken. <paramref name="Detail"/> names the file, the version or the fault of the list.</summary>
public sealed record UpdateRefusal(UpdateProblem Problem, string? Detail = null);

/// <summary>The one file of an update, <c>pems-&lt;from&gt;-&lt;to&gt;.pemsupdate</c> (plan/adr/0018): a zip with the signed list of the target, which names where it
/// comes from, and below <c>files/</c> the signed list as the target was released and each file that is new or changed. The vendor tool writes it; the program
/// and the updater check it, each for itself, and the updater makes the new program folder of it.</summary>
public static class UpdateFile
{
    public const string Extension = ".pemsupdate";
    private const string ReleasedList = ProductListFile.FilesFolder + ProductListFile.Signed;
    private static readonly DateTimeOffset NoTime = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);   // the earliest a zip knows: the same choice gives the same bytes

    public static string NameOf(string from, string to) => $"pems-{from}-{to}{Extension}";

    /// <summary>What the list of the update says: all files of the target, and where it comes from.</summary>
    public static ProductList ListOf(ReadList from, ProductList to, bool free = false, IReadOnlyList<ConflictDecision>? decisions = null)
        => to with { Kind = PackageKind.Update, From = new ListOrigin(from.List.Product, from.Hash), Free = free ? true : null, Decisions = decisions is { Count: > 0 } ? decisions : null };

    /// <param name="list">The signed list of the update.</param>
    /// <param name="released">The signed list of the target, as it was released.</param>
    /// <param name="files">The new and changed files, each with the place it is read from.</param>
    public static void Write(Stream output, string list, string released, IEnumerable<(ListFile File, string Source)> files)
    {
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        void Add(string name, Stream from)
        {
            var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
            entry.LastWriteTime = NoTime;
            using var to = entry.Open();
            from.CopyTo(to);
        }
        foreach (var (name, text) in new[] { (ProductListFile.Signed, list), (ReleasedList, released) })
            Add(name, new MemoryStream(Encoding.UTF8.GetBytes(text)));
        foreach (var (file, source) in files.OrderBy(f => f.File.Path, StringComparer.Ordinal))
        {
            using var from = File.OpenRead(source);
            Add(ProductListFile.FilesFolder + file.Path, from);
        }
    }

    /// <summary>The list of an update file, signed by a key that may sign updates. It is the quick look: <see cref="Check"/> reads the files.</summary>
    public static (ReadList? List, UpdateRefusal? Refusal) Read(string path, TrustedKeySet keys) => InZip(path, zip => Read(zip, keys));

    /// <summary>Reads the whole file: it belongs to the version in <paramref name="installed"/>, with the files there it gives every file of its list, no other
    /// one, and it brings nothing of the users (<see cref="ShippedContent"/>). Everything that is wrong, each file once; empty when it is right.</summary>
    public static IReadOnlyList<UpdateRefusal> Check(string path, string installed, TrustedKeySet keys)
    {
        IReadOnlyList<UpdateRefusal> found = [];
        var refusal = InZip(path, zip =>
        {
            var (update, wrong) = Read(zip, keys);
            if (wrong is null) found = Wrongs(zip, update!.List, installed, keys).ToList();
            return (update, wrong);
        }).Refusal;
        return refusal is null ? found : [refusal];
    }

    private static IEnumerable<UpdateRefusal> Wrongs(ZipArchive zip, ProductList list, string installed, TrustedKeySet keys)
    {
        if (ProductFolder.ListOf(installed, keys) is not { Ok: true, Value: { } from } || from.List.Product != list.From!.Product || from.Hash != list.From.ListSha256)
        {
            yield return new(UpdateProblem.OtherOrigin, list.From!.Product);
            yield break;   // the files of another version say nothing
        }
        if (TextOf(zip, ReleasedList) is not { } text || ProductListFile.ReadSigned(text, keys) is not { Ok: true, Value.List: { Kind: PackageKind.Version } released }
            || released.Product != list.Product || !released.Files.SequenceEqual(list.Files)) yield return new(UpdateProblem.List, ReleasedList);

        var known = list.Files.Select(f => ProductListFile.FilesFolder + f.Path).Append(ProductListFile.Signed).Append(ReleasedList).ToHashSet(StringComparer.Ordinal);
        foreach (var extra in zip.Entries.Select(e => e.FullName).Where(n => !known.Remove(n))) yield return new(UpdateProblem.NotListed, extra);   // also a name that is there twice
        foreach (var wrong in list.Files.Select(f => Wrong(zip, f, installed)).OfType<UpdateRefusal>()) yield return wrong;

        byte[]? Installed(string file) => Path.Combine(installed, file) is var at && File.Exists(at) ? File.ReadAllBytes(at) : null;
        var brought = list.Files.Where(f => zip.GetEntry(ProductListFile.FilesFolder + f.Path) is not null).ToDictionary(f => f.Path, f => f.Size);
        foreach (var foreign in ShippedContent.Foreign(brought.Keys, p => brought.TryGetValue(p, out var size) ? BytesOf(zip, ProductListFile.FilesFolder + p, size) : Installed(p), Installed))
            yield return new(UpdateProblem.UserData, foreign);
    }

    /// <summary>Makes the program folder of the target beside the old one: what the file brings, the rest copied from <paramref name="installed"/>. A folder that
    /// is not exactly what the list says is refused.</summary>
    public static UpdateRefusal? Unpack(string path, string installed, string folder, TrustedKeySet keys) => InZip(path, zip =>
    {
        var (update, refusal) = Read(zip, keys);
        if (refusal is not null) return (update, refusal);
        foreach (var file in update!.List.Files.Append(new ListFile(ProductListFile.Signed, FileFormats.MaxListBytes, "")))
        {
            var target = Path.Combine(folder, file.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (zip.GetEntry(ProductListFile.FilesFolder + file.Path) is { } entry)
            {
                using var from = entry.Open();
                using var to = File.Create(target);
                if (!Copy(from, to, file.Size)) return (update, new(UpdateProblem.FileChanged, file.Path));
            }
            else if (Path.Combine(installed, file.Path) is var old && File.Exists(old)) File.Copy(old, target, overwrite: true);
            else return (update, new(UpdateProblem.FileMissing, file.Path));
        }
        return (update, ProductFolder.Check(folder, update.List) is [var wrong, ..] ? new(wrong.Problem switch
        {
            FileProblem.Missing => UpdateProblem.FileMissing, FileProblem.Changed => UpdateProblem.FileChanged, _ => UpdateProblem.NotListed,
        }, wrong.Path) : null);
    }).Refusal;

    private static (ReadList? List, UpdateRefusal? Refusal) InZip(string path, Func<ZipArchive, (ReadList?, UpdateRefusal?)> read)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            return read(zip);
        }
        catch (InvalidDataException e) { return (null, new(UpdateProblem.NotAFile, e.Message)); }
    }

    private static (ReadList? List, UpdateRefusal? Refusal) Read(ZipArchive zip, TrustedKeySet keys)
    {
        var read = ProductListFile.ReadSigned(TextOf(zip, ProductListFile.Signed), keys);
        if (!read.Ok) return (null, new(UpdateProblem.List, $"{read.Failure} {read.Detail}".Trim()));
        return read.Value!.List is { Kind: PackageKind.Update, From: { ListSha256: not null } from } list && VersionOrder.Compare(list.Product, from.Product) > 0
            ? (read.Value, null) : (read.Value, new(UpdateProblem.NotAnUpdate));
    }

    private static UpdateRefusal? Wrong(ZipArchive zip, ListFile file, string installed)
    {
        if (zip.GetEntry(ProductListFile.FilesFolder + file.Path) is { } entry)
        {
            using var from = entry.Open();
            using var hash = SHA256.Create();
            using var into = new CryptoStream(Stream.Null, hash, CryptoStreamMode.Write);
            if (entry.Length != file.Size || !Copy(from, into, file.Size)) return new(UpdateProblem.FileChanged, file.Path);
            into.FlushFinalBlock();
            return Convert.ToHexString(hash.Hash!).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase) ? null : new(UpdateProblem.FileChanged, file.Path);
        }
        var old = Path.Combine(installed, file.Path);
        return File.Exists(old) && ProductFolder.HashOf(old) == file.Sha256 ? null : new(UpdateProblem.FileMissing, file.Path);
    }

    private static string? TextOf(ZipArchive zip, string name) => BytesOf(zip, name, FileFormats.MaxListBytes) is { } bytes ? Encoding.UTF8.GetString(bytes) : null;

    private static byte[]? BytesOf(ZipArchive zip, string name, long most)
    {
        if (zip.GetEntry(name) is not { } entry) return null;
        using var from = entry.Open();
        using var to = new MemoryStream();
        return Copy(from, to, most) ? to.ToArray() : null;
    }

    /// <summary>False when there is more than <paramref name="most"/>: the size a zip tells is not believed.</summary>
    private static bool Copy(Stream from, Stream to, long most)
    {
        var buffer = new byte[81920];
        for (int read; (read = from.Read(buffer)) > 0; most -= read)
        {
            if (read > most) return false;
            to.Write(buffer, 0, read);
        }
        return true;
    }
}
