using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1418, heavy: the type of a field with values changes on a throwaway SQL Server database, in a table of the model's own, in an adopted table and in one over two tables: what fits is taken
/// over, what does not stays in the archive and comes back, and no old column is touched. Synthetic data only.
/// </summary>
public sealed class FieldChangeSqlTests
{
    private const string Title = """ "title": { "fa": "الف", "en": "A" } """;

    private static ServiceProvider Services(PEMSDbContext db, string key, string payload)
        => new ServiceCollection().AddSingleton(db).AddSingleton(new EntityCatalog()).AddSingleton<IDefinitionStore>(new StubDefinitionStore(new PublishedDefinition("model", key, "core", 1, payload, "h"))).BuildServiceProvider();

    /// <summary>What a start and a publish run for the model: its schema, then the adoption read again.</summary>
    private static async Task<SchemaRun> ApplyAsync(DisposableSqlDatabase sql, string key, string payload)
    {
        Assert.Empty(new ModelDefinitionKind(new EntityCatalog()).Validate(payload, new DefinitionLimits()).Select(e => $"{e.Pointer}: {e.Message}"));
        await using var db = sql.NewContext();
        await using var services = Services(db, key, payload);
        Assert.Empty(await RecordSchemaApplier.AdoptAgainAsync(services));
        Assert.Empty(await ModelSchemaApplier.ApplyModuleAsync(services, "admin", "tester"));   // the ledger
        var run = await ModelSchemaApplier.ApplyModulesAsync(services, [key.Split('.')[0]], "tester", null);
        Assert.Empty(run.Problems);
        Assert.Empty(await RecordSchemaApplier.AdoptAgainAsync(services));
        Assert.Empty((await ModelSchemaApplier.PlanAsync(services, [key.Split('.')[0]], [])).Planned);   // done once
        return run;
    }

    private static async Task ExecuteAsync(DisposableSqlDatabase sql, string statement)
    {
        await using var db = sql.NewContext();
        await db.Database.ExecuteSqlRawAsync(statement);
    }

    private static Task<List<string?>> TextsAsync(DisposableSqlDatabase sql, string query) => sql.QueryAsync(query, r => r.IsDBNull(0) ? null : Convert.ToString(r.GetValue(0), CultureInfo.InvariantCulture));

    [Fact]
    public async Task The_values_of_an_own_table_go_to_the_new_type_and_come_back()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        const string key = "qa-retype.item";
        string Model(string field, string? from)
        {
            var changed = from is null ? "" : $$"""{ "size": { "from": "{{from}}", "values": "convert" } }""";
            return $$"""{ "fields": [ { "slug": "size", {{field}}, {{Title}} } ], "indexes": [ { "fields": ["size"] } ], "changed": {{(changed.Length == 0 ? "{ }" : changed)}} }""";
        }
        var text = "\"type\": \"text\", \"maxLength\": 20";
        await ApplyAsync(sql, key, Model(text, null));
        await ExecuteAsync(sql, "INSERT INTO [qa-retype].[item] ([size]) VALUES (N'12'), (N'۱۳'), (N'about 5'), (NULL), (N'7.5');");

        var run = await ApplyAsync(sql, key, Model("\"type\": \"number\"", "text"));
        Assert.Contains(run.Done, r => r.Change.Change == "fill-column" && r.Change.Sql.EndsWith("rows: 5, converted: 2, not converted: 2", StringComparison.Ordinal));
        Assert.Equal(["12", "13", null, null, null], await TextsAsync(sql, "SELECT [size] FROM [qa-retype].[item] ORDER BY [id]"));
        Assert.Equal(1, await sql.ScalarIntAsync("SELECT COUNT(*) FROM sys.index_columns k INNER JOIN sys.columns c ON c.object_id = k.object_id AND c.column_id = k.column_id WHERE k.object_id = OBJECT_ID(N'[qa-retype].[item]') AND c.name = N'size'"));

