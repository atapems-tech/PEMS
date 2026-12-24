using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Domain.Entities;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using static PEMS.Tests.TestSupport.ShippedRows;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1350, the engine inputs an action over many chosen rows needs: the counts and the narrowed texts of rows.read, the message of values.compute, the parameters a pipeline waits for, and the
/// permission of an entity source; and the shipped parts of the strategy assignment that use them.
/// </summary>
public sealed class RowsOfAnAssignmentTests
{
    private const string Approve = "MaintenanceStrategy.Approve";

    private static JsonObject Obj(string json) => (JsonObject)JsonNode.Parse(json)!;

    [Fact]
    public void Reading_rows_counts_and_lists_only_the_rows_a_condition_holds_for()
    {
        var parameters = Obj("""
            { "source": "chosen", "counts": { "late": "row.days > number(values.most)", "wrong": "row.none.more > 1" },
              "texts": { "names": { "row": "{name}", "separator": ", ", "where": "row.days > 1", "limit": 2, "more": " (+{more})" }, "all": { "row": "{name}", "separator": "", "limit": 9, "more": "!" } } }
            """);
        Assert.Empty(new RowsReadStep(null!).ValidateParameters(parameters));
        Assert.Equal(["late", "wrong", "names", "all", "count"], new RowsReadStep(null!).ReturnedKeys(parameters)!);

        var rows = new[] { ("A", 1), ("B", 2), ("C", 3), ("D", 4), ("E", 5) }.Select(r => Row(("name", r.Item1), ("days", r.Item2))).ToList();
        var returned = RowsReadStep.Returned(parameters, rows, new Dictionary<string, string?> { ["most"] = "3" });

        Assert.Equal(("5", "2", "0"), (returned["count"], returned["late"], returned["wrong"]));   // a row the expression cannot be worked out for does not count
        Assert.Equal(("B, C (+2)", "ABCDE"), (returned["names"], returned["all"]));
    }

    [Theory]
    [InlineData("""{ "source": "a", "counts": { "late": "row.days >" } }""")]
    [InlineData("""{ "source": "a", "counts": { "count": "row.days > 1" } }""")]
    [InlineData("""{ "source": "a", "texts": { "t": { "row": "{a}", "where": "other.days > 1" } } }""")]
    [InlineData("""{ "source": "a", "texts": { "t": { "row": "{a}", "limit": 0 } } }""")]
    [InlineData("""{ "source": "a", "texts": { "t": { "row": "{a}", "more": "..." } } }""")]
    public void A_wrong_count_or_text_is_named_when_it_is_saved(string parameters) => Assert.NotEmpty(new RowsReadStep(null!).ValidateParameters(Obj(parameters)));

    [Fact]
    public async Task The_message_of_a_compute_step_shows_what_it_worked_out()
    {
        var parameters = Obj("""{ "values": { "left": "number(values.all) - number(values.made)" }, "message": { "en": "{made} made, {left} left, {other}", "fa": "{made} ساخته شد" } }""");
        Assert.Empty(new ValuesComputeStep().ValidateParameters(parameters));

        var outcome = await new ValuesComputeStep().ExecuteAsync(new ActionInvocation(new Dictionary<string, string?> { ["all"] = "5", ["made"] = "3" }, "en", [], "sara", parameters, null, null), default);

        Assert.True(outcome.Ok);
        Assert.Equal(("3 made, 2 left, {other}", "3 ساخته شد"), (outcome.Message!.Texts["en"], outcome.Message.Texts["fa"]));
        Assert.Null((await new ValuesComputeStep().ExecuteAsync(new ActionInvocation(new Dictionary<string, string?>(), "en", [], "sara", Obj("""{ "values": { "a": "1" } }"""), null, null), default)).Message);
    }

    [Fact]
    public async Task A_pipeline_that_waits_for_a_parameter_reads_nothing_without_one()
    {
        Assert.True(RowsPipelineProvider.Given(null, new Dictionary<string, string?>()));
        Assert.False(RowsPipelineProvider.Given("""["area","tag"]""", new Dictionary<string, string?> { ["area"] = " ", ["other"] = "x" }));
        Assert.True(RowsPipelineProvider.Given("""["area","tag"]""", new Dictionary<string, string?> { ["tag"] = "P-1" }));
        Assert.Contains(new RowsPipelineProvider(null!).ValidateParameters(Obj("""{ "source": "a", "needs": [], "stages": [ { "limit": 1 } ] }""")), e => e.Pointer == "/needs");

        // no service provider: reading a source would throw
        var answer = await new RowsPipelineProvider(null!).QueryAsync(new GridDataRequest(GridRequest.FromQuery([]), "en", [], "sara",
            new Dictionary<string, string?> { ["source"] = "a", ["needs"] = """["area"]""", ["stages"] = """[ { "limit": 1 } ]""" }), default);
        Assert.Equal(0, answer.Total);
    }

