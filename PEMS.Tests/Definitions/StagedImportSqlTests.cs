using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Imports;
using PEMS.Application.Interfaces;
using PEMS.Application.Uploads;
using PEMS.Persistence.Context;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using Xunit;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1305 (E2-A, IA3), heavy: the staged import v2 on SQL Server: stage, commit (one transaction), reject and discard of a throwaway model, with the shared staged-import tables
/// brought up to the v2 fields. Written with the item, run after R17 (the runner leaves SQL classes out of the light tiers). Synthetic rows only.
/// </summary>
public sealed class StagedImportSqlTests
{
    private const string Tool = """
        { "titleField": "name",
          "fields": [
            { "slug": "tag", "type": "text", "maxLength": 40, "title": { "fa": "برچسب", "en": "Tag" } },
            { "slug": "name", "type": "text", "maxLength": 100, "required": true, "title": { "fa": "نام", "en": "Name" } },
            { "slug": "description", "type": "text", "maxLength": 200, "title": { "fa": "شرح", "en": "Description" } },
            { "slug": "type", "type": "text", "maxLength": 40, "title": { "fa": "نوع", "en": "Type" } },
            { "slug": "area", "type": "text", "maxLength": 40, "title": { "fa": "ناحیه", "en": "Area" } },
            { "slug": "pid", "type": "text", "maxLength": 40, "title": { "fa": "نقشه", "en": "Drawing" } },
            { "slug": "manufacturer", "type": "text", "maxLength": 100, "title": { "fa": "سازنده", "en": "Manufacturer" } },
            { "slug": "parent-code", "type": "text", "maxLength": 40, "title": { "fa": "کد والد", "en": "Parent code" } },
            { "slug": "parent", "type": "number", "title": { "fa": "والد", "en": "Parent" } } ] }
        """;

    private const string Columns = """
        "columns": { "Tag": "tag", "Name": "name", "Description": "description", "Type": "type", "Area": "area", "Pid": "pid", "Manufacturer": "manufacturer" }
        """;

    [Fact]
    public async Task An_upsert_profile_creates_and_updates_by_tag_and_description()
    {
        await using var h = await StagedImportSqlHarness.StartAsync(Tool);
        await h.InsertAsync(("tag", "T1"), ("description", "Pump"), ("name", "Old name"));
        var p = h.Profile(Columns + """, "identityKey": ["tag", "description"], "existing": "update" """);

        var batch = await h.StageAsync(p, "Tag,Name,Description\nT1,New name,Pump\nT2,Second,Valve\nT1,Third,Motor\n");
        var commit = await h.CommitAsync(p, batch);

        Assert.True(commit.Ok);
        Assert.Equal(("1", "2"), (commit.Returned!["updated"], commit.Returned["created"]));
        Assert.Equal(["New name", "Second", "Third"], await h.ColumnAsync("name"));
    }

    [Fact]
    public async Task A_two_pass_commit_links_children_to_their_new_parent()
    {
        await using var h = await StagedImportSqlHarness.StartAsync(Tool);
        var p = h.Profile(Columns + """
            , "identityKey": ["tag"], "split": { "field": "tag", "separators": [","], "parent": { "tag": "{area}", "name": "{area}" }, "link": "parent-code" },
              "commit": { "parentKey": "parent" }
            """);

        var batch = await h.StageAsync(p, "Tag,Name,Area\n\"A1,A2\",Pump,Unit 85\n");
        Assert.True((await h.CommitAsync(p, batch)).Ok);

        var ids = await h.ColumnAsync("id");
        Assert.Equal(["Unit 85", "A1", "A2"], await h.ColumnAsync("tag"));
        Assert.Equal([null, ids[0], ids[0]], await h.ColumnAsync("parent"));   // the children carry the id of the parent written in the same commit
    }