        await ExecuteAsync(sql, "UPDATE [qa-retype].[item] SET [size] = 99 WHERE [id] = 1;");
        await ApplyAsync(sql, key, Model(text, "number"));
        Assert.Equal(["99", "13", "about 5", null, "7.5"], await TextsAsync(sql, "SELECT [size] FROM [qa-retype].[item] ORDER BY [id]"));
        Assert.Equal(["size", "size~1", "size~2"], await TextsAsync(sql, "SELECT name FROM sys.columns WHERE object_id = OBJECT_ID(N'[qa-retype].[item]') AND name LIKE N'size%' ORDER BY name"));
    }

    [Theory]
    [InlineData("\"type\": \"date\"", "date", "2024-03-05 | 2024-03-05T10:20 | 1402-01-01 | 5 March", "2024-03-05 | 2024-03-05 |  | ")]
    [InlineData("\"type\": \"bool\"", "bit", "yes | بله | 0 | maybe", "True | True | False | ")]
    [InlineData("\"type\": \"decimal\", \"precision\": 6, \"scale\": 2", "decimal", "12.5 | 12.345 | 99999 | ۱٫۲۵", "12.50 |  |  | 1.25")]
    [InlineData("\"type\": \"choice\", \"choices\": [ { \"slug\": \"in-use\", \"title\": { \"fa\": \"در حال استفاده\", \"en\": \"In use\" } } ]", "nvarchar", "in-use | In use | در حال استفاده | broken", "in-use | in-use | in-use | ")]
    [InlineData("\"type\": \"text\", \"maxLength\": 4", "nvarchar", "abcd | abcde | a | b", "abcd |  | a | b")]
    [InlineData("\"type\": \"user\"", "nvarchar", "a | b | c | d", " |  |  | ")]
    public async Task Only_what_fits_is_taken_over(string field, string sqlType, string before, string after)
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        const string key = "qa-fit.item";
        await ApplyAsync(sql, key, $$"""{ "fields": [ { "slug": "kind", "type": "text", "maxLength": 40, {{Title}} } ] }""");
        await ExecuteAsync(sql, "INSERT INTO [qa-fit].[item] ([kind]) VALUES " + string.Join(", ", before.Split(" | ").Select(v => $"(N'{v}')")) + ";");
        await ApplyAsync(sql, key, $$"""{ "fields": [ { "slug": "kind", {{field}}, {{Title}} } ], "changed": { "kind": { "from": "text", "values": "convert" } } }""");
        Assert.Equal(1, await sql.ScalarIntAsync("SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID(N'[qa-fit].[item]') AND name = N'kind' AND TYPE_NAME(system_type_id) = @t", ("@t", sqlType)));
        var shown = await sql.QueryAsync("SELECT [kind] FROM [qa-fit].[item] ORDER BY [id]", r => r.IsDBNull(0) ? "" : r.GetValue(0) is DateTime d ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : Convert.ToString(r.GetValue(0), CultureInfo.InvariantCulture));
        Assert.Equal(after.Split(" | "), shown);
    }

    private const string Stamps = """ "write": true, "system": { "is-active": "IsActive", "created-at": "CreatedDate", "created-by": null, "updated-at": null, "updated-by": null } """;

    [Fact]
    public async Task An_adopted_table_gets_a_column_beside_the_old_one()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await ExecuteAsync(sql, "CREATE TABLE [dbo].[QaVisits] ([VisitId] int IDENTITY(1,1) PRIMARY KEY, [Title] nvarchar(200) NULL, [HeldOn] nvarchar(50) NOT NULL, [IsActive] bit NOT NULL DEFAULT (1), [CreatedDate] datetime2 NOT NULL DEFAULT (SYSUTCDATETIME()));");
        await ExecuteAsync(sql, "INSERT INTO [dbo].[QaVisits] ([Title], [HeldOn]) VALUES (N'one', N'2024-03-05'), (N'two', N'soon');");
        const string key = "qa-visit.visit";
        var before = $$"""
            { "adopt": { "table": { "name": "QaVisits", "key": "VisitId" }, "columns": { "title": "Title", "held-on": "HeldOn" }, {{Stamps}} },
              "fields": [ { "slug": "title", "type": "text", {{Title}} }, { "slug": "held-on", "type": "text", "maxLength": 50, {{Title}} }, { "slug": "place", "type": "number", {{Title}} } ] }
            """;
        await ApplyAsync(sql, key, before);
        var type = ModelRecords.Parse("qa-visit", "visit", before);
        Assert.False(ModelAdoptions.Waits(type, "place"));
        await ExecuteAsync(sql, "UPDATE [dbo].[QaVisits] SET [x-place] = 7;");

        var after = before.Replace(", \"held-on\": \"HeldOn\"", "", StringComparison.Ordinal).Replace("\"held-on\", \"type\": \"text\", \"maxLength\": 50", "\"held-on\", \"type\": \"date\"", StringComparison.Ordinal)
            .Replace("\"fields\":", "\"changed\": { \"held-on\": { \"from\": \"HeldOn\", \"type\": \"text\", \"values\": \"convert\" } }, \"fields\":", StringComparison.Ordinal);
        await ApplyAsync(sql, key, after);
        Assert.Equal("[x-held-on]", RecordSql.Column(ModelRecords.Parse("qa-visit", "visit", after), "held-on"));
        Assert.Equal(["2024-03-05", null], await TextsAsync(sql, "SELECT CONVERT(nvarchar(10), [x-held-on], 23) FROM [dbo].[QaVisits] ORDER BY [VisitId]"));
        Assert.Equal(["2024-03-05", "soon"], await TextsAsync(sql, "SELECT [HeldOn] FROM [dbo].[QaVisits] ORDER BY [VisitId]"));   // the old column whole
        await ExecuteAsync(sql, "INSERT INTO [dbo].[QaVisits] ([Title]) VALUES (N'three');");   // a new row needs no value for the column the field left
    }

    [Fact]
    public async Task A_model_over_two_tables_reads_its_own_column_through_its_view()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await ExecuteAsync(sql, "CREATE TABLE [dbo].[QaPapers] ([PaperId] int IDENTITY(1,1) PRIMARY KEY, [Title] nvarchar(200) NULL, [IsActive] bit NOT NULL DEFAULT (1), [CreatedDate] datetime2 NOT NULL DEFAULT (SYSUTCDATETIME()));");
        await ExecuteAsync(sql, "CREATE TABLE [dbo].[QaNotes] ([PaperId] int PRIMARY KEY, [Body] nvarchar(200) NULL); INSERT INTO [dbo].[QaPapers] ([Title]) VALUES (N'one'); INSERT INTO [dbo].[QaNotes] VALUES (1, N'42');");
        const string key = "qa-note.note";
        var before = $$"""
            { "adopt": { "table": { "name": "QaNotes", "key": "PaperId", "base": { "name": "QaPapers", "key": "PaperId", "columns": ["Title", "IsActive", "CreatedDate"] } }, "columns": { "title": "Title", "body": "Body" }, {{Stamps}} },
              "fields": [ { "slug": "title", "type": "text", {{Title}} }, { "slug": "body", "type": "text", {{Title}} }, { "slug": "tag", "type": "text", {{Title}} } ] }
            """;
        await ApplyAsync(sql, key, before);
        await ExecuteAsync(sql, "UPDATE [dbo].[QaNotes] SET [x-tag] = N'red';");
        Assert.Equal(["red"], await TextsAsync(sql, "SELECT [x-tag] FROM [qa-note].[note]"));

        var root = JsonNode.Parse(before)!;
        ((JsonObject)root["adopt"]!["columns"]!).Remove("body");
        root["fields"]![1]!["type"] = "number";
        root["changed"] = JsonNode.Parse("""{ "body": { "from": "Body", "type": "text", "values": "convert" } }""");
        await ApplyAsync(sql, key, root.ToJsonString());
        Assert.Equal(["42"], await TextsAsync(sql, "SELECT [x-body] FROM [qa-note].[note]"));
    }
}
