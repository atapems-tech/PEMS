using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Persistence.Context;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1302 (E1-A2 of SCRUM-1250), heavy: a confidential row is seen through an <c>exists</c> membership on SQL Server only by the user its member rows name. Run after R17 (the runner
/// leaves SQL classes out of the light tiers).
/// </summary>
public sealed class RowAccessMembershipSqlTests
{
    private const string Letter = """
        { "fields": [
            { "slug": "subject", "type": "text", "maxLength": 200, "title": { "fa": "موضوع", "en": "Subject" } },
            { "slug": "confidential", "type": "bool", "title": { "fa": "محرمانه", "en": "Confidential" } } ],
          "rowAccess": { "default": "all", "rules": [
            { "roles": ["Docs.Reader"], "where": { "confidential": false } },
            { "roles": ["Docs.Reader"], "where": { "exists": { "model": "@module.recipient", "match": { "letter": "id" }, "user": "user" } } } ] } }
        """;

    private const string Recipient = """
        { "fields": [
            { "slug": "letter", "type": "number", "title": { "fa": "نامه", "en": "Letter" } },
            { "slug": "user", "type": "user", "title": { "fa": "کاربر", "en": "User" } } ] }
        """;

    private static Dictionary<string, string?> Values(params (string Key, string? Value)[] values) => values.ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);

    [Fact]
    public async Task A_confidential_row_is_found_by_its_recipient_only()
    {
        await using var h = await ModelSqlHarness.StartAsync(("letter", Letter), ("recipient", Recipient));
        var letter = await h.CreateAsync("letter", new JsonObject { ["subject"] = "subject", ["confidential"] = "confidential" }, Values(("subject", "secret"), ("confidential", "true")));
        var id = int.Parse(letter.Returned!["id"]!, CultureInfo.InvariantCulture);
        Assert.True((await h.CreateAsync("recipient", new JsonObject { ["letter"] = "letter", ["user"] = "user" }, Values(("letter", letter.Returned["id"]), ("user", "reader-one")))).Ok);

        using var scope = h.Scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var type = (await scope.ServiceProvider.GetRequiredService<RecordModelRegistry>().GetAsync(h.Key("letter"), CancellationToken.None))!;
        Assert.True(await SeesAsync(db, type, id, "reader-one"));
        Assert.False(await SeesAsync(db, type, id, "reader-two"));
        Assert.False(await SeesAsync(db, type, id, null));
    }

    /// <summary>Whether a Docs.Reader <paramref name="user"/> finds the row through the row access condition (the read every record path adds).</summary>
    private static async Task<bool> SeesAsync(PEMSDbContext db, RecordModel type, int id, string? user)
    {
        await db.Database.OpenConnectionAsync();
        await using var command = db.Database.GetDbConnection().CreateCommand();
        string Param(object? value)
        {
            var p = command.CreateParameter();
            p.ParameterName = "@p" + command.Parameters.Count.ToString(CultureInfo.InvariantCulture);
            p.Value = value ?? DBNull.Value;
            command.Parameters.Add(p);
            return p.ParameterName;
        }
        var condition = RecordRowAccess.Condition(type, ["Docs.Reader"], user, Param);
        command.CommandText = $"SELECT COUNT(*) FROM {RecordSql.Quoted(type.Key)} WHERE [id] = {Param(id)} AND {condition};";
        return Convert.ToInt32(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture) == 1;
    }
}