    [Fact]
    public async Task Commit_skips_rows_written_to_the_target_since_staging()
    {
        await using var h = await StagedImportSqlHarness.StartAsync(Tool);
        var p = h.Profile(Columns + """, "identityKey": ["tag"] """);
        var batch = await h.StageAsync(p, "Tag,Name\nT1,One\nT2,Two\n");
        await h.InsertAsync(("tag", "T1"), ("name", "Written meanwhile"));

        var commit = await h.CommitAsync(p, batch);

        Assert.Equal(("1", "1"), (commit.Returned!["committed"], commit.Returned["skipped"]));
        Assert.Equal(["Written meanwhile", "Two"], await h.ColumnAsync("name"));
    }

    [Fact]
    public async Task All_or_nothing_writes_nothing_when_one_row_fails()
    {
        await using var h = await StagedImportSqlHarness.StartAsync(Tool);
        var p = h.Profile(Columns + """, "identityKey": ["tag"], "commit": { "mode": "all-or-nothing" } """);
        var batch = await h.StageAsync(p, "Tag,Name\nT1,One\nT2,\nT3,Three\n");   // T2 has no name

        Assert.False((await h.CommitAsync(p, batch)).Ok);
        Assert.Empty(await h.ColumnAsync("id"));
        Assert.Equal("Staged", await h.BatchAsync(batch, "status"));
    }

    [Fact]
    public async Task A_partial_commit_leaves_the_batch_in_review_and_reject_closes_rows()
    {
        await using var h = await StagedImportSqlHarness.StartAsync(Tool);
        var p = h.Profile(Columns + """, "identityKey": ["tag"], "commit": { "partial": true } """);
        var batch = await h.StageAsync(p, "Tag,Name\nT1,One\nT2,Two\nT3,Three\n");
        var rows = await h.StagedIdsAsync(batch);

        Assert.True((await h.CommitAsync(p, batch, ("rows", rows[0]))).Ok);
        Assert.Equal(["One"], await h.ColumnAsync("name"));
        Assert.Equal("InReview", await h.BatchAsync(batch, "status"));
        Assert.False((await h.DiscardAsync(p, batch)).Ok);   // a partly committed batch is not discarded

        var reject = await h.RunAsync(new StagedImportRejectAction(h.Scopes), p, ("id", batch), ("rows", rows[1] + "," + rows[2]));
        Assert.True(reject.Ok);
        Assert.Equal("2", reject.Returned!["rejected"]);
        Assert.Equal("Committed", await h.BatchAsync(batch, "status"));
        Assert.Equal(["Rejected", "Rejected"], (await h.StagedAsync(batch, "decision")).Skip(1));
        Assert.Equal(["One"], await h.ColumnAsync("name"));   // a rejected row is never committed
    }

    [Fact]
    public async Task A_second_commit_creates_nothing()
    {
        await using var h = await StagedImportSqlHarness.StartAsync(Tool);
        var p = h.Profile(Columns + """, "identityKey": ["tag"] """);
        var batch = await h.StageAsync(p, "Tag,Name\nT1,One\nT2,Two\n");

        Assert.True((await h.CommitAsync(p, batch)).Ok);
        var again = await h.CommitAsync(p, batch);

        Assert.True(again.Ok);
        Assert.Equal("0", again.Returned!["committed"]);
        Assert.Equal(2, (await h.ColumnAsync("id")).Count);
    }

    [Fact]
    public async Task Discard_marks_the_batch_and_keeps_its_rows()
    {
        await using var h = await StagedImportSqlHarness.StartAsync(Tool);
        var p = h.Profile(Columns + """, "identityKey": ["tag"] """);
        var batch = await h.StageAsync(p, "Tag,Name\nT1,One\nT2,Two\n");

        Assert.True((await h.DiscardAsync(p, batch)).Ok);

        Assert.Equal("Discarded", await h.BatchAsync(batch, "status"));
        Assert.Equal(2, (await h.StagedIdsAsync(batch)).Count);
        Assert.False((await h.CommitAsync(p, batch)).Ok);
        Assert.Empty(await h.ColumnAsync("id"));
    }

