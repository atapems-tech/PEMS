using System.IO.Compression;
using System.Security.Cryptography;

namespace PEMS.Persistence.Recovery;

/// <summary>The folders of the data as one zip file, each below its name, and the way back into the folders.</summary>
/// <param name="privateFile">how a file is made that others may not read: the zip itself and the files of <see cref="Secrets"/>.</param>
public sealed class DataArchive(IReadOnlyDictionary<string, string> folders, Func<string, Stream> privateFile)
{
    public const string Secrets = "secrets";
    /// <summary>In the backup to be read, but never put back: the log of today tells about the restore.</summary>
    public const string Logs = "logs";

    /// <summary>The bytes of all files now.</summary>
    public long Size() => folders.Values.Where(Directory.Exists).Sum(f => new DirectoryInfo(f).EnumerateFiles("*", SearchOption.AllDirectories).Sum(x => x.Length));

    /// <summary>Writes the zip; its SHA-256 as it was written, and the bytes of the files in it. A file somebody deletes meanwhile is left out.</summary>
    public async Task<(string Hash, long Unpacked)> WriteAsync(string zip, CancellationToken ct)
    {
        using var sha = SHA256.Create();
        long unpacked = 0;
        await using (var file = privateFile(zip))
        await using (var hashed = new CryptoStream(file, sha, CryptoStreamMode.Write))
        using (var archive = new ZipArchive(hashed, ZipArchiveMode.Create))
            foreach (var (name, folder) in folders)
            {
                archive.CreateEntry(name + "/");   // also an empty folder is known to the way back
                if (!Directory.Exists(folder)) continue;
                foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)) unpacked += await AddAsync(archive, name, folder, path, ct);
            }
        return (Convert.ToHexString(sha.Hash!), unpacked);
    }

    /// <summary>The folders hold what the zip holds, and nothing else. A folder the zip does not know stays as it is.</summary>
    public async Task ReadAsync(string zip, CancellationToken ct)
    {
        await using var archive = await ZipFile.OpenReadAsync(zip, ct);
        foreach (var (name, folder) in folders.Where(f => f.Key != Logs))
        {
            var entries = archive.Entries.Where(e => e.FullName.StartsWith(name + "/", StringComparison.Ordinal)).ToList();
            if (entries.Count == 0) continue;
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            Directory.CreateDirectory(root);
            var kept = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            foreach (var entry in entries.Where(e => e.Name.Length > 0))
            {
                var path = Path.GetFullPath(Path.Combine(root, entry.FullName[(name.Length + 1)..]));
                if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                    throw new InvalidDataException($"The backup names a file outside its folder: {entry.FullName}");
                await PutAsync(entry, path, name == Secrets, ct);
                kept.Add(path);
            }
            foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Where(p => !kept.Contains(p)).ToList())
                File.Delete(path);
        }
    }

    public static async Task<string> HashAsync(string path, CancellationToken ct)
    {
        await using var file = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(file, ct));
    }

    private static async Task<long> AddAsync(ZipArchive archive, string name, string folder, string path, CancellationToken ct)
    {
        try
        {
            // the log is written to while it is read
            await using var from = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var entry = archive.CreateEntry($"{name}/{Path.GetRelativePath(folder, path).Replace('\\', '/')}", CompressionLevel.Fastest);
            entry.LastWriteTime = File.GetLastWriteTime(path) is { Year: >= 1980 and < 2108 } time ? time : new DateTime(1980, 1, 1);
            await using var to = await entry.OpenAsync(ct);
            await from.CopyToAsync(to, ct);
            return from.Length;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return 0; }   // deleted since it was listed: no part of this moment
    }

    /// <summary>Written beside its place and then moved there, so a cut never leaves half a file.</summary>
    private async Task PutAsync(ZipArchiveEntry entry, string path, bool isPrivate, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var made = path + ".new";
        File.Delete(made);
        await using (var to = isPrivate ? privateFile(made) : File.Create(made))
        await using (var from = await entry.OpenAsync(ct))
            await from.CopyToAsync(to, ct);
        File.SetLastWriteTime(made, entry.LastWriteTime.DateTime);
        File.Move(made, path, overwrite: true);
    }
}
