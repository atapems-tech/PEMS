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
/// SCRUM-1304 (E1-B5 of SCRUM-1250), heavy: a transition guard counting child rows through the SQL path (RecordRules.CheckAsync on the move) on a throwaway SQL Server database. Written now, run
/// with the heavy tier after R17. Synthetic slugs only.
/// </summary>
public sealed class ModelFlowGuardsSqlTests
{
    private const string DocumentPayload = """
        { "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } } ] }
        """;

    private const string HoldPayload = """
        { "fields": [
            { "slug": "document", "type": "lookup", "target": "docs.document", "title": { "fa": "سند", "en": "Document" } },
            { "slug": "reason", "type": "text", "maxLength": 200, "title": { "fa": "دلیل", "en": "Reason" } } ] }
        """;

    private const string Workflow = """
        { "slug": "document", "model": "document",
          "statuses": [
            { "slug": "approved", "title": { "en": "Approved", "fa": "تأییدشده" }, "initial": true },
            { "slug": "issued", "title": { "en": "Issued", "fa": "صادرشده" }, "final": true } ],
          "transitions": [
            { "slug": "issue", "title": { "en": "Issue", "fa": "صدور" }, "from": [ "approved" ], "to": "issued",
              "guards": [ { "when": "counts.holds > 0", "counts": { "holds": { "recordType": "docs.hold", "parent": "document", "where": { "is-active": true } } },
                            "message": { "fa": "سند نگه‌داشت فعال دارد.", "en": "The document has an active hold." } } ] } ] }
        """;

    private static ActionInvocation As(string userName) => new(new Dictionary<string, string?>(), "en", ["Docs.Controller"], userName);

    [Fact]
    public async Task An_active_hold_child_row_blocks_issue()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using var db = sql.NewContext();
        foreach (var key in new[] { "admin.workflow-history", "admin.workflow-task", "admin.workflow-candidate" })
        {
            var table = ModelTable.From(AdminModule.ShippedModels().Single(d => d.Key == key))!;
            foreach (var statement in new[] { ModelSql.EnsureSchema("admin"), ModelSql.CreateTable(table) }) await db.Database.ExecuteSqlRawAsync(statement);
        }
        foreach (var (model, payload) in new[] { ("document", DocumentPayload), ("hold", HoldPayload) })
            foreach (var statement in new[] { ModelSql.EnsureSchema("docs"), ModelSql.CreateTable(ModelTable.Parse("docs", model, JsonNode.Parse(payload)!.AsObject())) })
                await db.Database.ExecuteSqlRawAsync(statement);
        var services = new ServiceCollection()
            .AddSingleton(db)
            .AddSingleton<IDefinitionStore>(new StubDefinitionStore(
                new PublishedDefinition("workflow", "docs.document", "core", 1, Workflow, "w1"),
                new PublishedDefinition(SlugKinds.Model, "docs.document", "core", 1, DocumentPayload, "m1"),
                new PublishedDefinition(SlugKinds.Model, "docs.hold", "core", 1, HoldPayload, "m2")))
            .AddSingleton<IDefinitionAccess>(new OpenDefinitionAccess())
            .AddSingleton(sp => new RecordTypeRegistry(sp.GetRequiredService<IDefinitionStore>()))
            .BuildServiceProvider();
        var document = ModelRecords.Parse("docs", "document", DocumentPayload);
        var hold = ModelRecords.Parse("docs", "hold", HoldPayload);

        var row = new Dictionary<string, object?>(StringComparer.Ordinal) { ["title"] = "Pump manual" };
        ModelFlows.SetInitial(ModelFlow.Parse("docs.document", Workflow)!, document, row);
        await RecordCreateAction.InsertAsync(db, document, row, "docs.writer", default);
        var id = Convert.ToInt32(row["id"], CultureInfo.InvariantCulture);
        await RecordCreateAction.InsertAsync(db, hold, new Dictionary<string, object?>(StringComparer.Ordinal) { ["document"] = id, ["reason"] = "Under audit" }, "docs.writer", default);

        var held = await ModelFlows.MoveAsync(services, document, id, "issue", null, As("docs.controller"), default);
        Assert.Equal("The document has an active hold.", held.FormError!.Resolve(CultureInfo.GetCultureInfo("en")));
        Assert.Equal(1, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [docs].[document] WHERE [id] = @id AND [stage] = N'approved'", ("@id", id)));

        await db.Database.ExecuteSqlRawAsync("UPDATE [docs].[hold] SET [is-active] = 0;");   // the hold is lifted
        Assert.True((await ModelFlows.MoveAsync(services, document, id, "issue", null, As("docs.controller"), default)).Ok);
        Assert.Equal(1, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [docs].[document] WHERE [id] = @id AND [stage] = N'issued'", ("@id", id)));
    }
}
