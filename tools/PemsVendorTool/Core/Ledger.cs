using System.Globalization;
using Microsoft.Data.Sqlite;
using PEMS.Licensing.Formats;
using PEMS.Licensing.Seal;

namespace PemsVendorTool.Core;

public sealed record CustomerRow(string CustomerRef, string Name, string? Note);

/// <summary>An issued licence. <see cref="Test"/>: for a test installation of the client, which is no transfer.</summary>
public sealed record LedgerRow(
    long IssueSeq, string LicenceId, string CustomerRef, string InstallId, string FpHash, string SigningKeyId, string Edition,
    string Modules, string Type, DateTimeOffset NotBefore, DateTimeOffset? NotAfter, DateTimeOffset? UpdatesUntil, string Status,
    DateTimeOffset IssuedUtc, string RequestNonce, string RequestType, int TransferCount, long MaxCounter, string AuditHeadSeen,
    string? Note, bool Imported, bool Test = false);

/// <summary>An entry of the audit log. <see cref="Detail"/> is the text behind <see cref="DataHash"/>; entries of an earlier tool have none.</summary>
public sealed record AuditRow(long Seq, DateTimeOffset Utc, string Operator, string Action, string Subject, string DataHash, string PrevHash, string EntryHash,
    string? Detail);

public sealed record Witness(long MaxCounter, string AuditHead, string CustomerRef);

/// <summary>
/// The issued-licence ledger, nonce register and hash-chained audit log in one SQLite file (design 9.4, plan #106/#341).
/// Every mutating method takes the transaction of the caller, so an issue, its ledger row, the nonce and its audit entry commit or fail together.
/// </summary>
public sealed class Ledger
{
    private readonly string _connectionString;

