using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1294 (IB1b of SCRUM-1250, E2-B), heavy: <c>workflow.move</c> over a real model table and the workflow history on a throwaway SQL Server database. Written now, run with the heavy tier
/// after R17. Synthetic slugs only.
/// </summary>
public sealed class ModelViewsSqlTests
{
    private const string ModelPayload = """
        { "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "status", "type": "status", "title": { "fa": "وضعیت", "en": "Status" } } ] }
        """;

    private const string Workflow = """
        { "slug": "desk", "model": "ticket",
          "statuses": [
            { "slug": "open", "title": { "en": "Open", "fa": "باز" }, "initial": true },
            { "slug": "doing", "title": { "en": "In progress", "fa": "در حال انجام" } },
            { "slug": "closed", "title": { "en": "Closed", "fa": "بسته" }, "final": true } ],
          "transitions": [
            { "slug": "start", "from": [ "open" ], "to": "doing" },
            { "slug": "close", "from": [ "doing" ], "to": "closed" } ] }
        """;

    private static async Task<(RecordType Type, int Ticket, IServiceProvider Services)> SeedAsync(DisposableSqlDatabase sql, PEMSDbContext db)
    {
        var history = ModelTable.From(AdminModule.ShippedModels().Single(d => d.Key == "admin.workflow-history"))!;
        var ticket = ModelTable.Parse("desk", "ticket", JsonNode.Parse(ModelPayload)!.AsObject());
        if (await sql.ScalarIntAsync("SELECT COUNT(*) FROM sys.tables WHERE [name] = N'workflow-history' AND SCHEMA_NAME([schema_id]) = N'admin'") == 0)
            foreach (var statement in new[] { ModelSql.EnsureSchema("admin"), ModelSql.CreateTable(history) }) await db.Database.ExecuteSqlRawAsync(statement);
        foreach (var statement in new[] { ModelSql.EnsureSchema("desk"), ModelSql.CreateTable(ticket) }) await db.Database.ExecuteSqlRawAsync(statement);

        var type = ModelRecords.Parse("desk", "ticket", ModelPayload);
        var flow = ModelFlow.Parse("desk.ticket", Workflow)!;
        var id = await sql.ScalarIntAsync("INSERT INTO [desk].[ticket] ([title], [status], [created-by]) VALUES (N'Printer', N'open', N'desk.agent'); SELECT CAST(SCOPE_IDENTITY() AS int);");
        var services = new ServiceCollection()
            .AddSingleton(db)
            .AddSingleton<IDefinitionStore>(new StubDefinitionStore(new PublishedDefinition("workflow", "desk.ticket", "core", 1, Workflow, "w1")))
            .AddSingleton<IDefinitionAccess>(new OpenDefinitionAccess())
            .AddSingleton(sp => new RecordTypeRegistry(sp.GetRequiredService<IDefinitionStore>()))   // SCRUM-1304 (B4): a move refreshes the rollups
            .BuildServiceProvider();
        // SCRUM-1304: the start takes the services (a responsible status resolves its candidates) and the row
        await ModelFlows.StartedAsync(services, db, flow, type, new Dictionary<string, object?> { ["id"] = id, ["title"] = "Printer", ["status"] = "open" },
            new ActionInvocation(new Dictionary<string, string?>(), "en", [], "desk.agent"), default);
        return (type, id, services);
    }

    private static ActionInvocation Drop(int id, string to, string? version)
        => new(new Dictionary<string, string?> { ["id"] = id.ToString(CultureInfo.InvariantCulture), ["to"] = to, ["version"] = version }, "en", ["Desk.Agent"], "desk.agent");

    private static async Task<string?> VersionAsync(DisposableSqlDatabase sql, int id)
        => ModelViews.Version((await sql.QueryAsync("SELECT [row-version] FROM [desk].[ticket] WHERE [id] = @id", r => (byte[])r[0], ("@id", (object)id))).Single());

    [Fact]
    public async Task A_drop_moves_the_record_and_writes_history()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        await using var db = sql.NewContext();
        var (type, id, services) = await SeedAsync(sql, db);

