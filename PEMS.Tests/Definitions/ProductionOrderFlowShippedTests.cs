using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250: the shipped flows of a production order, run and batch (the hold that remembers its status, the guards over runs and outputs, the separation of duties) and the posting of
/// inputs and outputs to the stock. No database.
/// </summary>
public sealed class ProductionOrderFlowShippedTests
{
    private static Dictionary<string, JsonObject> Transitions(string flow)
        => ShippedDefinitions.Load("flow", flow)["payload"]!["transitions"]!.AsArray().ToDictionary(t => t!["slug"]!.GetValue<string>(), t => t!.AsObject());

    // the texts of rules hold quotes and comparison signs: read them as written, not escaped
    private static readonly System.Text.Json.JsonSerializerOptions Plain = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [Fact]
    public void A_hold_keeps_the_status_it_left_and_a_resume_returns_to_it()
    {
        var t = Transitions("production.order");

        Assert.Contains("\"value\":\"'released'\"", t["hold"]["effects"]!.ToJsonString(Plain));
        Assert.Contains("\"value\":\"'in-progress'\"", t["hold-running"]["effects"]!.ToJsonString(Plain));
        Assert.Equal("released", t["resume"]["to"]!.GetValue<string>());
        Assert.Equal("record['pre-hold-status'] == 'released'", t["resume"]["condition"]!.GetValue<string>());
        Assert.Equal("in-progress", t["resume-running"]["to"]!.GetValue<string>());
        Assert.Equal("record['pre-hold-status'] == 'in-progress'", t["resume-running"]["condition"]!.GetValue<string>());
    }

    [Fact]
    public void An_order_is_not_cancelled_with_an_active_run_nor_completed_with_an_unfinished_one()
    {
        var t = Transitions("production.order");

        Assert.Contains("\"in\":[\"in-progress\",\"paused\"]", t["cancel"]["guards"]!.ToJsonString(Plain));
        Assert.Contains("\"in\":[\"planned\",\"in-progress\",\"paused\",\"on-hold\"]", t["complete"]["guards"]!.ToJsonString(Plain));
    }

    [Fact]
    public void The_start_of_a_run_needs_an_open_order_and_moves_a_released_order_on()
    {
        var start = Transitions("production.run")["start"];
        var effects = start["effects"]!.ToJsonString(Plain);

        Assert.Contains("lookups.order.status", start["guards"]!.ToJsonString(Plain));
        Assert.Contains("\"model\":\"production.order\"", effects);
        Assert.Contains("\"transition\":\"start\"", effects);
        Assert.Contains("\"where\":{\"status\":\"released\"}", effects);
    }

    [Fact]
    public void A_run_without_an_output_is_not_completed()
        => Assert.Contains("counts.outputs == 0", Transitions("production.run")["complete"]["guards"]!.ToJsonString(Plain));

    [Fact]
    public void Every_quality_step_of_a_batch_writes_its_event()
        => Assert.All(Transitions("production.batch").Values, step => Assert.Contains("production.event", step["effects"]!.ToJsonString(Plain)));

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
        // orders and batches share one right, so the record is named with its kind: batch 5 is not order 5
        Assert.Equal($"text:{key.Split('-')[1]}-{{id}}", first["values"]!["resourceId"]!.GetValue<string>());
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
        Assert.NotNull(ModelRecords.Parse("production", "batch", ShippedDefinitions.Payload("model", "production.batch").ToJsonString()).Field("quantity")!.Rollup);
        foreach (var slug in new[] { "input", "output", "loss" })
            Assert.Contains("lookups.run.status != 'in-progress'", ShippedDefinitions.Payload("model", "production." + slug)["rules"]!.ToJsonString(Plain));
    }
}