    public Ledger(string databasePath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(databasePath))!);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString();
        using var c = Open();
        Exec(c, null, """
            CREATE TABLE IF NOT EXISTS customers(customer_ref TEXT PRIMARY KEY, name TEXT NOT NULL, note TEXT, created_utc TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS licences(
                issue_seq INTEGER PRIMARY KEY, licence_id TEXT NOT NULL UNIQUE, customer_ref TEXT NOT NULL, install_id TEXT NOT NULL,
                fp_hash TEXT NOT NULL, signing_key_id TEXT NOT NULL, edition TEXT NOT NULL, modules TEXT NOT NULL, type TEXT NOT NULL,
                not_before TEXT NOT NULL, not_after TEXT, updates_until TEXT, status TEXT NOT NULL, issued_utc TEXT NOT NULL,
                request_nonce TEXT NOT NULL, request_type TEXT NOT NULL, transfer_count INTEGER NOT NULL, max_counter INTEGER NOT NULL,
                audit_head_seen TEXT NOT NULL, note TEXT, licence_text TEXT NOT NULL, imported INTEGER NOT NULL DEFAULT 0,
                test INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS nonces(nonce TEXT PRIMARY KEY, install_id TEXT NOT NULL, request_type TEXT NOT NULL, seen_utc TEXT NOT NULL,
                counter INTEGER NOT NULL, audit_head TEXT NOT NULL, customer_ref TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS audit(seq INTEGER PRIMARY KEY, utc TEXT NOT NULL, operator TEXT NOT NULL, action TEXT NOT NULL,
                subject TEXT NOT NULL, data_hash TEXT NOT NULL, prev_hash TEXT NOT NULL, entry_hash TEXT NOT NULL, detail TEXT);
            """);
        foreach (var (table, column, type) in new[] { ("audit", "detail", "TEXT"), ("licences", "test", "INTEGER NOT NULL DEFAULT 0") })
            if (Read($"SELECT 1 FROM pragma_table_info('{table}') WHERE name='{column}'", r => r.GetInt32(0)).Count == 0)
                Exec(c, null, $"ALTER TABLE {table} ADD COLUMN {column} {type}");   // a ledger of an earlier tool
    }

    public SqliteConnection Open()
    {
        var c = new SqliteConnection(_connectionString);
        c.Open();
        return c;
    }

    /// <summary>A change and its audit entry, both or neither.</summary>
    public void Record(string op, string action, string subject, string data, DateTimeOffset now, Action<SqliteConnection, SqliteTransaction>? change = null)
    {
        using var c = Open();
        using var t = c.BeginTransaction();
        change?.Invoke(c, t);
        Audit(c, t, op, action, subject, data, now);
        t.Commit();
    }

    // ---- customers
    public void AddCustomer(SqliteConnection c, SqliteTransaction? t, CustomerRow row, DateTimeOffset now)
        => Exec(c, t, "INSERT INTO customers(customer_ref,name,note,created_utc) VALUES($r,$n,$o,$u)",
            ("$r", row.CustomerRef), ("$n", row.Name), ("$o", row.Note), ("$u", Iso(now)));

    public CustomerRow? GetCustomer(string customerRef)
        => Customers().FirstOrDefault(c => c.CustomerRef == customerRef);

    public IReadOnlyList<CustomerRow> Customers()
        => Read("SELECT customer_ref,name,note FROM customers ORDER BY customer_ref", r => new CustomerRow(r.GetString(0), r.GetString(1), Text(r, 2)));

    /// <summary>The client of this name; a new one is registered with the next free number and an audit entry.</summary>
    public CustomerRow ClientNamed(string name, string op, DateTimeOffset now)
    {
        var known = Customers();
        if (known.FirstOrDefault(c => string.Equals(c.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)) is { } same) return same;
        var reference = Enumerable.Range(1, known.Count + 1).Select(n => $"CUST-{n:0000}").First(r => known.All(c => c.CustomerRef != r));
        return Register(new CustomerRow(reference, name.Trim(), null), op, now);
    }

    public CustomerRow Register(CustomerRow row, string op, DateTimeOffset now)
    {
        Record(op, "customer_add", row.CustomerRef, "name=" + row.Name, now, (c, t) => AddCustomer(c, t, row, now));
        return row;
    }

    // ---- nonces and witness
    public void RegisterNonce(SqliteConnection c, SqliteTransaction t, string nonce, string installId, string requestType, DateTimeOffset now, long counter, string head, string customerRef)
        => Exec(c, t, "INSERT OR REPLACE INTO nonces(nonce,install_id,request_type,seen_utc,counter,audit_head,customer_ref) VALUES($n,$i,$q,$u,$c,$h,$r)",
            ("$n", nonce), ("$i", installId), ("$q", requestType), ("$u", Iso(now)), ("$c", counter), ("$h", head), ("$r", customerRef));

    /// <summary>Highest counter the vendor has seen for an Install ID (the vendor-side restore witness, design 4.4).</summary>
    public Witness? WitnessFor(string installId)
    {
        using var c = Open();
        using var cmd = Cmd(c, null, "SELECT counter,audit_head,customer_ref FROM nonces WHERE install_id=$i ORDER BY counter DESC LIMIT 1", ("$i", installId));
        using var r = cmd.ExecuteReader();
        return r.Read() ? new Witness(r.GetInt64(0), r.GetString(1), r.GetString(2)) : null;
    }

    // ---- licences
    public long NextIssueSeq(SqliteConnection c, SqliteTransaction t)
    {
        using var cmd = Cmd(c, t, "SELECT COALESCE(MAX(issue_seq),0)+1 FROM licences");
        return (long)cmd.ExecuteScalar()!;
    }

    public void InsertLicence(SqliteConnection c, SqliteTransaction t, LedgerRow row, string licenceText)
        => Exec(c, t, """
            INSERT INTO licences(issue_seq,licence_id,customer_ref,install_id,fp_hash,signing_key_id,edition,modules,type,not_before,not_after,updates_until,status,
                issued_utc,request_nonce,request_type,transfer_count,max_counter,audit_head_seen,note,licence_text,imported,test)
            VALUES($s,$id,$c,$i,$f,$k,$e,$m,$ty,$nb,$na,$uu,$st,$iu,$rn,$rt,$tc,$mc,$ah,$no,$lt,$im,$te)
            """,
            ("$s", row.IssueSeq), ("$id", row.LicenceId), ("$c", row.CustomerRef), ("$i", row.InstallId), ("$f", row.FpHash), ("$k", row.SigningKeyId),
            ("$e", row.Edition), ("$m", row.Modules), ("$ty", row.Type), ("$nb", Iso(row.NotBefore)), ("$na", row.NotAfter is null ? null : Iso(row.NotAfter.Value)),
            ("$uu", row.UpdatesUntil is null ? null : Iso(row.UpdatesUntil.Value)), ("$st", row.Status), ("$iu", Iso(row.IssuedUtc)),
            ("$rn", row.RequestNonce), ("$rt", row.RequestType), ("$tc", row.TransferCount), ("$mc", row.MaxCounter), ("$ah", row.AuditHeadSeen),
            ("$no", row.Note), ("$lt", licenceText), ("$im", row.Imported ? 1 : 0), ("$te", row.Test ? 1 : 0));

    public void SetStatus(SqliteConnection c, SqliteTransaction t, string licenceId, string status)
        => Exec(c, t, "UPDATE licences SET status=$s WHERE licence_id=$id", ("$s", status), ("$id", licenceId));

    public void SetCustomerAndNote(SqliteConnection c, SqliteTransaction t, string licenceId, string customerRef, string? note)
        => Exec(c, t, "UPDATE licences SET customer_ref=$c, note=$n WHERE licence_id=$id", ("$c", customerRef), ("$n", note), ("$id", licenceId));

    public LedgerRow? GetLicence(string licenceId) => Query("WHERE licence_id=$id", ("$id", licenceId)).FirstOrDefault();

    /// <summary>The licence a request was answered with; a licence that was withdrawn is no answer.</summary>
    public LedgerRow? AnswerTo(string nonce) => Query("WHERE request_nonce=$n AND status<>'revoked'", ("$n", nonce)).LastOrDefault();

    public string? GetLicenceText(string licenceId)
    {
        using var c = Open();
        using var cmd = Cmd(c, null, "SELECT licence_text FROM licences WHERE licence_id=$id", ("$id", licenceId));
        return cmd.ExecuteScalar() as string;
    }

    public IReadOnlyList<LedgerRow> Licences(string? customerRef = null)
        => customerRef is null ? Query("") : Query("WHERE customer_ref=$c", ("$c", customerRef));

    /// <summary>The last licence of the installation a request comes from, or the one it follows.</summary>
    public LedgerRow? LastOf(RequestPayload request)
        => Query("WHERE install_id=$i", ("$i", request.Install.InstallId)).LastOrDefault()
            ?? (request.PreviousLicenceId is { } id ? GetLicence(id) : null);

    /// <summary>Licences with the same fingerprint hash under another Install ID, or the same Install ID under another customer (clone flags, design 9.2).</summary>
    public IReadOnlyList<LedgerRow> CloneCandidates(string installId, string fpHash, string customerRef)
        => Query("WHERE (fp_hash=$f AND install_id<>$i) OR (install_id=$i AND customer_ref<>$c)", ("$f", fpHash), ("$i", installId), ("$c", customerRef));

    private List<LedgerRow> Query(string where, params (string, object?)[] args)
        => Read("""
            SELECT issue_seq,licence_id,customer_ref,install_id,fp_hash,signing_key_id,edition,modules,type,not_before,not_after,updates_until,status,
                issued_utc,request_nonce,request_type,transfer_count,max_counter,audit_head_seen,note,imported,test FROM licences
            """ + " " + where + " ORDER BY issue_seq",
            r => new LedgerRow(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6), r.GetString(7),
                r.GetString(8), Parse(r.GetString(9)), ParseOr(r, 10), ParseOr(r, 11), r.GetString(12), Parse(r.GetString(13)), r.GetString(14), r.GetString(15),
                r.GetInt32(16), r.GetInt64(17), r.GetString(18), Text(r, 19), r.GetInt32(20) == 1, r.GetInt32(21) == 1), args);

    // ---- audit chain
    public AuditRow Audit(SqliteConnection c, SqliteTransaction t, string op, string action, string subject, string data, DateTimeOffset now)
    {
        using var last = Cmd(c, t, $"SELECT {AuditColumns} FROM audit ORDER BY seq DESC LIMIT 1");
        AuditRow? prev = null;
        using (var r = last.ExecuteReader())
            if (r.Read()) prev = ReadAudit(r);
        var e = EventChain.Next(prev is null ? null : EntryOf(prev), now, action, data);
        Exec(c, t, $"INSERT INTO audit({AuditColumns}) VALUES($s,$u,$o,$a,$j,$d,$p,$h,$x)", ("$s", e.Seq), ("$u", Iso(now)), ("$o", op), ("$a", action),
            ("$j", subject), ("$d", e.DataHash), ("$p", e.PrevHash), ("$h", e.EntryHash), ("$x", data));
        return new AuditRow(e.Seq, now, op, action, subject, e.DataHash, e.PrevHash, e.EntryHash, data);
    }

    public IReadOnlyList<AuditRow> AuditLog()
        => Read($"SELECT {AuditColumns} FROM audit ORDER BY seq", ReadAudit);

    /// <summary>True when every entry chains to the previous one and no entry or its text was edited or removed from the middle.</summary>
    public bool VerifyAuditChain()
        => AuditLog() is var log && EventChain.IsValid(log.Select(EntryOf))
            && log.All(a => a.Detail is null || EventChain.Next(null, a.Utc, a.Action, a.Detail).DataHash == a.DataHash);

    private static LicenseEventEntry EntryOf(AuditRow a) => new(a.Seq, a.Utc, a.Action, a.DataHash, a.PrevHash, a.EntryHash);

    private const string AuditColumns = "seq,utc,operator,action,subject,data_hash,prev_hash,entry_hash,detail";

    public string? AuditHead() => AuditLog().LastOrDefault()?.EntryHash;

    private static AuditRow ReadAudit(SqliteDataReader r)
        => new(r.GetInt64(0), Parse(r.GetString(1)), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6), r.GetString(7), Text(r, 8));

    // ---- helpers
    internal List<T> Read<T>(string sql, Func<SqliteDataReader, T> row, params (string, object?)[] args)
    {
        using var c = Open();
        using var cmd = Cmd(c, null, sql, args);
        using var r = cmd.ExecuteReader();
        var rows = new List<T>();
        while (r.Read()) rows.Add(row(r));
        return rows;
    }

    internal static string? Text(SqliteDataReader r, int at) => r.IsDBNull(at) ? null : r.GetString(at);
    private static DateTimeOffset? ParseOr(SqliteDataReader r, int at) => Text(r, at) is { } text ? Parse(text) : null;

    internal static string? Day(DateOnly? day) => day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    internal static DateOnly? DayOr(SqliteDataReader r, int at)
        => Text(r, at) is { } text ? DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
    public static string Iso(DateTimeOffset d) => d.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
    internal static DateTimeOffset Parse(string s) => DateTimeOffset.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

    internal static SqliteCommand Cmd(SqliteConnection c, SqliteTransaction? t, string sql, params (string, object?)[] args)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = t;
        cmd.CommandText = sql;
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return cmd;
    }

    internal static void Exec(SqliteConnection c, SqliteTransaction? t, string sql, params (string, object?)[] args)
    {
        using var cmd = Cmd(c, t, sql, args);
        cmd.ExecuteNonQuery();
    }
}
