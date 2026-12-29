using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1304 (E1-B11 of SCRUM-1250), heavy: a parallel vote through the SQL path: one pending vote per discipline at entry, each discipline votes once, and the last approval moves the
/// document. Written now, run with the heavy tier after R17. Synthetic slugs only.
/// </summary>
public sealed class ModelFlowVoteSqlTests
{
    private const string ModelPayload = """
        { "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } } ] }
        """;

    private const string Workflow = """
        { "slug": "document", "model": "document",
          "statuses": [
            { "slug": "review", "title": { "en": "Discipline review", "fa": "بازبینی رشته‌ها" }, "initial": true,
              "vote": { "participants": { "roles": [ "Docs.Civil", "Docs.Mechanical", "Docs.Electrical" ] }, "strategy": "all", "approve": "accept", "reject": "return" } },
            { "slug": "accepted", "title": { "en": "Accepted", "fa": "پذیرفته" }, "final": true },
            { "slug": "returned", "title": { "en": "Returned", "fa": "برگشتی" }, "final": true } ],
          "transitions": [
            { "slug": "accept", "title": { "en": "Accept", "fa": "پذیرش" }, "from": [ "review" ], "to": "accepted" },
            { "slug": "return", "title": { "en": "Return", "fa": "برگشت" }, "from": [ "review" ], "to": "returned" } ] }
        """;

    private static ActionInvocation As(string userName, string role) => new(new Dictionary<string, string?>(), "en", [role], userName);

    [Fact]
    public async Task Three_disciplines_approve_then_the_document_moves()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using var db = sql.NewContext();
        foreach (var key in new[] { "admin.workflow-history", "admin.workflow-task", "admin.workflow-candidate", "admin.workflow-vote" })
        {
            var table = ModelTable.From(AdminModule.ShippedModels().Single(d => d.Key == key))!;
            foreach (var statement in new[] { ModelSql.EnsureSchema("admin"), ModelSql.CreateTable(table) }) await db.Database.ExecuteSqlRawAsync(statement);
        }
        foreach (var statement in new[] { ModelSql.EnsureSchema("docs"), ModelSql.CreateTable(ModelTable.Parse("docs", "document", JsonNode.Parse(ModelPayload)!.AsObject())) })
            await db.Database.ExecuteSqlRawAsync(statement);
        var services = new ServiceCollection()
            .AddSingleton(db)
            .AddSingleton<IDefinitionStore>(new StubDefinitionStore(new PublishedDefinition("workflow", "docs.document", "core", 1, Workflow, "w1")))
            .AddSingleton<IDefinitionAccess>(new OpenDefinitionAccess())
            .AddSingleton(sp => new RecordModelRegistry(sp.GetRequiredService<IDefinitionStore>()))
            .BuildServiceProvider();
        var type = ModelRecords.Parse("docs", "document", ModelPayload);
        var row = new Dictionary<string, object?>(StringComparer.Ordinal) { ["title"] = "Pump datasheet" };
        Assert.Null(await RecordWrites.CreateAsync(services, db, type, row, "docs.clerk", ["Docs.Clerk"], null, default));
        var id = Convert.ToInt32(row["id"], System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(3, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [admin].[workflow-vote] WHERE [record] = @id AND [decision] = N'Pending'", ("@id", id)));

        Assert.True((await ModelFlows.MoveAsync(services, type, id, "accept", null, As("civil", "Docs.Civil"), default)).Ok);
        Assert.False((await ModelFlows.MoveAsync(services, type, id, "accept", null, As("civil", "Docs.Civil"), default)).Ok);   // votes once
        Assert.False((await ModelFlows.MoveAsync(services, type, id, "accept", null, As("clerk", "Docs.Clerk"), default)).Ok);   // no vote here
        Assert.True((await ModelFlows.MoveAsync(services, type, id, "accept", "ok", As("mech", "Docs.Mechanical"), default)).Ok);
        Assert.Equal(1, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [docs].[document] WHERE [id] = @id AND [stage] = N'review'", ("@id", id)));
        Assert.True((await ModelFlows.MoveAsync(services, type, id, "accept", null, As("elec", "Docs.Electrical"), default)).Ok);
        Assert.Equal(1, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [docs].[document] WHERE [id] = @id AND [stage] = N'accepted'", ("@id", id)));
    }
}
