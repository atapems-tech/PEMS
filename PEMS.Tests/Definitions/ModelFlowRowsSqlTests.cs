using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Grids;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1548, heavy: a record whose statuses and steps are rows of its work space, and the workflow a detail page shows of it, on a throwaway SQL Server database with the history table.
/// Synthetic slugs only.
/// </summary>
public sealed class ModelFlowRowsSqlTests
{
    private static string Model(params string[] fields) => $$"""{ "fields": [ {{string.Join(", ", fields)}} ] }""";

    private static string Field(string slug, string type) => $$"""{ "slug": "{{slug}}", "type": "{{type}}", "title": { "fa": "فیلد", "en": "Field" } }""";

    private static string Lookup(string slug, string model) => $$"""{ "slug": "{{slug}}", "type": "lookup", "target": "@module.{{model}}", "title": { "fa": "ردیف", "en": "Row" } }""";

    private const string Flow = """
        { "slug": "item", "model": "item",
          "rows": { "scope": "space",
                    "statuses": { "model": "@module.status", "match": { "space": "space" }, "title": "name", "active": "shown", "order": "place",
                                  "initial": { "category": "ToDo" }, "final": { "category": "Done" } },
                    "transitions": { "model": "@module.step", "match": { "space": "space" }, "from": "from-status", "to": "to-status" },
                    "field": "work-status",
                    "mirror": { "field": "status", "by": "category", "values": { "ToDo": "pending", "InProgress": "in-progress", "Done": "completed" } },
                    "onFinal": [ { "kind": "set-field", "field": "completed-date", "value": "now()" } ], "onReopen": [ { "kind": "set-field", "field": "completed-date", "value": null } ] },
          "statuses": [ { "slug": "pending", "title": { "fa": "در انتظار", "en": "Pending" }, "initial": true }, { "slug": "in-progress", "title": { "fa": "در جریان", "en": "In progress" } },
                        { "slug": "completed", "title": { "fa": "انجام‌شده", "en": "Completed" }, "final": true } ],
          "transitions": [ { "slug": "start", "title": { "fa": "شروع", "en": "Start" }, "from": ["pending"], "to": "in-progress" },
                           { "slug": "finish", "title": { "fa": "پایان", "en": "Finish" }, "from": ["in-progress"], "to": "completed" } ] }
        """;

    [Fact]
    public async Task A_record_moves_between_the_status_rows_of_its_space_and_its_page_shows_them()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using (var db = sql.NewContext())
        {
            var history = ModelTable.From(AdminModule.ShippedModels().Single(d => d.Key == "admin.workflow-history"))!;
            foreach (var statement in new[] { ModelSql.EnsureSchema("admin"), ModelSql.CreateTable(history) }) await db.Database.ExecuteSqlRawAsync(statement);
        }
        await using var h = await ModelSqlHarness.StartAsync(() => sql.NewContext(), ("space", Model(Field("name", "text"))),
            ("status", Model(Lookup("space", "space"), Field("name", "text"), Field("category", "text"), Field("shown", "bool"), Field("place", "number"))),
            ("step", Model(Lookup("space", "space"), Lookup("from-status", "status"), Lookup("to-status", "status"))),
            ("item", Model(Field("name", "text"), Lookup("space", "space"), Lookup("work-status", "status"), Field("status", "status"), Field("completed-date", "datetime"))));
        h.Workflow("item", Flow);
        var (space, empty) = (await h.AddAsync("space", ("name", "First")), await h.AddAsync("space", ("name", "Second")));
        Task<string> StatusAsync(string of, string name, string category, string shown, string place)
            => h.AddAsync("status", ("space", of), ("name", name), ("category", category), ("shown", shown), ("place", place));
        var done = await StatusAsync(space, "Done", "Done", "true", "4");
        var doing = await StatusAsync(space, "Doing", "InProgress", "true", "3");
        var todo = await StatusAsync(space, "To do", "ToDo", "true", "2");
        await StatusAsync(space, "Old start", "ToDo", "false", "1");
        await StatusAsync(empty, "Doing", "InProgress", "true", "1");
        foreach (var (from, to) in new[] { (todo, doing), (doing, done), (done, doing) }) await h.AddAsync("step", ("space", space), ("from-status", from), ("to-status", to));