        var loaded = await VersionAsync(sql, id);
        var moved = await ModelViews.WorkflowMoveAsync(services, type, Drop(id, "doing", loaded), default);
        Assert.True(moved.Ok);
        Assert.Equal("doing", moved.Returned!["status"]);
        Assert.Equal(1, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [desk].[ticket] WHERE [id] = @id AND [status] = N'doing'", ("@id", id)));
        var history = await sql.QueryAsync("SELECT [transition], [from-status], [to-status] FROM [admin].[workflow-history] WHERE [module] = N'desk' AND [model] = N'ticket' AND [record] = @id ORDER BY [id];",
            r => (r.IsDBNull(0) ? null : r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1), r.GetString(2)), ("@id", (object)id));
        Assert.Equal(new (string?, string?, string)[] { (null, null, "open"), ("start", "open", "doing") }, history);

        // the card the board still shows carries the old version: the next drop is refused as stale and nothing moves
        var stale = await ModelViews.WorkflowMoveAsync(services, type, Drop(id, "closed", loaded), default);
        Assert.False(stale.Ok);
        Assert.Equal("The record was changed meanwhile; reload and try again.", stale.FormError!.Resolve(CultureInfo.GetCultureInfo("en")));
        Assert.Equal(1, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [desk].[ticket] WHERE [id] = @id AND [status] = N'doing'", ("@id", id)));

        // a drop where no transition leads is refused with the board's text
        var nowhere = await ModelViews.WorkflowMoveAsync(services, type, Drop(id, "open", await VersionAsync(sql, id)), default);
        Assert.Equal("Only allowed transitions are accepted.", nowhere.FormError!.Resolve(CultureInfo.GetCultureInfo("en")));
    }

    // ---- SCRUM-1294 (IB1c): view.move over a real model table (ModelSqlHarness)

    private const string Job = """
        { "titleField": "title",
          "fields": [
            { "slug": "title", "type": "text", "maxLength": 100, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "state", "type": "text", "maxLength": 20, "title": { "fa": "مرحله", "en": "State" } },
            { "slug": "planned-start", "type": "datetime", "title": { "fa": "شروع", "en": "Start" } },
            { "slug": "planned-finish", "type": "datetime", "title": { "fa": "پایان", "en": "Finish" } } ] }
        """;

    [Fact]
    public async Task A_day_move_writes_start_and_end_and_a_stale_or_guarded_move_writes_nothing()
    {
        await using var h = await ModelSqlHarness.StartAsync(("job", Job));
        var map = new JsonObject { ["title"] = "title", ["state"] = "state", ["planned-start"] = "planned-start", ["planned-finish"] = "planned-finish" };
        foreach (var state in new[] { "assigned", "closed" })
            Assert.True((await h.CreateAsync("job", map, new Dictionary<string, string?>
                { ["title"] = "Pump service", ["state"] = state, ["planned-start"] = "2026-03-02T08:30:00", ["planned-finish"] = "2026-03-02T12:00:00" })).Ok);
        var ids = await h.ColumnAsync("job", "id");
        var move = JsonNode.Parse($$"""
            { "recordType": "{{h.Key("job")}}", "start": "planned-start", "end": "planned-finish", "mode": "day",
              "deny": [ { "when": "row.state != 'assigned'", "message": { "en": "Scheduling is only allowed during Preparation / Assignment.", "fa": "زمان‌بندی فقط در مرحله‌ی آماده‌سازی/تخصیص مجاز است." } } ] }
            """)!.AsObject();
        Dictionary<string, string?> Drop(string id, string? version = null) => new() { ["id"] = id, ["date"] = "2026-03-04", ["version"] = version };

        // the binding test: a stale version is refused and nothing is written
        var stale = await h.RunAsync(new ViewMoveAction(h.Scopes), move, Drop(ids[0]!, "00"));
        Assert.False(stale.Ok);
        Assert.StartsWith("2026-03-02 08:30", (await h.ColumnAsync("job", "planned-start"))[0]);

        // a holding rule of deny refuses with its message
        var guarded = await h.RunAsync(new ViewMoveAction(h.Scopes), move, Drop(ids[1]!));
        Assert.Equal("Scheduling is only allowed during Preparation / Assignment.", DefaultTexts.In(guarded.FormError!, "en"));
        Assert.StartsWith("2026-03-02 08:30", (await h.ColumnAsync("job", "planned-start"))[1]);

        // the day move keeps the time of day and the duration
        Assert.True((await h.RunAsync(new ViewMoveAction(h.Scopes), move, Drop(ids[0]!))).Ok);
        Assert.StartsWith("2026-03-04 08:30", (await h.ColumnAsync("job", "planned-start"))[0]);
        Assert.StartsWith("2026-03-04 12:00", (await h.ColumnAsync("job", "planned-finish"))[0]);
    }

