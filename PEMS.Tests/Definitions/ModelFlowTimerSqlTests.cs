using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// Heavy: the letters older than the age of the timer are closed by its run, each once; without the setting nothing is. Synthetic names only.
/// </summary>
public sealed class ModelFlowTimerSqlTests
{
    private const string ModelPayload = """
        { "fields": [
            { "slug": "subject", "type": "text", "maxLength": 120, "title": { "fa": "موضوع", "en": "Subject" } },
            { "slug": "sent-on", "type": "datetime", "title": { "fa": "تاریخ ارسال", "en": "Sent on" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } } ] }
        """;

    private const string Workflow = """
        { "slug": "letter", "model": "letter",
          "statuses": [
            { "slug": "sent", "title": { "en": "Sent", "fa": "ارسال‌شده" }, "initial": true },
            { "slug": "closed", "title": { "en": "Closed", "fa": "بسته" }, "final": true } ],
          "transitions": [
            { "slug": "close", "title": { "en": "Close", "fa": "بستن" }, "from": [ "sent" ], "to": "closed", "roles": [ "Letters.Secretary" ] } ],
          "timers": [
            { "where": { "sent-on": { "lt": "param:cutoff" } }, "age": { "setting": "Letters:CloseAfterDays", "unit": "days" }, "transition": "close" } ] }
        """;

    [Fact]
    public async Task The_letters_older_than_the_age_are_closed_once()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using var db = sql.NewContext();
        foreach (var key in new[] { "admin.workflow-history", "admin.workflow-task", "admin.workflow-candidate" })
        {
            var table = ModelTable.From(AdminModule.ShippedModels().Single(d => d.Key == key))!;
            foreach (var statement in new[] { ModelSql.EnsureSchema("admin"), ModelSql.CreateTable(table) }) await db.Database.ExecuteSqlRawAsync(statement);
        }
        foreach (var statement in new[] { ModelSql.EnsureSchema("mail"), ModelSql.CreateTable(ModelTable.Parse("mail", "letter", JsonNode.Parse(ModelPayload)!.AsObject())) })
            await db.Database.ExecuteSqlRawAsync(statement);
        IServiceProvider Services(string? days) => new ServiceCollection()
            .AddSingleton(db)
            .AddSingleton<IDefinitionStore>(new StubDefinitionStore(
                new PublishedDefinition(SlugKinds.Model, "mail.letter", "core", 1, ModelPayload, "m1"),
                new PublishedDefinition(SlugKinds.Workflow, "mail.letter", "core", 1, Workflow, "w1")))
            .AddSingleton<IDefinitionAccess>(new OpenDefinitionAccess())
            .AddSingleton(sp => new RecordModelRegistry(sp.GetRequiredService<IDefinitionStore>()))
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Letters:CloseAfterDays"] = days }).Build())
            .BuildServiceProvider();
        var services = Services("30");
        var type = ModelRecords.Parse("mail", "letter", ModelPayload);
        var now = new DateTime(2026, 12, 24, 5, 0, 0);
        foreach (var age in new[] { 40, 31, 10 })
        {
            var row = new Dictionary<string, object?>(StringComparer.Ordinal) { ["subject"] = "Request for the pump datasheet", ["sent-on"] = now.AddDays(-age) };
            Assert.Null(await RecordWrites.CreateAsync(services, db, type, row, "mail.clerk", ["Mail.Clerk"], null, default));
        }

        Assert.Equal(0, await ModelFlowTimers.RunAsync(Services(null), now, default));
        Assert.Equal(2, await ModelFlowTimers.RunAsync(services, now, default));
        Assert.Equal(0, await ModelFlowTimers.RunAsync(services, now, default));   // closed letters have no such step
        Assert.Equal(1, await ModelFlowTimers.RunAsync(services, now.AddDays(21), default));
    }
}
