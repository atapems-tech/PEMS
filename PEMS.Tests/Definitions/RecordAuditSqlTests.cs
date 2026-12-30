using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Grids;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250, heavy: every write of the record engine leaves its audit row on SQL Server (create, update, a computed total, a flow step, toggle, delete), and a write that is undone leaves none.
/// </summary>
public sealed class RecordAuditSqlTests
{
    private const string Order = """
        { "fields": [
            { "slug": "subject", "type": "text", "maxLength": 120, "title": { "fa": "موضوع", "en": "Subject" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } },
            { "slug": "lines", "type": "number", "title": { "fa": "ردیف‌ها", "en": "Lines" }, "rollup": { "model": "@module.line", "parent": "order", "measure": "count" } } ] }
        """;

    private const string Line = """
        { "fields": [
            { "slug": "order", "type": "lookup", "target": "@module.order", "title": { "fa": "سفارش", "en": "Order" } },
            { "slug": "code", "type": "text", "maxLength": 30, "unique": true, "title": { "fa": "کد", "en": "Code" } } ] }
        """;

    private const string Flow = """
        { "slug": "order",
          "statuses": [
            { "slug": "open", "title": { "en": "Open", "fa": "باز" }, "initial": true },
            { "slug": "done", "title": { "en": "Done", "fa": "انجام‌شده" }, "final": true } ],
          "transitions": [ { "slug": "finish", "title": { "en": "Finish", "fa": "پایان" }, "from": [ "open" ], "to": "done",
            "effects": [ { "kind": "create-record", "model": "@module.line", "values": { "code": "'FIXED'" } } ] } ] }
        """;

    private static Dictionary<string, string?> Values(params (string Name, string? Value)[] values) => values.ToDictionary(v => v.Name, v => v.Value, StringComparer.Ordinal);

    private static async Task<List<string>> LogAsync(ModelSqlHarness h, string model, string id)
    {
        await using var db = PemsDbContextFactory.CreateSqlServerOrThrow();
        var entity = h.Key(model);
        return await db.AuditLogs.AsNoTracking().Where(a => a.EntityName == entity && a.EntityKeyValue == id).OrderBy(a => a.AuditLogId)
            .Select(a => a.UserName + " " + a.Action + " " + (a.ChangedFieldsSummary ?? "-")).ToListAsync();
    }

    private static async Task ForgetAsync(ModelSqlHarness h)
    {
        await using var db = PemsDbContextFactory.CreateSqlServerOrThrow();
        var prefix = h.Module + ".";
        await db.AuditLogs.Where(a => EF.Functions.Like(a.EntityName, prefix + "%")).ExecuteDeleteAsync();
    }

    [Fact]
    public async Task Each_write_leaves_one_audit_row_and_an_undone_write_none()
    {
        await using var h = await ModelSqlHarness.StartAsync(("order", Order), ("line", Line));
        h.Workflow("order", Flow);
        try { await RunAsync(h); }
        finally { await ForgetAsync(h); }
    }

    private static async Task RunAsync(ModelSqlHarness h)
    {
        var subject = new JsonObject { ["subject"] = "subject" };
        Task<ActionOutcome> Move(string order) => h.RunAsync(new WorkflowTransitionAction(h.Scopes), new JsonObject { ["model"] = h.Key("order") }, Values(("id", order), ("transition", "finish")));

        var id = (await h.CreateAsync("order", subject, Values(("subject", "Pump")))).Returned!["id"]!;
        Assert.True((await h.UpdateAsync("order", subject, Values(("id", id), ("subject", "Valve")))).Ok);
        Assert.True((await h.UpdateAsync("order", subject, Values(("id", id), ("subject", "Valve")))).Ok);   // the same value again: no row
        var line = (await h.CreateAsync("line", new JsonObject { ["order"] = "order", ["code"] = "code" }, Values(("order", id), ("code", "L1")))).Returned!["id"]!;
        Assert.True((await Move(id)).Ok);
        Assert.True((await h.RunAsync(new RecordToggleAction(h.Scopes), new JsonObject { ["model"] = h.Key("order") }, Values(("id", id)))).Ok);
        Assert.Equal(["tester Insert -", "tester Update subject: Pump -> Valve", "tester Update lines: 0 -> 1", "tester Update stage: open -> done", "tester Update lines: 1 -> 2", "tester Update is-active: True -> False"], await LogAsync(h, "order", id));

        // the second page of the history shows the older rows, and the total counts them all
        var history = new GridDataRequest(new GridRequest(2, 4, [], [new GridFilter("id", "eq", id)], null), "en", ["Tester"], "tester", new Dictionary<string, string?> { ["model"] = h.Key("order") });
        var (older, total) = await new RecordAuditProvider(h.Scopes).QueryAsync(history, CancellationToken.None);
        Assert.Equal(6, total);
        Assert.Equal(["subject: Pump -> Valve", null], older.Select(r => GridRows.Of(r)["changes"] as string));

        Assert.True((await h.RunAsync(new RecordDeleteAction(h.Scopes), new JsonObject { ["model"] = h.Key("line") }, Values(("id", line)))).Ok);
        Assert.Equal(["tester Insert -", "tester Delete -"], await LogAsync(h, "line", line));

        // the step creates a second FIXED line, which is refused: the status move and its audit row are undone together
        var second = (await h.CreateAsync("order", subject, Values(("subject", "Motor")))).Returned!["id"]!;
        Assert.False((await Move(second)).Ok);
        Assert.Equal(["tester Insert -"], await LogAsync(h, "order", second));
    }
}
