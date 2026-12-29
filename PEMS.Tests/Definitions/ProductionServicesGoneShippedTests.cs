using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1, e06): light spec tests over the shipped definitions in place of the deleted production order and run services: the seven models parse on their tables, the three
/// flows carry the status tables the code had (the hold that remembers its status, the guards over the runs and outputs, the order that starts with its first run), and every command of the
/// pages is made of record steps with the permission its operation had. No database.
/// </summary>
public sealed class ProductionServicesGoneShippedTests
{
    private static RecordModel Type(string slug)
        => ModelRecords.Parse("production", slug, ShippedDefinitions.Payload("model", "production." + slug).ToJsonString());

    private static Dictionary<string, JsonObject> Transitions(string flow)
        => ShippedDefinitions.Load("workflow", flow)["payload"]!["transitions"]!.AsArray().ToDictionary(t => t!["slug"]!.GetValue<string>(), t => t!.AsObject());

    // the texts of rules hold quotes and comparison signs: read them as written, not escaped
    private static readonly System.Text.Json.JsonSerializerOptions Plain = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static string[] From(JsonObject transition) => transition["from"]!.AsArray().Select(s => s!.GetValue<string>()).ToArray();

    [Theory]
    [InlineData("order")]
    [InlineData("run")]
    [InlineData("input")]
    [InlineData("output")]
    [InlineData("loss")]
    [InlineData("batch")]
    [InlineData("event")]
    [InlineData("downtime")]
    [InlineData("target")]
    public void The_models_parse_with_their_table(string slug)
        => Assert.NotEmpty(Type(slug).Fields);

    [Fact]
    public void The_order_and_run_services_are_gone()
    {
        var names = typeof(RecordModel).Assembly.GetTypes().Concat(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly.GetTypes()).Select(t => t.Name).ToHashSet();
        foreach (var gone in new[] { "ProductionOrderService", "ProductionRunService", "IProductionOrderService", "IProductionRunService", "ProductionOrderDto", "ProductionRunDto", "ProductionDashboardDto",
                     "ProductionPlanningService", "ProductionRecipeService", "ProductionReads", "ProductionDowntimeService", "ProductionTargetService", "IProductionPlanningService", "IProductionRecipeService" })
            Assert.DoesNotContain(gone, names);
    }

    [Fact]
    public void A_hold_keeps_the_status_it_left_and_a_resume_returns_to_it()
    {
        var t = Transitions("production.order");

        Assert.Equal(new[] { "released" }, From(t["hold"]));
        Assert.Equal(new[] { "in-progress" }, From(t["hold-running"]));
        Assert.Contains("\"value\":\"released\"", t["hold"]["effects"]!.ToJsonString(Plain));
        Assert.Contains("\"value\":\"in-progress\"", t["hold-running"]["effects"]!.ToJsonString(Plain));
        Assert.Equal("released", t["resume"]["to"]!.GetValue<string>());
        Assert.Equal("record['pre-hold-status'] == 'released'", t["resume"]["condition"]!.GetValue<string>());
        Assert.Equal("in-progress", t["resume-running"]["to"]!.GetValue<string>());
        Assert.Equal("record['pre-hold-status'] == 'in-progress'", t["resume-running"]["condition"]!.GetValue<string>());
    }

    [Fact]
    public void An_order_is_not_cancelled_with_an_active_run_nor_completed_with_an_unfinished_one()
    {
        var t = Transitions("production.order");

        Assert.Equal(new[] { "draft", "planned", "released", "on-hold" }, From(t["cancel"]));
        Assert.Contains("\"in\":[\"in-progress\",\"paused\"]", t["cancel"]["guards"]!.ToJsonString(Plain));
        Assert.Equal(new[] { "in-progress" }, From(t["complete"]));
        Assert.Contains("\"in\":[\"planned\",\"in-progress\",\"paused\",\"on-hold\"]", t["complete"]["guards"]!.ToJsonString(Plain));
        Assert.Equal(new[] { "planned", "on-hold" }, From(t["release"]));
        Assert.Equal(new[] { "completed" }, From(t["close"]));
    }

    [Fact]
    public void The_start_of_a_run_needs_an_open_order_and_moves_a_released_order_on()
    {
        var start = Transitions("production.run")["start"];
        var effects = start["effects"]!.ToJsonString(Plain);

        Assert.Equal(new[] { "planned" }, From(start));
        Assert.Contains("lookups.order.status", start["guards"]!.ToJsonString(Plain));
        Assert.Contains("\"model\":\"production.order\"", effects);
        Assert.Contains("\"transition\":\"start\"", effects);
        Assert.Contains("\"where\":{\"status\":\"released\"}", effects);
        Assert.Equal(new[] { "released" }, From(Transitions("production.order")["start"]));
    }

    [Fact]
    public void A_run_without_an_output_is_not_completed_and_the_run_table_is_the_one_the_code_had()
    {
        var t = Transitions("production.run");

        Assert.Contains("counts.outputs == 0", t["complete"]["guards"]!.ToJsonString(Plain));
        Assert.Equal(new[] { "paused", "on-hold" }, From(t["resume"]));
        Assert.Equal(new[] { "in-progress" }, From(t["pause"]));
        Assert.Equal(new[] { "in-progress" }, From(t["hold"]));
        Assert.Equal(new[] { "planned", "in-progress", "paused", "on-hold" }, From(t["cancel"]));
    }