    // ---- SCRUM-1294 (IB5): the upload button of an attachments view creates a file row of the record shown

    private const string Desk = """{ "titleField": "subject", "fields": [ { "slug": "subject", "type": "text", "maxLength": 200, "title": { "fa": "موضوع", "en": "Subject" } } ] }""";

    private const string DeskFile = """
        { "titleField": "name", "fields": [
            { "slug": "name", "type": "text", "maxLength": 200, "title": { "fa": "نام", "en": "Name" } },
            { "slug": "owner", "type": "reference", "targets": ["@module.desk"], "title": { "fa": "مالک", "en": "Owner" } } ] }
        """;

    [Fact]
    public async Task An_upload_sets_the_owner_to_the_record()
    {
        await using var h = await ModelSqlHarness.StartAsync(("desk", Desk), ("desk-file", DeskFile));
        var created = await h.CreateAsync("desk", new JsonObject { ["subject"] = "subject" }, new Dictionary<string, string?> { ["subject"] = "synthetic" });
        var id = Convert.ToString(created.Returned!["id"], CultureInfo.InvariantCulture)!;

        // the button of the record's attachments view: the file model's create form, the owner preset in the address
        var desk = ModelInfo.From(new PublishedDefinition("model", h.Key("desk"), "core", 1, Desk, "h", """{ "fa": "میز", "en": "Desk" }"""))!;
        var view = new JsonObject { ["kind"] = "attachments", ["model"] = h.Key("desk-file"), ["owner"] = "owner", ["name"] = "name" };
        var href = (string)ScreenViews.UploadButton(desk, view)!["inputs"]!["href"]!;
        var (path, query) = href.Split('?') is [var p, var q] ? (p, q) : throw new InvalidOperationException(href);
        Assert.Equal("/" + h.Module + "/desk-file/new", path);
        var (field, preset) = query.Split('=') is [var f, var v] ? (Uri.UnescapeDataString(f), Uri.UnescapeDataString(v.Replace("{{params.id|url}}", id, StringComparison.Ordinal))) : throw new InvalidOperationException(query);
        Assert.Equal(("owner", h.Key("desk") + "/" + id), (field, preset));

        // the form posts the preset owner (a hidden field of the derived form, SCRUM-1302): the row belongs to the record
        var map = new JsonObject { ["name"] = "name", ["owner"] = "owner" };
        Assert.True((await h.CreateAsync("desk-file", map, new Dictionary<string, string?> { ["name"] = "a1.pdf", [field] = preset })).Ok);
        Assert.Equal([preset], await h.ColumnAsync("desk-file", "owner"));

        // an owner that is not a record the user may change is refused on its field and writes nothing
        var refused = await h.CreateAsync("desk-file", map, new Dictionary<string, string?> { ["name"] = "b1.pdf", [field] = h.Key("desk") + "/999999" });
        Assert.False(refused.Ok);
        Assert.Equal("owner", Assert.Single(refused.FieldErrors!).Key);
        Assert.Equal([preset], await h.ColumnAsync("desk-file", "owner"));
    }

    /// <summary>SCRUM-1384: the files of a record are read a page at a time to the last one, each once, and only its own.</summary>
    [Fact]
    public async Task The_files_of_a_record_are_read_to_the_last_one()
    {
        await using var h = await ModelSqlHarness.StartAsync(("desk", Desk), ("desk-file", DeskFile));
        h.Grid("desk-file", "name", "owner");
        using var scope = h.Scopes.CreateScope();
        var (own, other) = (h.Key("desk") + "/1", h.Key("desk") + "/2");
        await scope.ServiceProvider.GetRequiredService<PEMSDbContext>().Database.ExecuteSqlRawAsync($"""
            INSERT INTO {ModelSql.Table(h.Module, "desk-file")} ([name], [owner])
            SELECT TOP (1201) N'a.pdf', @p0 FROM sys.all_objects a CROSS JOIN sys.all_objects b;
            INSERT INTO {ModelSql.Table(h.Module, "desk-file")} ([name], [owner]) VALUES (N'b.pdf', @p1);
            """, own, other);

        var (_, rows) = await ModelViews.OwnedRowsAsync(h.Scopes, scope.ServiceProvider, h.Key("desk-file"), "owner", own, "en", ["Tester"], "tester", default);
        Assert.Equal(1201, rows.Select(r => r["id"]).Distinct().Count());
        Assert.Equal(1201, rows.Count);
        Assert.All(rows, r => Assert.Equal("a.pdf", r["name"]));
    }
}