    [Fact]
    public async Task A_failure_in_the_middle_of_a_commit_leaves_no_target_row_and_the_batch_staged()
    {
        await using var h = await StagedImportSqlHarness.StartAsync(Tool);
        var p = h.Profile(Columns + """, "identityKey": ["tag"] """);
        var batch = await h.StageAsync(p, "Tag,Name\nT1,Same\nT2,Same\n");
        await h.ExecuteAsync($"CREATE UNIQUE INDEX [UX_qa_item_name] ON {RecordSql.Quoted(h.Target)} ([name]);");   // the second insert fails in SQL

        await Assert.ThrowsAnyAsync<Exception>(() => h.CommitAsync(p, batch));

        Assert.Empty(await h.ColumnAsync("id"));   // today the first row stayed; the commit is one transaction now
        Assert.Equal("Staged", await h.BatchAsync(batch, "status"));
    }

    [Fact]
    public async Task An_equipment_update_keeps_name_and_type_when_blank_and_clears_area_pid_description_and_manufacturer()
    {
        await using var h = await StagedImportSqlHarness.StartAsync(Tool);
        await h.InsertAsync(("tag", "P-101"), ("name", "Pump"), ("type", "Centrifugal"), ("area", "U85"), ("pid", "D-1"), ("description", "Feed"), ("manufacturer", "Maker"));
        var p = h.Profile(Columns + """, "identityKey": ["tag"], "existing": { "mode": "update", "keepWhenBlank": ["name", "type"] } """);

        var batch = await h.StageAsync(p, "Tag,Name,Type,Area,Pid,Description,Manufacturer\nP-101,,,,,,\n");
        Assert.True((await h.CommitAsync(p, batch)).Ok);

        Assert.Equal(["Pump"], await h.ColumnAsync("name"));
        Assert.Equal(["Centrifugal"], await h.ColumnAsync("type"));
        foreach (var cleared in new[] { "area", "pid", "description", "manufacturer" })
            Assert.Equal([null], await h.ColumnAsync(cleared));
    }

    [Fact]
    public async Task The_error_report_lists_the_rows_of_a_batch_that_are_not_committed()
    {
        await using var h = await StagedImportSqlHarness.StartAsync(Tool);
        var p = h.Profile(Columns + """, "identityKey": ["tag"] """);
        var batch = await h.StageAsync(p, "Tag,Name\nT1,One\nT2,\n");   // T2 has no name

        var report = await h.RunAsync(new StagedImportErrorsAction(h.Scopes), p, ("id", batch));

        Assert.True(report.Ok);
        Assert.Equal($"import-{batch}-errors.xlsx", report.File!.FileName);
        using var wb = new ClosedXML.Excel.XLWorkbook(new MemoryStream(report.File.Bytes));
        var ws = Assert.Single(wb.Worksheets);
        Assert.Equal(2, ws.LastRowUsed()!.RowNumber());   // the header and the one line of T2; the included T1 is not reported
        Assert.Equal("3", ws.Cell(2, 1).GetString());
    }

