using System.Security.Cryptography;
using PEMS.Licensing.Crypto;

namespace PEMS.Licensing.Formats;

public enum FileProblem { Missing, Changed, NotListed }

/// <summary>A program folder and its list: the same check for a version in the library, a folder an update unpacked and the running program.</summary>
public static class ProductFolder
{
    /// <summary>The signed list that lies in the folder.</summary>
    public static LicenseResult<ReadList> ListOf(string folder, TrustedKeySet keys)
    {
        var path = Path.Combine(folder, ProductListFile.Signed);
        return ProductListFile.ReadSigned(File.Exists(path) ? File.ReadAllText(path) : null, keys);
    }

    /// <summary>Every file that is missing, changed or not listed; empty when the folder is exactly what the list says.</summary>
    public static IReadOnlyList<(string Path, FileProblem Problem)> Check(string folder, ProductList list)
    {
        var found = new List<(string, FileProblem)>();
        foreach (var file in list.Files)
        {
            var at = new FileInfo(Path.Combine(folder, file.Path));
            if (!at.Exists) found.Add((file.Path, FileProblem.Missing));
            else if (at.Length != file.Size || HashOf(at.FullName) != file.Sha256) found.Add((file.Path, FileProblem.Changed));
        }
        var listed = list.Files.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        listed.UnionWith([ProductListFile.Signed, ProductListFile.Unsigned]);
        found.AddRange(Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(folder, f).Replace('\\', '/'))
            .Where(path => !listed.Contains(path)).Select(path => (path, FileProblem.NotListed)));
        return found;
    }

    public static string HashOf(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }
}

/// <summary>What is different between two versions. New and changed files and parts are those of the later version, gone ones those of the earlier.</summary>
public sealed record ListDifference(IReadOnlyList<ListFile> NewFiles, IReadOnlyList<ListFile> ChangedFiles, IReadOnlyList<ListFile> GoneFiles,
    IReadOnlyList<ListPart> NewParts, IReadOnlyList<ListPart> ChangedParts, IReadOnlyList<ListPart> GoneParts, IReadOnlyList<string> NewMigrations)
{
    public static ListDifference Between(ProductList from, ProductList to)
    {
        var (newFiles, changedFiles, goneFiles) = Compare(from.Files, to.Files, f => f.Path, (a, b) => a.Sha256 == b.Sha256 && a.Size == b.Size);
        var (newParts, changedParts, goneParts) = Compare(from.Parts, to.Parts, p => (p.Kind, p.Name), (a, b) => a.Version == b.Version);
        return new(newFiles, changedFiles, goneFiles, newParts, changedParts, goneParts, to.Migrations.Except(from.Migrations).ToList());
    }

    private static (IReadOnlyList<T> New, IReadOnlyList<T> Changed, IReadOnlyList<T> Gone) Compare<T, TKey>(IReadOnlyList<T> from, IReadOnlyList<T> to,
        Func<T, TKey> key, Func<T, T, bool> same) where TKey : notnull
    {
        var before = from.ToDictionary(key);
        var after = to.Select(key).ToHashSet();
        return (to.Where(t => !before.ContainsKey(key(t))).ToList(),
            to.Where(t => before.TryGetValue(key(t), out var old) && !same(old, t)).ToList(),
            from.Where(f => !after.Contains(key(f))).ToList());
    }
}
