using System.Globalization;
using Microsoft.Data.SqlClient;

namespace PEMS.Persistence.Initialization;

/// <summary>What the database server and the login of a connection string say about themselves, read in one go before anything is changed. Only the server
/// answers when the database does not exist yet (<see cref="Exists"/>) or the login may not open it (<see cref="MayOpen"/>).</summary>
public sealed record DatabaseFacts
{
    /// <summary>The rights an install and an update use in their own database; the owner of the database has all of them.</summary>
    public static readonly IReadOnlyList<string> Rights =
        ["CREATE TABLE", "CREATE VIEW", "CREATE SCHEMA", "ALTER ANY SCHEMA", "REFERENCES", "SELECT", "INSERT", "UPDATE", "DELETE"];
    public const string BackupRight = "BACKUP DATABASE";

    private const string ServerSql = """
        SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(60)), CAST(SERVERPROPERTY('EngineEdition') AS int), CAST(SERVERPROPERTY('Edition') AS nvarchar(120)),
            CAST(SERVERPROPERTY('MachineName') AS nvarchar(128)), CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS nvarchar(400)), SUSER_SNAME(),
            ISNULL(IS_SRVROLEMEMBER('sysadmin'), 0), ISNULL(HAS_PERMS_BY_NAME(NULL, NULL, 'CREATE ANY DATABASE'), 0), SYSDATETIMEOFFSET(), DB_ID(@database),
            IIF(IS_SRVROLEMEMBER('sysadmin') = 1 OR IS_SRVROLEMEMBER('dbcreator') = 1 OR EXISTS (SELECT 1 FROM sys.databases WHERE name = @database AND owner_sid = SUSER_SID()), 1, 0),
            (SELECT COUNT(*) FROM sys.databases WHERE name = @trial AND owner_sid = SUSER_SID())
        """;
    private const string DatabaseSql = """
        SELECT CAST(DATABASEPROPERTYEX(DB_NAME(), 'Collation') AS nvarchar(128)), (SELECT CAST(compatibility_level AS int) FROM sys.databases WHERE database_id = DB_ID()),
            (SELECT SUM(CAST(size AS bigint)) / 128 FROM sys.database_files WHERE type = 0),
            (SELECT STRING_AGG(r.name, ',') FROM (VALUES {0}) r(name) WHERE ISNULL(HAS_PERMS_BY_NAME(QUOTENAME(DB_NAME()), 'DATABASE', r.name), 0) = 0)
        """;

    public required string Database { get; init; }
    public required Version Version { get; init; }
    public required string Edition { get; init; }
    public bool IsExpress { get; init; }
    /// <summary>A database service of the cloud: always the newest version, whatever number it gives.</summary>
    public bool IsService { get; init; }
    public string Machine { get; init; } = "";
    public string? DataPath { get; init; }
    public string Login { get; init; } = "";
    public bool OwnsServer { get; init; }
    public bool MayCreateDatabase { get; init; }
    /// <summary>A restore over a database needs its owner or the role dbcreator; <c>db_owner</c> does not count, because the server reads the members of that
    /// role in the database itself.</summary>
    public bool MayRestore { get; init; }
    public bool OwnsTrial { get; init; }

    /// <summary>The second database of an installation. It belongs to the login of the program and holds rows only while something is tried in it. The owner of a
    /// database may restore into it, so the login needs no right on the other ones of the server.</summary>
    public static string TrialOf(string database) => database + "_update_trial";
    /// <summary>The clock of the database server, and the one of this machine at the same moment.</summary>
    public DateTimeOffset Now { get; init; }
    public DateTimeOffset Here { get; init; }
    public bool Exists { get; init; }
    public bool MayOpen { get; init; }
    public string? Collation { get; init; }
    /// <summary>Null when the login may not see it.</summary>
    public int? Compatibility { get; init; }
    public long SizeMb { get; init; }
    public IReadOnlyList<string> MissingRights { get; init; } = [];

    /// <summary>Throws the error of the server when it does not answer or refuses the login.</summary>
    public static async Task<DatabaseFacts> ReadAsync(string connectionString, CancellationToken ct = default)
    {
        var target = new SqlConnectionStringBuilder(connectionString);
        var database = target.InitialCatalog;
        try
        {
            await using var own = new SqlConnection(target.ConnectionString);
            await own.OpenAsync(ct);
            var server = await OfServerAsync(own, database, ct);
            return DatabaseChecks.IsTooOld(server) ? server : await OfDatabaseAsync(own, server, ct);   // an old server does not know these questions
        }
        catch (SqlException ex) when (ex.Number is CannotOpen or CannotOpenDefault)
        {
            target.InitialCatalog = "master";
            await using var server = new SqlConnection(target.ConnectionString);
            await server.OpenAsync(ct);
            return await OfServerAsync(server, database, ct);
        }
    }

    // "Cannot open database requested by the login": it is not there, or the login is no user of it
    private const int CannotOpen = 4060, CannotOpenDefault = 4064;

    private static async Task<DatabaseFacts> OfServerAsync(SqlConnection connection, string database, CancellationToken ct)
    {
        await using var command = new SqlCommand(ServerSql, connection);
        command.Parameters.AddWithValue("@database", database);
        command.Parameters.AddWithValue("@trial", TrialOf(database));
        await using var row = await command.ExecuteReaderAsync(ct);
        await row.ReadAsync(ct);
        var engine = row.GetInt32(1);
        return new DatabaseFacts
        {
            Database = database,
            Version = Version.Parse(row.GetString(0)),
            IsExpress = engine == 4,
            IsService = engine is 5 or 8,
            Edition = row.GetString(2),
            Machine = row.IsDBNull(3) ? "" : row.GetString(3),
            DataPath = row.IsDBNull(4) ? null : row.GetString(4),
            Login = row.GetString(5),
            OwnsServer = row.GetInt32(6) == 1,
            MayCreateDatabase = row.GetInt32(7) == 1,
            Now = row.GetDateTimeOffset(8),
            Here = DateTimeOffset.Now,
            Exists = !row.IsDBNull(9),
            MayRestore = row.GetInt32(10) == 1,
            OwnsTrial = row.GetInt32(11) == 1,
        };
    }

    private static async Task<DatabaseFacts> OfDatabaseAsync(SqlConnection connection, DatabaseFacts server, CancellationToken ct)
    {
        var rights = string.Join(", ", Rights.Append(BackupRight).Select(r => $"('{r}')"));
        await using var command = new SqlCommand(string.Format(CultureInfo.InvariantCulture, DatabaseSql, rights), connection);
        await using var row = await command.ExecuteReaderAsync(ct);
        await row.ReadAsync(ct);
        return server with
        {
            Exists = true,
            MayOpen = true,
            Collation = row.IsDBNull(0) ? null : row.GetString(0),
            Compatibility = row.IsDBNull(1) ? null : row.GetInt32(1),
            SizeMb = row.IsDBNull(2) ? 0 : row.GetInt64(2),
            MissingRights = row.IsDBNull(3) ? [] : row.GetString(3).Split(','),
        };
    }
}
