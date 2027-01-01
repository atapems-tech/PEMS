using System.Globalization;
using Microsoft.Data.Sqlite;
using PEMS.Licensing.Crypto;

namespace PemsVendorTool.Core;

/// <summary>A version of the library. What is in it says its signed list.</summary>
public sealed record LibraryVersion(string Version, string Tag, string? Commit, DateOnly? BuildDate, string ListHash, string SignedBy,
    DateTimeOffset TakenInUtc);

/// <summary>A file that belongs to a version beside its program: the notes, a symbol file, the installer.</summary>
public sealed record Artifact(string Version, string Path, string Type, long Size, string Sha256);

/// <summary>The tables of the versions in the ledger file (<see cref="Ledger"/>): entries are added with their audit entry and never changed.</summary>
public sealed class VersionLedger
{
    private readonly Ledger _ledger;

    public VersionLedger(Ledger ledger)
    {
        _ledger = ledger;
        using var c = ledger.Open();
        Ledger.Exec(c, null, """
            CREATE TABLE IF NOT EXISTS versions(version TEXT PRIMARY KEY, tag TEXT NOT NULL, commit_id TEXT, build_date TEXT, list_hash TEXT NOT NULL,
                signed_by TEXT NOT NULL, taken_in_utc TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS artifacts(version TEXT NOT NULL, path TEXT NOT NULL, type TEXT NOT NULL, size INTEGER NOT NULL, sha256 TEXT NOT NULL,
                PRIMARY KEY(version, path));
            CREATE TABLE IF NOT EXISTS update_keys(key_id TEXT PRIMARY KEY, public_key TEXT NOT NULL, created_utc TEXT NOT NULL);
            """);
    }

    /// <summary>The public halves of the update keys this tool made or signed with.</summary>
    public UpdateKeys Keys() => new(Read("SELECT key_id,public_key FROM update_keys ORDER BY created_utc", r => new TrustedKey(r.GetString(0), r.GetString(1))));

    /// <summary>Keeps the public half of an update key, once.</summary>
    public void Know(string keyId, string publicKey, string operatorName, DateTimeOffset now)
    {
        var known = Keys().Keys.FirstOrDefault(k => k.KeyId == keyId);
        if (known?.PublicKey == publicKey) return;
        if (known is not null) throw new InvalidOperationException($"Another update key has the name {keyId} already.");
        _ledger.Record(operatorName, "update_key", keyId, "public=" + publicKey, now, (c, t) => Ledger.Exec(c, t,
            "INSERT INTO update_keys(key_id,public_key,created_utc) VALUES($k,$p,$u)", ("$k", keyId), ("$p", publicKey), ("$u", Ledger.Iso(now))));
    }

    public IReadOnlyList<LibraryVersion> Versions()
        => Read("SELECT version,tag,commit_id,build_date,list_hash,signed_by,taken_in_utc FROM versions ORDER BY taken_in_utc DESC", r => new LibraryVersion(
            r.GetString(0), r.GetString(1), Text(r, 2), Text(r, 3) is { } day ? DateOnly.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture) : null,
            r.GetString(4), r.GetString(5), Ledger.Parse(r.GetString(6))));

    public LibraryVersion? Version(string version) => Versions().FirstOrDefault(v => v.Version == version);

    public IReadOnlyList<Artifact> Artifacts(string version)
        => Read("SELECT version,path,type,size,sha256 FROM artifacts WHERE version=$v ORDER BY path",
            r => new Artifact(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetString(4)), ("$v", version));

    /// <summary>Enters a version and its files; <paramref name="place"/> puts the files where they stay, and nothing is entered when it fails.</summary>
    public void Add(LibraryVersion version, IReadOnlyList<Artifact> artifacts, string operatorName, Action place)
        => _ledger.Record(operatorName, "version_take_in", version.Version, $"list={version.ListHash};key={version.SignedBy}", version.TakenInUtc, (c, t) =>
        {
            Ledger.Exec(c, t, "INSERT INTO versions(version,tag,commit_id,build_date,list_hash,signed_by,taken_in_utc) VALUES($v,$t,$c,$d,$h,$k,$u)",
                ("$v", version.Version), ("$t", version.Tag), ("$c", version.Commit),
                ("$d", version.BuildDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                ("$h", version.ListHash), ("$k", version.SignedBy), ("$u", Ledger.Iso(version.TakenInUtc)));
            foreach (var artifact in artifacts) Insert(c, t, artifact);
            place();
        });

    /// <summary>Enters one more file of a version, for example its installer.</summary>
    public void Add(Artifact artifact, string operatorName, DateTimeOffset now, Action place)
        => _ledger.Record(operatorName, "version_file", artifact.Version, $"file={artifact.Path};sha256={artifact.Sha256}", now, (c, t) =>
        {
            Insert(c, t, artifact);
            place();
        });

    /// <summary>A whole copy of the ledger file, also while the tool runs.</summary>
    public void CopyTo(string file)
    {
        using var from = _ledger.Open();
        using var to = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString());
        to.Open();
        from.BackupDatabase(to);
    }

    private static void Insert(SqliteConnection c, SqliteTransaction t, Artifact a)
        => Ledger.Exec(c, t, "INSERT INTO artifacts(version,path,type,size,sha256) VALUES($v,$p,$t,$s,$h)",
            ("$v", a.Version), ("$p", a.Path), ("$t", a.Type), ("$s", a.Size), ("$h", a.Sha256));

    private List<T> Read<T>(string sql, Func<SqliteDataReader, T> row, params (string, object?)[] args)
    {
        using var c = _ledger.Open();
        using var cmd = Ledger.Cmd(c, null, sql, args);
        using var r = cmd.ExecuteReader();
        var rows = new List<T>();
        while (r.Read()) rows.Add(row(r));
        return rows;
    }

    private static string? Text(SqliteDataReader r, int at) => r.IsDBNull(at) ? null : r.GetString(at);
}
