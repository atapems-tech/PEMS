using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1303 (G-RD), heavy: reference data that targets a model m.x is written into [m].[x] by the record-type path of <see cref="RecordReferenceDataApplier"/>, keyed by the model's unique field,
/// idempotently, with a lookup named by the key of a row of another model. Written now, run with the heavy tier after R17. Synthetic slugs only.
/// </summary>
public sealed class ModelReferenceDataSqlTests
{
    private const string Category = """
        { "fields": [
            { "slug": "code", "type": "text", "maxLength": 30, "unique": true, "title": { "fa": "کد", "en": "Code" } },
            { "slug": "name", "type": "text", "maxLength": 200, "title": { "fa": "نام", "en": "Name" } } ] }
        """;

    private const string Ticket = """
        { "fields": [
            { "slug": "code", "type": "text", "maxLength": 30, "unique": true, "title": { "fa": "کد", "en": "Code" } },
            { "slug": "name", "type": "text", "maxLength": 200, "title": { "fa": "نام", "en": "Name" } },
            { "slug": "category", "type": "lookup", "target": "desk.category", "title": { "fa": "دسته", "en": "Category" } } ] }
        """;

    private const string Lists = """
        { "lists": [
            { "key": "desk-category-seed", "list": "desk-category-seed", "recordType": "desk.category", "owner": "application",
              "rows": [ { "key": "HW", "values": { "name": "Hardware" } }, { "key": "SW", "values": { "name": "Software" } } ] },
            { "key": "desk-ticket-seed", "list": "desk-ticket-seed", "recordType": "desk.ticket", "keyField": "code", "owner": "application",
              "rows": [ { "key": "T-1", "values": { "name": "Printer", "category": "HW" } } ] } ] }
        """;

    private static async Task<IReadOnlyList<string>> ApplyAsync(PEMSDbContext db, string lists)
    {
        var store = new StubDefinitionStore(
            new PublishedDefinition(SlugKinds.Model, "desk.category", "core", 1, Category, "c"),
            new PublishedDefinition(SlugKinds.Model, "desk.ticket", "core", 1, Ticket, "t"),
            new PublishedDefinition("reference-data", "desk-seed", "core", 1, lists, "l"));
        var services = new ServiceCollection().AddSingleton(db).AddSingleton<IDefinitionStore>(store).BuildServiceProvider();
        return await RecordReferenceDataApplier.ApplyAsync(services);
    }

    private static async Task CreateTablesAsync(PEMSDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync(ModelSql.EnsureSchema("desk"));
        foreach (var (model, payload) in new[] { ("category", Category), ("ticket", Ticket) })
            await db.Database.ExecuteSqlRawAsync(ModelSql.CreateTable(ModelTable.Parse("desk", model, JsonNode.Parse(payload)!.AsObject())));
    }

    [Fact]
    public async Task Shipped_rows_seed_a_model_once_and_resolve_a_lookup_by_its_key()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using var db = sql.NewContext();
        await CreateTablesAsync(db);

        Assert.Empty(await ApplyAsync(db, Lists));
        Assert.Empty(await ApplyAsync(db, Lists));   // a second start adds nothing

        Assert.Equal(2, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [desk].[category] WHERE [created-by] = N'system'"));
        Assert.Equal(1, await sql.ScalarIntAsync(
            "SELECT COUNT(*) FROM [desk].[ticket] t JOIN [desk].[category] c ON c.[id] = t.[category] WHERE t.[code] = N'T-1' AND t.[name] = N'Printer' AND c.[code] = N'HW'"));
        Assert.Equal(3, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [ReferenceDataRowStates] WHERE [ListKey] LIKE N'desk-%'"));
    }

    [Fact]
    public async Task A_changed_shipped_row_is_updated_a_customer_edit_is_kept_and_a_dropped_row_is_made_inactive()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using var db = sql.NewContext();
        await CreateTablesAsync(db);
        Assert.Empty(await ApplyAsync(db, Lists));
        await db.Database.ExecuteSqlRawAsync("UPDATE [desk].[category] SET [name] = N'Our hardware' WHERE [code] = N'HW';");

        var next = Lists.Replace("""{ "key": "SW", "values": { "name": "Software" } }""", """{ "key": "NET", "values": { "name": "Network" } }""")
                        .Replace("""{ "name": "Hardware" }""", """{ "name": "Hardware and devices" }""")
                        .Replace("""{ "name": "Printer", "category": "HW" }""", """{ "name": "Printer jam", "category": "HW" }""");
        var problems = await ApplyAsync(db, next);

        Assert.Contains(problems, p => p.Contains("row HW was changed by the customer", StringComparison.Ordinal));
        Assert.Equal(1, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [desk].[category] WHERE [code] = N'HW' AND [name] = N'Our hardware'"));
        Assert.Equal(1, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [desk].[category] WHERE [code] = N'SW' AND [is-active] = 0"));
        Assert.Equal(1, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [desk].[category] WHERE [code] = N'NET' AND [is-active] = 1"));
        Assert.Equal(1, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [desk].[ticket] WHERE [code] = N'T-1' AND [name] = N'Printer jam' AND [updated-by] = N'system'"));
    }
}
