using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1399: a flow beside a record, on a real SQL Server: of two requests that start it on one record at the same moment only one does (<see cref="FlowPlace.HoldAsync"/>); once it ended it starts again.</summary>
public sealed class ModelFlowBesideSqlTests
{
    private const string ModelPayload = """{ "fields": [ { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } } ] }""";

    private const string Review = """
        { "slug": "order-review", "of": "buy.order",
          "statuses": [
            { "slug": "review", "title": { "en": "Review", "fa": "بررسی" }, "initial": true },
            { "slug": "completed", "title": { "en": "Completed", "fa": "تکمیل‌شده" }, "final": true } ],
          "transitions": [ { "slug": "approve", "title": { "en": "Approve", "fa": "تأیید" }, "from": [ "review" ], "to": "completed", "action": "Approve", "roles": [ "Buy.Clerk" ] } ] }
        """;

    private static readonly ActionInvocation Clerk = new(new Dictionary<string, string?>(), "en", ["Buy.Clerk"], "buy.clerk");
    private static readonly RecordType Order = ModelRecords.Parse("buy", "order", ModelPayload);
    private static readonly RecordType Beside = Order with { Beside = "buy.order-review" };

    private static ServiceProvider Services(PEMSDbContext db) => new ServiceCollection()
        .AddSingleton(db)
        .AddSingleton<IDefinitionStore>(new StubDefinitionStore(new PublishedDefinition("workflow", "buy.order-review", "core", 1, Review, "w1")))
        .AddSingleton<IDefinitionAccess>(new OpenDefinitionAccess())
        .AddSingleton(sp => new RecordTypeRegistry(sp.GetRequiredService<IDefinitionStore>()))
        .BuildServiceProvider();

    private static async Task<ActionOutcome?> StartAsync(DisposableSqlDatabase sql, int id)
    {
        await using var db = sql.NewContext();
        return await ModelFlows.StartBesideAsync(Services(db), Beside, id, Clerk, default);
    }

    [Fact]
    public async Task Of_two_starts_at_the_same_moment_one_runs_and_after_its_end_the_flow_starts_again()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using var db = sql.NewContext();
        await db.Database.ExecuteSqlRawAsync(ModelSql.EnsureSchema("admin"));
        foreach (var key in new[] { "admin.workflow-history", "admin.workflow-task", "admin.workflow-candidate", "admin.workflow-vote" })
            await db.Database.ExecuteSqlRawAsync(ModelSql.CreateTable(ModelTable.From(AdminModule.ShippedModels().Single(d => d.Key == key))!));
        foreach (var statement in new[] { ModelSql.EnsureSchema("buy"), ModelSql.CreateTable(ModelTable.Parse("buy", "order", JsonNode.Parse(ModelPayload)!.AsObject())) })
            await db.Database.ExecuteSqlRawAsync(statement);
        var services = Services(db);

        for (var i = 1; i <= 10; i++)
        {
            var row = new Dictionary<string, object?>(StringComparer.Ordinal) { ["title"] = "Pumps " + i };
            Assert.Null(await RecordWrites.CreateAsync(services, db, Order, row, "buy.clerk", ["Buy.Clerk"], null, default));
            var id = Convert.ToInt32(row["id"], CultureInfo.InvariantCulture);

            var answers = await Task.WhenAll(Task.Run(() => StartAsync(sql, id)), Task.Run(() => StartAsync(sql, id)));

            Assert.Single(answers, a => a is null);
            Assert.False(Assert.Single(answers, a => a is not null)!.Ok);
            Assert.Equal(1, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [admin].[workflow-task] WHERE [record] = @id AND [closed-at] IS NULL;", ("@id", id)));
            Assert.Equal(1, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [admin].[workflow-history] WHERE [record] = @id;", ("@id", id)));

            Assert.True((await ModelFlows.MoveAsync(services, Beside, id, "approve", null, Clerk, default)).Ok);
            Assert.Null(await StartAsync(sql, id));
        }
    }
}
