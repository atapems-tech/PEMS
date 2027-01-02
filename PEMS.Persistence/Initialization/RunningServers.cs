using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace PEMS.Persistence.Initialization;

/// <summary>The programs that work with a database now: each writes its name there with its background service, twice a minute (the table of Hangfire). One
/// installation has one database, so another name is told to the administrator.</summary>
/// <param name="own">The machine and the installation of this program.</param>
public sealed partial class RunningServers(string connectionString, string own)
{
    private const int SilentAfterSeconds = 90;

    public string Own => own;

    /// <summary>The names of the others. Empty also when the database cannot be read: it is asked only to tell, and who needs the database says so itself.</summary>
    public async Task<IReadOnlyList<string>> OthersAsync(CancellationToken ct)
    {
        try
        {
            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync(ct);
            await using var command = new SqlCommand("IF OBJECT_ID(N'[HangFire].[Server]') IS NOT NULL SELECT Id FROM [HangFire].[Server]"
                + " WHERE LastHeartbeat > DATEADD(second, @since, GETUTCDATE())", connection);
            command.Parameters.AddWithValue("@since", -SilentAfterSeconds);
            await using var row = await command.ExecuteReaderAsync(ct);
            var names = new List<string>();
            while (await row.ReadAsync(ct)) names.Add(AfterName().Replace(row.GetString(0), ""));
            return names.Where(n => !n.Equals(own, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList();
        }
        catch (Exception ex) when (ex is SqlException or ArgumentException or InvalidOperationException) { return []; }
    }

    /// <summary>Hangfire adds the process and a number of its own to the name, which it writes in small letters: "name:17:0f8c…".</summary>
    [GeneratedRegex(@"(:\d+)?:[^:]+$")]
    private static partial Regex AfterName();
}