    private sealed class Holds(string held) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(permission == held);
    }

    [Fact]
    public async Task An_entity_source_with_a_permission_opens_its_columns_to_the_holders_only()
    {
        var name = "entity-permission-" + Guid.NewGuid();
        using (var seed = PemsDbContextFactory.CreateInMemory(name))
        {
            seed.MaterialUOMs.AddRange(new MaterialUOM { Code = "KG", Name = "Kilogram", IsActive = true }, new MaterialUOM { Code = "OLD", Name = "Old", IsActive = false });
            seed.SaveChanges();
        }
        var catalog = new EntityCatalog().Add<MaterialUOM>("MaterialUOMId", e => e.Read("Units.View").Readable("Code", "Name", "IsActive"));
        IServiceScopeFactory As(string held) => new ServiceCollection().AddScoped(_ => PemsDbContextFactory.CreateInMemory(name)).AddSingleton<IDefinitionAccess>(new Holds(held)).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        GridDataRequest Asked(string? permission, bool totals = false)
        {
            var parameters = new Dictionary<string, string?> { ["entity"] = "MaterialUOM", ["where"] = """{"IsActive":true}""" };
            if (totals) { parameters["groupBy"] = "Code"; parameters["measures"] = """[{"name":"rows","fn":"count"}]"""; } else parameters["fields"] = """["Code"]""";
            if (permission is not null) parameters["permission"] = permission;
            return new(GridRequest.FromQuery([]), "en", ["R"], "sara", parameters);
        }

        var (rows, total) = await new EntityGridProvider(As("Shop.Edit"), catalog).QueryAsync(Asked("Shop.Edit"), default);
        Assert.Equal(1, total);
        Assert.Equal(["code", "materialUOMId", "id"], ((Dictionary<string, object?>)rows[0]).Keys);
        Assert.Equal(1, (await new EntityAggregateProvider(As("Shop.Edit"), catalog).QueryAsync(Asked("Shop.Edit", totals: true), default)).Total);
        Assert.Equal(1, (await new EntityGridProvider(As("Units.View"), catalog).QueryAsync(Asked("Shop.Edit"), default)).Total);   // the entity's own readers keep reading

        foreach (var (held, permission) in new[] { ("Shop.Edit", (string?)null), ("Other.View", "Shop.Edit") })
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new EntityGridProvider(As(held), catalog).QueryAsync(Asked(permission), default));
            Assert.False(await new EntityGridProvider(As(held), catalog).MayAsync(Asked(permission), default));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new EntityAggregateProvider(As(held), catalog).QueryAsync(Asked(permission, totals: true), default));
        }
        Assert.Contains(new EntityGridProvider(null!, catalog).ValidateParameters(Obj("""{ "entity": "MaterialUOM", "fields": ["Code"], "permission": "shop" }""")), e => e.Pointer == "/permission");
        Assert.Contains(new EntityAggregateProvider(null!, catalog).ValidateParameters(Obj("""{ "entity": "MaterialUOM", "measures": [ { "name": "n", "fn": "count" } ], "permission": "shop" }""")), e => e.Pointer == "/permission");
    }

    /// <summary>Who assigned before assigns now: every source of the page and the action ask the approve right, and the new row stands behind a gate of its model.</summary>
    [Fact]
    public void The_assignment_asks_the_approve_right_everywhere()
    {
        foreach (var source in new[] { "strategy-target", "strategy-usable", "strategy-active-assignments", "strategy-equipment", "strategy-places", "strategy-disciplines", "strategy-tag-fit", "strategy-assign-plan",
            "strategy-candidates", "strategy-strategies-opts", "strategy-bulk-areas", "strategy-bulk-plants", "strategy-bulk-units", "strategy-bulk-types" })
            Assert.Equal(Approve, (string?)Source(source)["permission"]);
        var action = ShippedDefinitions.Payload("action", "strategy-assign");
        Assert.Equal(Approve, (string?)action["permission"]);
        var create = Assert.Single(action["parameters"]!["steps"]!.AsArray(), s => (string?)s!["handler"] == "record.create-rows")!;
        var gates = ShippedDefinitions.ContainerPayload("model", "maintenance.strategy-assignment")["access"]!["gates"]!;
        Assert.Equal(Approve, (string?)gates[(string)create["parameters"]!["gate"]!]!["permission"]);
    }

    [Fact]
    public void The_operations_of_the_assignment_are_gone()
    {
        var catalog = OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly);
        foreach (var (model, action) in new[] { ("StrategyForm", "Strategies"), ("StrategyForm", "EquipmentTypes"), ("StrategyForm", "Plants"), ("StrategyForm", "Areas"), ("StrategyForm", "Units"), ("StrategyForm", "Candidates"),
            ("StrategyForm", "Assign"), ("MaintenanceStrategy", "Assign") })
            Assert.Null(catalog.Get(model, action));
    }
}