    [Fact]
    public async Task The_avl_commit_writes_the_same_rows_through_RecordWrites()
    {
        // SCRUM-1305 (IA6): the commit writes through the record write pipeline of a form: the field default and the unique field apply, and a refused row is skipped and counted
        var tool = Tool.Replace("""{ "slug": "name", "type": "text", "maxLength": 100, "required": true,""", """{ "slug": "name", "type": "text", "maxLength": 100, "required": true, "unique": true,""", StringComparison.Ordinal)
            .Replace("""{ "slug": "type", "type": "text", "maxLength": 40,""", """{ "slug": "type", "type": "text", "maxLength": 40, "default": "General",""", StringComparison.Ordinal);
        await using var h = await StagedImportSqlHarness.StartAsync(tool);
        var p = h.Profile(Columns + """, "identityKey": ["tag"] """);
        var batch = await h.StageAsync(p, "Tag,Name\nT1,Same\nT2,Same\nT3,Other\n");

        var commit = await h.CommitAsync(p, batch);

        Assert.True(commit.Ok);
        Assert.Equal(("2", "1"), (commit.Returned!["committed"], commit.Returned["skipped"]));
        Assert.Equal(["Same", "Other"], await h.ColumnAsync("name"));
        var told = await h.StagedAsync(batch, "validation-errors");
        Assert.Null(told[0]);
        Assert.Null(told[2]);
        Assert.False(string.IsNullOrEmpty(told[1]));   // the refused row says why, in the error report too
        Assert.Equal(["General", "General"], await h.ColumnAsync("type"));
        Assert.Equal("Committed", await h.BatchAsync(batch, "status"));
    }

    /// <summary>SCRUM-1514: a row a link makes is a record of its model: it gets the defaults a form gives and is made once for the lines that share it.</summary>
    [Fact]
    public async Task A_row_a_link_makes_gets_the_defaults_of_its_model()
    {
        var tool = Tool.Replace("""{ "slug": "type", "type": "text", "maxLength": 40,""", """{ "slug": "type", "type": "text", "maxLength": 40, "default": "General",""", StringComparison.Ordinal);
        await using var h = await StagedImportSqlHarness.StartAsync(tool);
        var p = h.Profile(Columns + $$""" , "identityKey": ["tag"], "links": [ { "model": "{{h.Target}}", "when": "area", "unique": ["tag"], "values": { "tag": "{area}", "name": "Area {area}" } } ] """);
        var batch = await h.StageAsync(p, "Tag,Name,Area\nT1,One,U1\nT2,Two,U1\n");

        Assert.True((await h.CommitAsync(p, batch)).Ok);

        Assert.Equal(["T1", "T2", "U1"], (await h.ColumnAsync("tag")).Order(StringComparer.Ordinal));
        Assert.Contains("Area U1", await h.ColumnAsync("name"));
        Assert.Equal(["General", "General", "General"], await h.ColumnAsync("type"));
    }

    /// <summary>SCRUM-1548: a new record points to the row its link made or found, what follows a new row is written once, and the record takes values from the rows it points to.</summary>
    [Fact]
    public async Task A_record_takes_its_values_from_the_rows_its_links_and_its_fill_name()
    {
        const string place = """
            { "fields": [ { "slug": "code", "type": "text", "maxLength": 40, "title": { "fa": "کد", "en": "Code" } },
                          { "slug": "name", "type": "text", "maxLength": 100, "title": { "fa": "نام", "en": "Name" } } ] }
            """;
        const string note = """
            { "fields": [ { "slug": "place", "type": "number", "title": { "fa": "محل", "en": "Place" } },
                          { "slug": "text", "type": "text", "maxLength": 100, "title": { "fa": "متن", "en": "Text" } } ] }
            """;
        await using var h = await StagedImportSqlHarness.StartAsync(Tool, ("place", place), ("note", note), ("maker", place));
        await h.InsertIntoAsync("maker", ("code", "pump"), ("name", "Pump works"));
        var p = h.Profile(Columns + $$"""
            , "identityKey": ["tag"],
            "links": [
              { "name": "place", "model": "{{h.Key("place")}}", "when": "area", "unique": ["code"], "values": { "code": "{area}", "name": "Area {area}" }, "into": "parent" },
              { "model": "{{h.Key("note")}}", "ifMade": "place", "values": { "place": "{place}", "text": "New: {area}" } } ],
            "fill": {
              "read": [ { "as": "place", "model": "{{h.Key("place")}}", "id": "values.parent" }, { "as": "maker", "model": "{{h.Key("maker")}}", "where": { "code": "values.type" } } ],
              "set": { "description": "place.name", "manufacturer": "coalesce(maker.name, 'Unknown')" } }
            """);

        Assert.True((await h.CommitAsync(p, await h.StageAsync(p, "Tag,Name,Area,Type\nT1,One,U1,pump\nT2,Two,U1,valve\n"))).Ok);
        Assert.True((await h.CommitAsync(p, await h.StageAsync(p, "Tag,Name,Area,Type\nT3,Three,U1,pump\n"))).Ok);   // the second file finds the place of the first

        Assert.Equal(["U1"], await h.ColumnOfAsync("place", "code"));
        Assert.Equal(["New: U1"], await h.ColumnOfAsync("note", "text"));
        var made = Assert.Single(await h.ColumnOfAsync("place", "id"));
        Assert.Equal([made], await h.ColumnOfAsync("note", "place"));
        Assert.Equal([made, made, made], await h.ColumnAsync("parent"));
        Assert.Equal(["Area U1", "Area U1", "Area U1"], await h.ColumnAsync("description"));
        Assert.Equal(["Pump works", "Unknown", "Pump works"], await h.ColumnAsync("manufacturer"));
    }
}

