using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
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
        await MakeTablesAsync(db);
        var services = Services(db);
        var id = await NewDocumentAsync(services, db);
        Assert.Equal(3, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [admin].[workflow-vote] WHERE [record] = @id AND [decision] = N'Pending'", ("@id", id)));

        Assert.True((await VoteAsync(services, id, "Docs.Civil")).Ok);
        Assert.False((await VoteAsync(services, id, "Docs.Civil")).Ok);   // votes once
        Assert.False((await VoteAsync(services, id, "Docs.Clerk")).Ok);   // no vote here
        Assert.True((await VoteAsync(services, id, "Docs.Mechanical", "ok")).Ok);
        Assert.Equal(1, await InStageAsync(sql, id, "review"));
        Assert.True((await VoteAsync(services, id, "Docs.Electrical")).Ok);
        Assert.Equal(1, await InStageAsync(sql, id, "accepted"));
    }

    [Fact]
    public async Task Of_the_last_two_votes_at_the_same_moment_the_second_moves_the_document()   // SCRUM-1469
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using var db = sql.NewContext();
        await MakeTablesAsync(db);
        var services = Services(db);
        async Task<ActionOutcome> AtOnceAsync(int id, string role)
        {
            await using var own = sql.NewContext();
            return await VoteAsync(Services(own), id, role);
        }
        for (var i = 1; i <= 10; i++)
        {
            var id = await NewDocumentAsync(services, db);
            Assert.True((await VoteAsync(services, id, "Docs.Civil")).Ok);

            var votes = await Task.WhenAll(Task.Run(() => AtOnceAsync(id, "Docs.Mechanical")), Task.Run(() => AtOnceAsync(id, "Docs.Electrical")));

            Assert.All(votes, v => Assert.True(v.Ok));
            Assert.Equal(1, await InStageAsync(sql, id, "accepted"));
        }
    }

    private static readonly RecordModel Document = ModelRecords.Parse("docs", "document", ModelPayload);

    private static Task<ActionOutcome> VoteAsync(IServiceProvider services, int id, string role, string? comment = null)
        => ModelFlows.MoveAsync(services, Document, id, "accept", comment, As(role.ToLowerInvariant(), role), default);

    private static Task<int> InStageAsync(DisposableSqlDatabase sql, int id, string stage)
        => sql.ScalarIntAsync("SELECT COUNT(*) FROM [docs].[document] WHERE [id] = @id AND [stage] = @stage", ("@id", id), ("@stage", stage));

    private static async Task<int> NewDocumentAsync(IServiceProvider services, PEMSDbContext db)
    {
        var row = new Dictionary<string, object?>(StringComparer.Ordinal) { ["title"] = "Pump datasheet" };
        Assert.Null(await RecordWrites.CreateAsync(services, db, Document, row, "docs.clerk", ["Docs.Clerk"], null, default));
        return Convert.ToInt32(row["id"], System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task MakeTablesAsync(PEMSDbContext db)
    {
        foreach (var key in new[] { "admin.workflow-history", "admin.workflow-task", "admin.workflow-candidate", "admin.workflow-vote" })
        {
            var table = ModelTable.From(AdminModule.ShippedModels().Single(d => d.Key == key))!;
            foreach (var statement in new[] { ModelSql.EnsureSchema("admin"), ModelSql.CreateTable(table) }) await db.Database.ExecuteSqlRawAsync(statement);
        }
        foreach (var statement in new[] { ModelSql.EnsureSchema("docs"), ModelSql.CreateTable(ModelTable.Parse("docs", "document", JsonNode.Parse(ModelPayload)!.AsObject())) })
            await db.Database.ExecuteSqlRawAsync(statement);
    }

    private static ServiceProvider Services(PEMSDbContext db) => new ServiceCollection()
        .AddSingleton(db)
        .AddSingleton<IDefinitionStore>(new StubDefinitionStore(new PublishedDefinition("flow", "docs.document", "core", 1, Workflow, "w1")))
        .AddSingleton<IDefinitionAccess>(new OpenDefinitionAccess())
        .AddSingleton(sp => new RecordModelRegistry(sp.GetRequiredService<IDefinitionStore>()))
        .BuildServiceProvider();
}
