using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Grids;
using PEMS.Web.Definitions;
using Xunit;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1): the engine inputs of the plan create unit. steps-row: a data source of one row that read steps work out (only steps that read; the grid filters are the
/// posted values; a refusing step gives no row). The entity grid's chained lookup (<c>from</c>): the key is the text an earlier lookup gave. values.compute: a refusal text shows a value.
/// </summary>
public sealed class StepsRowProviderTests
{
    private static StepsRowProvider Provider()
    {
        var services = new ServiceCollection();
        foreach (var h in ShippedKinds.ActionHandlers()) services.AddSingleton(typeof(IActionHandler), h);
        return new StepsRowProvider(services.BuildServiceProvider());
    }

    private static JsonObject Parameters(string handler = "values.compute", string titleSource = "step:v.title") => new()
    {
        ["steps"] = new JsonArray(new JsonObject
        {
            ["as"] = "v", ["handler"] = handler, ["values"] = new JsonObject { ["code"] = "field:code" },
            ["parameters"] = new JsonObject
            {
                ["refuse"] = new JsonArray(new JsonObject { ["when"] = "isEmpty(values.code)", ["message"] = new JsonObject { ["en"] = "No code.", ["fa"] = "کد ندارد." } }),
                ["values"] = new JsonObject { ["title"] = "'Check - ' + values.code" }
            }
        }),
        ["row"] = new JsonObject { ["id"] = "field:id", ["title"] = titleSource, ["mode"] = "literal:Fixed" }
    };

    private static GridDataRequest Request(JsonObject parameters, params (string Field, string Value)[] filters)
        => new(new GridRequest(1, 50, [], filters.Select(f => new GridFilter(f.Field, "eq", f.Value)).ToList(), null), "en", [], "tester",
            parameters.ToDictionary(p => p.Key, p => (string?)p.Value!.ToJsonString()));

    [Fact]
    public void A_source_of_read_steps_and_a_row_of_sources_is_valid()
        => Assert.Empty(Provider().ValidateParameters(Parameters()));

    [Theory]
    [InlineData("record.create")]
    [InlineData("record.update-where")]
    [InlineData("entity.update")]
    public void A_step_that_writes_is_refused(string handler)
        => Assert.Contains(Provider().ValidateParameters(Parameters(handler)), e => e.Pointer == "/steps/0/handler" && e.Code == "not-allowed");

    [Theory]
    [InlineData("step:other.title", "unknown-step")]
    [InlineData("step:v", "unknown-step")]
    [InlineData("title", "wrong-source")]
    [InlineData("field:", "wrong-source")]
    public void A_column_names_a_value_of_the_request_of_a_step_or_a_fixed_text(string source, string code)
        => Assert.Contains(Provider().ValidateParameters(Parameters(titleSource: source)), e => e.Pointer == "/row/title" && e.Code == code);

    [Fact]
    public void The_row_and_the_steps_are_required_and_nothing_else_is_a_parameter()
    {
        var noRow = Parameters(); noRow.Remove("row");
        Assert.Contains(Provider().ValidateParameters(noRow), e => e.Pointer == "/row");
        var extra = Parameters(); extra["transaction"] = true;
        Assert.Contains(Provider().ValidateParameters(extra), e => e.Pointer == "/transaction" && e.Code == "unknown-property");
        var badName = Parameters(); ((JsonObject)badName["row"]!)["Bad-Name"] = "literal:x";
        Assert.Contains(Provider().ValidateParameters(badName), e => e.Pointer == "/row/Bad-Name");
    }

    [Fact]
    public void The_filters_of_the_request_are_the_posted_values_and_the_steps_run_without_a_transaction()
    {
        var invocation = StepsRowProvider.Invocation(Request(Parameters(), ("id", "5"), ("code", "P-101")));
        Assert.Equal(("5", "P-101"), (invocation.Values["id"], invocation.Values["code"]));
        Assert.False((bool)invocation.Parameters!["transaction"]!);
        Assert.Single(invocation.Parameters["steps"]!.AsArray());
    }

    [Fact]
    public async Task The_source_gives_one_row_of_what_the_steps_worked_out_and_no_row_when_a_step_refuses()
    {
        var (items, total) = await Provider().QueryAsync(Request(Parameters(), ("id", "5"), ("code", "P-101")), default);
        var row = (Dictionary<string, object?>)Assert.Single(items);
        Assert.Equal(1, total);
        Assert.Equal(("5", "Check - P-101", "Fixed"), (row["id"], row["title"], row["mode"]));

        var refused = await Provider().QueryAsync(Request(Parameters(), ("id", "5")), default);   // no code: the step refuses
        Assert.Empty(refused.Items);
        Assert.Equal(0, refused.Total);
    }

    [Fact]
    public void A_chained_lookup_names_an_earlier_lookup_in_place_of_a_foreign_key()
    {
        JsonObject Grid(params JsonObject[] lookups) => new()
        {
            ["entity"] = "MaintenanceStrategyAssignment", ["fields"] = new JsonArray("MaintenanceStrategyId"), ["lookups"] = new JsonArray(lookups)
        };
        JsonObject Key() => new() { ["name"] = "failureModeId", ["entity"] = "MaintenanceStrategy", ["foreignKey"] = "MaintenanceStrategyId", ["label"] = "FailureModeId" };
        JsonObject Chained() => new() { ["name"] = "failureMode", ["entity"] = "FailureMode", ["from"] = "failureModeId", ["label"] = "Name" };
        var grid = ShippedKinds.GridProviders().Single(p => p.Key == "entity");

        Assert.Empty(grid.ValidateParameters(Grid(Key(), Chained())));
        // a later lookup, and from together with a foreign key, are refused
        Assert.Contains(grid.ValidateParameters(Grid(Chained(), Key())), e => e.Pointer == "/lookups/0/from");
        var both = Chained(); both["foreignKey"] = "MaintenanceStrategyId";
        Assert.Contains(grid.ValidateParameters(Grid(Key(), both)), e => e.Pointer == "/lookups/1/from");

        // only a text that reads as a key of the looked-up entity is looked up
        var target = EntityCatalog.Default().Get("FailureMode")!;
        Assert.True(EntityGridProvider.FitsKey(target, "12"));
        Assert.False(EntityGridProvider.FitsKey(target, ""));
        Assert.False(EntityGridProvider.FitsKey(target, "Seal leakage"));
    }

    [Fact]
    public async Task A_refusal_of_values_compute_shows_a_value_of_the_step()
    {
        var parameters = new JsonObject
        {
            ["refuse"] = new JsonArray(new JsonObject { ["when"] = "number(values.days) > number(values.limit)", ["message"] = new JsonObject { ["en"] = "At most {limit} days, not {days} ({other})." } }),
            ["values"] = new JsonObject { ["ok"] = "'yes'" }
        };
        var outcome = await new ValuesComputeStep().ExecuteAsync(new ActionInvocation(new Dictionary<string, string?> { ["days"] = "60", ["limit"] = "30" }, "en", [], "tester", parameters), default);
        Assert.False(outcome.Ok);
        Assert.Equal("At most 30 days, not 60 ({other}).", outcome.FormError!.Texts["en"]);
    }
}