        // a new record starts in the first status of its space that is in use
        var id = await h.AddAsync("item", ("name", "Scoped"), ("space", space));
        Assert.Equal([todo], await h.ColumnAsync("item", "work-status"));
        Assert.Equal(["pending"], await h.ColumnAsync("item", "status"));
        var refused = await h.CreateAsync("item", new JsonObject { ["name"] = "name", ["space"] = "space" }, new Dictionary<string, string?> { ["name"] = "Nowhere", ["space"] = empty });
        Assert.Equal(ModelFlowRows.NoInitial.Resolve(CultureInfo.GetCultureInfo("en")), refused.FormError!.Resolve(CultureInfo.GetCultureInfo("en")));
        Assert.Equal(["Scoped"], await h.ColumnAsync("item", "name"));

        var provider = new ModelWorkflowProvider(h.Scopes);
        async Task<List<Dictionary<string, object?>>> PartAsync(string of, string part)
            => (await provider.QueryAsync(new GridDataRequest(GridRequest.FromQuery([new("f.id", of), new("f.part", part)]), "en", ["Tester"], "tester",
                new Dictionary<string, string?> { ["model"] = h.Key("item") }), default)).Items.Select(GridRows.Of).ToList();
        Task<ActionOutcome> MoveAsync(string name, string value) => h.RunAsync(new WorkflowTransitionAction(h.Scopes), new JsonObject { ["model"] = h.Key("item") },
            new Dictionary<string, string?> { ["id"] = id, [name] = value });
        var offered = Assert.Single(await PartAsync(id, "actions"));
        Assert.Equal(($"s{todo}-s{doing}", true, "Doing"), ((string)offered["actionType"]!, (bool)offered["allowed"]!, (string)offered["target"]!));

        Assert.False((await MoveAsync("transition", $"s{todo}-s{done}")).Ok);   // the space has no such step
        Assert.Equal([todo], await h.ColumnAsync("item", "work-status"));
        Assert.True((await MoveAsync("transition", $"s{todo}-s{doing}")).Ok);
        Assert.Equal(["in-progress"], await h.ColumnAsync("item", "status"));
        Assert.Equal([null], await h.ColumnAsync("item", "completed-date"));
        Assert.True((await MoveAsync("to", done)).Ok);
        Assert.Equal(["completed"], await h.ColumnAsync("item", "status"));
        Assert.NotNull(Assert.Single(await h.ColumnAsync("item", "completed-date")));
        Assert.True((await MoveAsync("to", doing)).Ok);   // opened again
        Assert.Equal([null], await h.ColumnAsync("item", "completed-date"));

        Assert.Equal([("To do", "done"), ("Doing", "current"), ("Done", "done")], (await PartAsync(id, "stages")).Select(r => ((string)r["label"]!, (string)r["state"]!)));
        var told = await PartAsync(id, "history");
        Assert.Equal(4, told.Count);   // the start and three steps, the newest first
        Assert.Equal(["Doing", "Done", "Doing"], told.Take(3).Select(r => (string)r["title"]!));

        // a record without a space keeps the statuses of the flow itself
        var plain = await h.AddAsync("item", ("name", "Plain"));
        Assert.Equal([doing, null], await h.ColumnAsync("item", "work-status"));
        Assert.Equal("start", Assert.Single(await PartAsync(plain, "actions"))["actionType"]);
        Assert.Empty(await PartAsync("2000000000", "instance"));
        await Assert.ThrowsAsync<GridQueryException>(() => PartAsync(id, "other"));
    }
}
