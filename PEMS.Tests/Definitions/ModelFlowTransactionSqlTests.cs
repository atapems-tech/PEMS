using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1304 (E1-B7 of SCRUM-1250), heavy proof: one transaction across flow and data. A first named function writes through EF on the move's context, a second refuses; the EF write and the
/// move are both undone. Written now, run with the heavy tier after R17. Synthetic slugs only.
/// </summary>
public sealed class ModelFlowTransactionSqlTests
{
    private const string ModelPayload = """
        { "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } } ] }
        """;

    private const string Workflow = """
        { "slug": "count", "model": "count",
          "statuses": [
            { "slug": "counted", "title": { "en": "Counted", "fa": "شمرده‌شده" }, "initial": true },
            { "slug": "posted", "title": { "en": "Posted", "fa": "ثبت‌شده" }, "final": true } ],
          "transitions": [
            { "slug": "post", "title": { "en": "Post", "fa": "ثبت" }, "from": [ "counted" ], "to": "posted",
              "effects": [ { "kind": "call", "function": "stock.write-department" }, { "kind": "call", "function": "stock.refuse" } ] } ] }
        """;

    private sealed class WriteDepartment : INamedFunction
    {
        public string Name => "stock.write-department";

        public async Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct)
        {
            var db = call.Services.GetRequiredService<PEMSDbContext>();
            db.Departments.Add(new Department { Code = "TXP", Name = "Posted by the flow" });
            await db.SaveChangesAsync(ct);
            return NamedFunctionResult.Done;
        }
    }

    private sealed class Refuse : INamedFunction
    {
        public string Name => "stock.refuse";
        public Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct) => Task.FromResult(NamedFunctionResult.Refused("The ledger is closed.", "دفتر بسته است."));
    }

    [Fact]
    public async Task A_second_function_refusing_undoes_the_first_functions_EF_write_and_the_move()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using var db = sql.NewContext();
        foreach (var key in new[] { "admin.workflow-history", "admin.workflow-task", "admin.workflow-candidate" })
        {
            var table = ModelTable.From(AdminModule.ShippedModels().Single(d => d.Key == key))!;
            foreach (var statement in new[] { ModelSql.EnsureSchema("admin"), ModelSql.CreateTable(table) }) await db.Database.ExecuteSqlRawAsync(statement);
        }
        foreach (var statement in new[] { ModelSql.EnsureSchema("stock"), ModelSql.CreateTable(ModelTable.Parse("stock", "count", JsonNode.Parse(ModelPayload)!.AsObject())) })
            await db.Database.ExecuteSqlRawAsync(statement);
        var services = new ServiceCollection()
            .AddSingleton(db)
            .AddSingleton<IDefinitionStore>(new StubDefinitionStore(new PublishedDefinition("workflow", "stock.count", "core", 1, Workflow, "w1")))
            .AddSingleton<IDefinitionAccess>(new OpenDefinitionAccess())
            .AddSingleton(sp => new RecordTypeRegistry(sp.GetRequiredService<IDefinitionStore>()))   // SCRUM-1304 (B4): a move refreshes the rollups
            .AddSingleton<INamedFunction, WriteDepartment>()
            .AddSingleton<INamedFunction, Refuse>()
            .BuildServiceProvider();
        var id = await sql.ScalarIntAsync("INSERT INTO [stock].[count] ([title], [stage]) VALUES (N'Bin 4', N'counted'); SELECT CAST(SCOPE_IDENTITY() AS int);");

        var moved = await ModelFlows.MoveAsync(services, ModelRecords.Parse("stock", "count", ModelPayload), id, "post", null,
            new ActionInvocation(new Dictionary<string, string?>(), "en", ["Stock.Clerk"], "stock.clerk"), default);

        Assert.Equal("The ledger is closed.", moved.FormError!.Resolve(System.Globalization.CultureInfo.GetCultureInfo("en")));
        Assert.Equal(1, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [stock].[count] WHERE [id] = @id AND [stage] = N'counted'", ("@id", id)));
        Assert.Equal(0, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [dbo].[Departments] WHERE [Code] = N'TXP'"));
    }
}