    [Fact]
    public void The_batch_quality_table_is_the_one_the_code_had_and_every_step_writes_its_event()
    {
        var t = Transitions("production.batch");

        Assert.Equal(new[] { "submit", "release", "block", "unblock", "reject" }, t.Keys.ToArray());
        Assert.Equal(new[] { "produced" }, From(t["submit"]));
        foreach (var slug in new[] { "release", "block", "reject" }) Assert.Equal(new[] { "awaiting-qc" }, From(t[slug]));
        Assert.Equal(new[] { "blocked" }, From(t["unblock"]));
        Assert.All(t.Values, step => Assert.Contains("production.event", step["effects"]!.ToJsonString(Plain)));
    }

    [Theory]
    [InlineData("production-order-create", "Production.Create")]
    [InlineData("production-order-plan", "Production.Edit")]
    [InlineData("production-order-release", "Production.Approve")]
    [InlineData("production-order-hold", "Production.Hold")]
    [InlineData("production-order-resume", "Production.ReleaseHold")]
    [InlineData("production-order-cancel", "Production.Delete")]
    [InlineData("production-order-complete", "Production.Approve")]
    [InlineData("production-order-close", "Production.Approve")]
    [InlineData("production-run-create", "Production.Create")]
    [InlineData("production-run-start", "Production.Create")]
    [InlineData("production-run-pause", "Production.Create")]
    [InlineData("production-run-resume", "Production.ReleaseHold")]
    [InlineData("production-run-hold", "Production.Hold")]
    [InlineData("production-run-complete", "Production.Create")]
    [InlineData("production-run-cancel", "Production.Delete")]
    [InlineData("production-run-record-input", "Production.Create")]
    [InlineData("production-run-record-output", "Production.Create")]
    [InlineData("production-run-record-loss", "Production.Create")]
    [InlineData("production-run-post-input", "Production.Create")]
    [InlineData("production-run-post-output", "Production.Create")]
    [InlineData("production-batch-submit-qc", "Production.Create")]
    [InlineData("production-batch-release", "Production.Approve")]
    [InlineData("production-batch-block", "Production.Hold")]
    [InlineData("production-batch-unblock", "Production.ReleaseHold")]
    [InlineData("production-batch-reject", "Production.Approve")]
    public void Every_command_is_made_of_record_steps_with_the_permission_its_operation_had(string key, string permission)
    {
        var action = ShippedDefinitions.Payload("action", key);

        Assert.Equal("action.steps", action["handler"]!.GetValue<string>());
        Assert.Equal(permission, action["permission"]!.GetValue<string>());
        Assert.DoesNotContain("operation.invoke", action.ToJsonString(Plain));
    }

    [Theory]
    [InlineData("production-order-release")]
    [InlineData("production-order-complete")]
    [InlineData("production-order-close")]
    [InlineData("production-batch-release")]
    [InlineData("production-batch-reject")]
    public void An_approval_keeps_its_separation_of_duties_check(string key)
    {
        var first = ShippedDefinitions.Payload("action", key)["parameters"]!["steps"]![0]!;

        Assert.Equal("access.check", first["handler"]!.GetValue<string>());
        Assert.Equal("Approve", first["parameters"]!["action"]!.GetValue<string>());
        Assert.Equal("sod", first["parameters"]!["mode"]!.GetValue<string>());
    }

    [Fact]
    public void An_output_is_posted_only_for_a_released_batch_and_never_twice()
    {
        var steps = ShippedDefinitions.Payload("action", "production-run-post-output")["parameters"]!["steps"]!.AsArray();
        var post = steps.Single(s => s!["handler"]!.GetValue<string>() == "record.post")!["parameters"]!;
        var refusals = post["refuse"]!.ToJsonString(Plain);

        Assert.Contains("posted.batchStatus != 'released'", refusals);
        Assert.Contains("record['inventory-transaction'] != null", refusals);
        Assert.Contains("posted.postedBefore", refusals);
        Assert.Equal("'ProductionOutput'", post["legs"]![0]!["ledger"]!["values"]!["reference-type"]!.GetValue<string>());
        Assert.Equal("step:post.ledger", steps[^1]!["values"]!["ledger"]!.GetValue<string>());
    }

    [Fact]
    public void An_input_is_posted_as_a_relative_decrease_that_never_goes_below_zero_or_the_reserved_quantity()
    {
        var leg = ShippedDefinitions.Payload("action", "production-run-post-input")["parameters"]!["steps"]!.AsArray()
            .Single(s => s!["handler"]!.GetValue<string>() == "record.post")!["parameters"]!["legs"]![0]!;

        Assert.Equal("0 - record.quantity", leg["add"]!["on-hand-quantity"]!.GetValue<string>());
        Assert.Null(leg["create"]);
        Assert.Contains("after['on-hand-quantity'] < 0", leg["refuse"]!.ToJsonString(Plain));
        Assert.Contains("after['reserved-quantity']", leg["refuse"]!.ToJsonString(Plain));
    }

    [Fact]
    public void The_quantity_of_a_batch_is_the_sum_of_its_outputs_and_rows_are_recorded_only_on_a_running_run()
    {
        Assert.NotNull(Type("batch").Field("quantity")!.Rollup);
        foreach (var slug in new[] { "input", "output", "loss" })
            Assert.Contains("lookups.run.status != 'in-progress'", ShippedDefinitions.Payload("model", "production." + slug)["rules"]!.ToJsonString(Plain));
    }
}
