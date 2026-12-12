using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1304 (E1-B4 of SCRUM-1250), heavy: the effects of a model flow write through the record pipeline (RecordWrites) on SQL Server: a created row that breaks a rule or a unique field undoes
/// the whole step, set-field refreshes the parent's rollup, and a formula reading the status follows the move. Each test makes its own throwaway module (<see cref="ModelSqlHarness"/>). Written
/// now, run with the heavy tier after R17. Synthetic slugs only.
/// </summary>
public sealed class ModelFlowEffectsSqlTests
{
    private const string Request = """
        { "fields": [
            { "slug": "subject", "type": "text", "maxLength": 120, "title": { "fa": "موضوع", "en": "Subject" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } },
            { "slug": "done-flag", "type": "number", "formula": "values.stage == 'done' ? 1 : 0", "title": { "fa": "انجام‌شده", "en": "Done" } },
            { "slug": "total", "type": "decimal", "title": { "fa": "جمع", "en": "Total" },
              "rollup": { "recordType": "@module.line", "parent": "request", "measure": "sum", "field": "amount" } } ] }
        """;

    private const string Line = """
        { "fields": [
            { "slug": "request", "type": "lookup", "target": "@module.request", "title": { "fa": "درخواست", "en": "Request" } },
            { "slug": "amount", "type": "decimal", "title": { "fa": "مبلغ", "en": "Amount" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } } ] }
        """;

    private const string Chore = """
        { "fields": [
            { "slug": "request", "type": "lookup", "target": "@module.request", "title": { "fa": "درخواست", "en": "Request" } },
            { "slug": "code", "type": "text", "maxLength": 30, "unique": true, "title": { "fa": "کد", "en": "Code" } },
            { "slug": "priority", "type": "text", "maxLength": 20, "title": { "fa": "اولویت", "en": "Priority" } } ],
          "rules": [ { "when": "values.priority == 'blocked'", "message": { "fa": "اولویت مسدود پذیرفته نیست.", "en": "A blocked priority is not accepted." } } ] }
        """;

    private static string RequestFlow(string values) => """
        { "slug": "request",
          "statuses": [
            { "slug": "open", "title": { "en": "Open", "fa": "باز" }, "initial": true },
            { "slug": "done", "title": { "en": "Done", "fa": "انجام‌شده" }, "final": true } ],
          "transitions": [
            { "slug": "finish", "title": { "en": "Finish", "fa": "پایان" }, "from": [ "open" ], "to": "done",
              "effects": [ { "kind": "create-record", "model": "@module.task", "values": VALUES } ] } ] }
        """.Replace("VALUES", values, StringComparison.Ordinal);

    private const string LineFlow = """
        { "slug": "line",
          "statuses": [
            { "slug": "draft", "title": { "en": "Draft", "fa": "پیش‌نویس" }, "initial": true },
            { "slug": "priced", "title": { "en": "Priced", "fa": "قیمت‌گذاری‌شده" }, "final": true } ],
          "transitions": [
            { "slug": "price", "title": { "en": "Price", "fa": "قیمت‌گذاری" }, "from": [ "draft" ], "to": "priced",
              "effects": [ { "kind": "set-field", "field": "amount", "value": "40" } ] } ] }
        """;

    private static readonly JsonObject RequestMap = new() { ["subject"] = "subject" };

    private static async Task<string> CreateAsync(ModelSqlHarness h, string subject)
    {
        var created = await h.CreateAsync("request", RequestMap, new Dictionary<string, string?>(StringComparer.Ordinal) { ["subject"] = subject });
        Assert.True(created.Ok);
        return created.Returned!["id"]!;
    }

    private static Task<ActionOutcome> MoveAsync(ModelSqlHarness h, string model, string id, string transition)
        => h.RunAsync(new WorkflowTransitionAction(h.Scopes), new JsonObject { ["recordType"] = h.Key(model) },
            new Dictionary<string, string?>(StringComparer.Ordinal) { ["id"] = id, ["transition"] = transition });

    [Fact]
    public async Task A_created_row_that_breaks_a_rule_undoes_the_whole_step()
    {
        await using var h = await ModelSqlHarness.StartAsync(("request", Request), ("line", Line), ("task", Chore));
        h.Workflow("request", RequestFlow("""{ "priority": "'blocked'" }"""));
        var id = await CreateAsync(h, "Pump");
        var moved = await MoveAsync(h, "request", id, "finish");
        Assert.Equal("A blocked priority is not accepted.", moved.FormError!.Resolve(System.Globalization.CultureInfo.GetCultureInfo("en")));
        Assert.Equal(new[] { "open" }, await h.ColumnAsync("request", "stage"));
        Assert.Empty(await h.ColumnAsync("task", "code"));
    }

    [Fact]
    public async Task A_duplicate_created_row_undoes_the_step()
    {
        await using var h = await ModelSqlHarness.StartAsync(("request", Request), ("line", Line), ("task", Chore));
        h.Workflow("request", RequestFlow("""{ "code": "'FIXED-1'" }"""));
        var first = await CreateAsync(h, "Pump");
        var second = await CreateAsync(h, "Valve");
        Assert.True((await MoveAsync(h, "request", first, "finish")).Ok);
        Assert.False((await MoveAsync(h, "request", second, "finish")).Ok);
        Assert.Equal(new[] { "done", "open" }, await h.ColumnAsync("request", "stage"));
        Assert.Equal(new[] { "FIXED-1" }, await h.ColumnAsync("task", "code"));
    }

    [Fact]
    public async Task A_set_field_refreshes_the_parent_rollup()
    {
        await using var h = await ModelSqlHarness.StartAsync(("request", Request), ("line", Line), ("task", Chore));
        h.Workflow("line", LineFlow);
        var request = await CreateAsync(h, "Pump");
        var line = await h.CreateAsync("line", new JsonObject { ["request"] = "request" }, new Dictionary<string, string?>(StringComparer.Ordinal) { ["request"] = request });
        Assert.True(line.Ok);
        Assert.True((await MoveAsync(h, "line", line.Returned!["id"]!, "price")).Ok);
        Assert.Equal(40m, decimal.Parse((await h.ColumnAsync("request", "total")).Single()!, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task A_formula_reading_the_status_follows_the_move()
    {
        await using var h = await ModelSqlHarness.StartAsync(("request", Request), ("line", Line), ("task", Chore));
        h.Workflow("request", RequestFlow("""{ "priority": "'normal'" }"""));
        var id = await CreateAsync(h, "Pump");
        Assert.Equal(new[] { "0" }, await h.ColumnAsync("request", "done-flag"));
        Assert.True((await MoveAsync(h, "request", id, "finish")).Ok);
        Assert.Equal(new[] { "1" }, await h.ColumnAsync("request", "done-flag"));
    }
}