/// <summary>
/// SCRUM-1305: a throwaway model on the regression database for the heavy staged-import tests, with the shipped staged-import-batch and staged-import-row (their tables made or brought
/// up to the v2 fields), every definition open to the test user, and an in-memory file store.
/// </summary>
internal sealed class StagedImportSqlHarness : IAsyncDisposable
{
    public const string Batches = "core.staged-import-batch", Rows = "core.staged-import-row";

    private readonly List<PublishedDefinition> _definitions = [];
    private readonly ServiceProvider _provider;

    private string Module { get; } = "qa-" + Guid.NewGuid().ToString("N")[..10];
    public string Target => Key("item");
    public string Key(string model) => Module + "." + model;
    public IServiceScopeFactory Scopes => _provider.GetRequiredService<IServiceScopeFactory>();

    private sealed class Store(List<PublishedDefinition> definitions) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(definitions.FirstOrDefault(d => d.Kind == kind && d.Key == key));
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(definitions.Where(d => d.Kind == kind).ToList());
    }

    /// <summary>Every definition open to the test user; SCRUM-1310: or the answer of <see cref="May"/> when a test sets it (the roles that hold a permission).</summary>
    private sealed class Access(StagedImportSqlHarness h) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(h.May(permission, roles));
    }

    /// <summary>SCRUM-1310: whether roles hold a permission (null: no permission needed); every permission by default.</summary>
    public Func<string?, IReadOnlyCollection<string>, bool> May { get; set; } = (_, _) => true;

    private sealed class Guard : IUploadGuard
    {
        public Task<UploadCheckResult> CheckAsync(UploadProfile profile, string? fileName, string? declaredContentType, long length, Func<Stream> openRead, CancellationToken cancellationToken = default)
            => Task.FromResult(UploadCheckResult.Accept(UploadPolicy.SafeFileName(fileName)));
    }

    private sealed class Files : IFileStorageService
    {
        public Task<string> SaveAsync(string logicalFolder, string originalFileName, Stream content) => Task.FromResult(logicalFolder + "/" + Guid.NewGuid().ToString("N"));
        public Task<Stream> OpenReadAsync(string key) => throw new NotSupportedException();
        public Task<bool> ExistsAsync(string key) => Task.FromResult(true);
        public Task DeleteAsync(string key) => Task.CompletedTask;
    }

    private StagedImportSqlHarness()
    {
        var services = new ServiceCollection()
            .AddScoped(_ => PemsDbContextFactory.CreateSqlServerOrThrow())
            .AddSingleton<IDefinitionStore>(new Store(_definitions))
            .AddSingleton<IDefinitionAccess>(new Access(this))
            .AddSingleton<IFileStorageService>(new Files())
            .AddSingleton(EntityCatalog.Default())
            .AddScoped<RecordModelRegistry>();
        foreach (var rowGrant in ShippedKinds.RowGrantSources()) services.AddSingleton(rowGrant);   // SCRUM-1310: who reads the staged batches and rows
        _provider = services.BuildServiceProvider();
    }

    /// <summary>The target, and the other models its links and its fill name.</summary>
    public static async Task<StagedImportSqlHarness> StartAsync(string targetPayload, params (string Slug, string Payload)[] others)
    {
        var h = new StagedImportSqlHarness();
        foreach (var shipped in new[] { Batches, Rows })
            h._definitions.Add(new PublishedDefinition("model", shipped, "core", 1, PEMS.Tests.TestSupport.ShippedDefinitions.Load("model", shipped)["payload"]!.ToJsonString(), "h-" + shipped));
        h._definitions.Add(new PublishedDefinition("model", h.Target, "core", 1, targetPayload, "h-target"));
        foreach (var (slug, payload) in others) h._definitions.Add(new PublishedDefinition("model", h.Key(slug), "core", 1, payload, "h-" + slug));
        using var scope = h.Scopes.CreateScope();
        foreach (var module in new[] { "admin", "core", h.Module })   // the ledger, the staged-import tables, the target
            Assert.Empty(await ModelSchemaApplier.ApplyModuleAsync(scope.ServiceProvider, module, "tester"));
        return h;
    }

    /// <summary>SCRUM-1310: publishes <paramref name="stage"/> as the <c>record.import.stage</c> action <paramref name="key"/> (the import profile the read grant lists).</summary>
    public void PublishStage(string key, JsonObject stage)
        => _definitions.Add(new PublishedDefinition("action", key, "core", 1, new JsonObject { ["kind"] = "handler", ["handler"] = StagedImportStageAction.HandlerKey, ["parameters"] = stage.DeepClone() }.ToJsonString(), "h-" + key));

    /// <summary>The stage parameters of the throwaway target with <paramref name="properties"/> (JSON properties).</summary>
    public JsonObject Profile(string properties)
        => JsonNode.Parse($$"""{ "model": "{{Target}}", "mappingVersion": "qa-v1", {{properties}} }""")!.AsObject();

    public Task<ActionOutcome> RunAsync(IActionHandler handler, JsonObject parameters, params (string Name, string? Value)[] values)
        => RunAsync(handler, parameters, null, values);

    private Task<ActionOutcome> RunAsync(IActionHandler handler, JsonObject parameters, IReadOnlyList<UploadedFile>? files, params (string Name, string? Value)[] values)
        => handler.ExecuteAsync(new ActionInvocation(values.ToDictionary(v => v.Name, v => v.Value, StringComparer.Ordinal), "en", ["Tester"], "tester", (JsonObject)parameters.DeepClone(), Files: files),
            CancellationToken.None);

    /// <summary>Stages <paramref name="csv"/> and answers the batch id.</summary>
    public async Task<string> StageAsync(JsonObject profile, string csv)
    {
        var bytes = Encoding.UTF8.GetBytes(csv);
        var outcome = await RunAsync(new StagedImportStageAction(Scopes, new Guard()), profile, [new UploadedFile("file", "rows.csv", "text/csv", bytes.Length, () => new MemoryStream(bytes))]);
        Assert.True(outcome.Ok);
        return outcome.Returned!["id"]!;
    }

    public Task<ActionOutcome> CommitAsync(JsonObject profile, string batch, params (string Name, string? Value)[] values)
        => RunAsync(new StagedImportCommitAction(Scopes), profile, [("id", batch), .. values]);

    public Task<ActionOutcome> DiscardAsync(JsonObject profile, string batch) => RunAsync(new StagedImportDiscardAction(Scopes), profile, ("id", batch));

    public Task InsertAsync(params (string Field, string? Value)[] values) => InsertIntoAsync("item", values);

    public async Task InsertIntoAsync(string model, params (string Field, string? Value)[] values)
    {
        var type = TypeOf(model);
        var columns = string.Join(", ", values.Select(v => RecordSql.Column(type, v.Field)));
        var texts = string.Join(", ", values.Select((_, i) => "{" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}"));
        using var scope = Scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        await db.Database.ExecuteSqlRawAsync($"INSERT INTO {RecordSql.Quoted(Key(model))} ({columns}, [created-at], [created-by]) VALUES ({texts}, SYSUTCDATETIME(), 'tester');",
            values.Select(v => (object)(v.Value ?? (object)DBNull.Value)).ToArray());
    }

    private RecordModel TypeOf(string model) => ModelRecords.Parse(Module, model, _definitions.Single(d => d.Key == Key(model)).PayloadJson);

    public async Task ExecuteAsync(string sql)
    {
        using var scope = Scopes.CreateScope();
        await scope.ServiceProvider.GetRequiredService<PEMSDbContext>().Database.ExecuteSqlRawAsync(sql);
    }

    /// <summary>The values of one column of the target, in the order of the rows.</summary>
    public Task<IReadOnlyList<string?>> ColumnAsync(string field) => ColumnOfAsync("item", field);

    public Task<IReadOnlyList<string?>> ColumnOfAsync(string model, string field)
        => TextsAsync($"SELECT CAST({RecordSql.Column(TypeOf(model), field)} AS nvarchar(400)) FROM {RecordSql.Quoted(Key(model))} ORDER BY [id];");

    /// <summary>One value of a staged row field, in row order, for the rows of <paramref name="batch"/>.</summary>
    public Task<IReadOnlyList<string?>> StagedAsync(string batch, string field)
        => TextsAsync($"SELECT CAST([{field}] AS nvarchar(400)) FROM {RecordSql.Quoted(Rows)} WHERE [batch] = {int.Parse(batch, System.Globalization.CultureInfo.InvariantCulture)} ORDER BY [row-number], [id];");

    public async Task<IReadOnlyList<string>> StagedIdsAsync(string batch) => (await StagedAsync(batch, "id")).Select(id => id!).ToList();

    public async Task<string?> BatchAsync(string batch, string field)
        => (await TextsAsync($"SELECT CAST([{field}] AS nvarchar(400)) FROM {RecordSql.Quoted(Batches)} WHERE [id] = {int.Parse(batch, System.Globalization.CultureInfo.InvariantCulture)};")).Single();

    private async Task<IReadOnlyList<string?>> TextsAsync(string sql)
    {
        using var scope = Scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        await db.Database.OpenConnectionAsync();
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = sql;
        var values = new List<string?>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) values.Add(reader.IsDBNull(0) ? null : reader.GetString(0));
        return values;
    }

    public async ValueTask DisposeAsync()
    {
        using (var scope = Scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
            var batches = $"SELECT [id] FROM {RecordSql.Quoted(Batches)} WHERE [target-record-type] = {{0}}";
            await db.Database.ExecuteSqlRawAsync($"DELETE FROM {RecordSql.Quoted(Rows)} WHERE [batch] IN ({batches});", Target);
            await db.Database.ExecuteSqlRawAsync($"DELETE FROM {RecordSql.Quoted(Batches)} WHERE [target-record-type] = {{0}};", Target);
            foreach (var model in _definitions.Where(d => d.Kind == "model" && d.Key.StartsWith(Module + ".", StringComparison.Ordinal)))
                await db.Database.ExecuteSqlRawAsync($"DROP TABLE IF EXISTS {RecordSql.Quoted(model.Key)};");
            await db.Database.ExecuteSqlRawAsync($"IF SCHEMA_ID(N'{Module}') IS NOT NULL EXEC(N'DROP SCHEMA {ModelSql.Name(Module)}');");
        }
        await _provider.DisposeAsync();
    }
}
