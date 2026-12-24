using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1384: <c>"all": true</c> of a step takes every row of its source, 500 at a time, each row once and read under the rights of the user. The rows are given by a synthetic provider.</summary>
public sealed class RowsInBatchesTests
{
    private static JsonObject P(string json) => (JsonObject)JsonNode.Parse(json)!;

    /// <summary>Rows 1 to total; what was asked is kept.</summary>
    private sealed class Numbers(int total) : IGridDataProvider
    {
        public List<GridRequest> Asked { get; } = [];
        public string Key => "numbers";
        public IReadOnlyCollection<string>? AllowedRoles => null;
        public Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
        {
            Asked.Add(request.Grid);
            var rows = Enumerable.Range(1, total).Select(i => (IDictionary<string, object?>)ShippedRows.Row(("id", i), ("late", i % 2 == 0)));
            return Task.FromResult(GridRows.Page(rows, request.Grid, new HashSet<string>()));
        }
    }

    private sealed class OneSource : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<PublishedDefinition?>(new PublishedDefinition(kind, key, appKey, 1, """{"kind":"grid","provider":"numbers","permission":"Orders.View"}""", "h"));
    }

    private sealed class Access(bool allow) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(allow);
    }

    private static async Task<(ActionOutcome Outcome, Numbers Read)> CountAsync(int total, string parameters, bool allow = true)
    {
        var numbers = new Numbers(total);
        var services = new ServiceCollection();
        services.AddScoped(_ => new DataSourceExecutor(new OneSource(), new Access(allow), [numbers]));
        var outcome = await new RowsReadStep(services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>())
            .ExecuteAsync(new ActionInvocation(new Dictionary<string, string?>(), "en", ["Planner"], "hamid", P(parameters)), default);
        return (outcome, numbers);
    }

    [Fact]
    public async Task Every_row_is_taken_once_in_batches_of_ids()
    {
        var (outcome, read) = await CountAsync(6200, """{ "source": "orders", "all": true, "first": { "top": "id" }, "counts": { "late": "row.late == true" }, "texts": { "ends": { "row": "{id}", "separator": ", ", "where": "row.id == 1 or row.id > 6198" } } }""");
        Assert.True(outcome.Ok);
        Assert.Equal(("6200", "3100", "1", "1, 6199, 6200"), (outcome.Returned!["count"], outcome.Returned["late"], outcome.Returned["top"], outcome.Returned["ends"]));
        var batches = read.Asked.Where(g => g.Filters.Count > 0).ToList();
        Assert.Equal(13, batches.Count);
        Assert.All(batches, g => Assert.True(Assert.Single(g.Filters) is { Field: "id", Op: "in" } f && f.Value.Split(',').Length <= GridRequest.MaxPageSize));
    }

    [Fact]
    public async Task Without_all_more_rows_than_the_number_are_still_refused_and_so_is_a_source_the_user_may_not_read()
    {
        Assert.False((await CountAsync(201, """{ "source": "orders" }""")).Outcome.Ok);
        var (denied, read) = await CountAsync(3, """{ "source": "orders", "all": true }""", allow: false);
        Assert.False(denied.Ok);
        Assert.Empty(read.Asked);
        Assert.Equal("0", (await CountAsync(0, """{ "source": "orders", "all": true }""")).Outcome.Returned!["count"]);
    }

    [Theory]
    [InlineData("""{ "source": "orders", "all": 5 }""", "/all")]
    [InlineData("""{ "source": "orders", "all": true, "maxRows": 10 }""", "/maxRows")]
    [InlineData("""{ "source": "orders", "all": true, "args": { "id": "param:id" } }""", "/args/id")]
    [InlineData("""{ "lines": { "of": "text" }, "all": true }""", "/all")]
    [InlineData("""{ "source": "orders", "all": true, "texts": { "names": { "row": "{id}", "limit": 5 } } }""", "/texts")]
    public void A_wrong_all_is_refused_when_it_is_saved(string parameters, string pointer)
        => Assert.Contains(new RowsReadStep(null!).ValidateParameters(P(parameters)), e => e.Pointer == pointer);

    [Fact]
    public void Lines_without_a_limit_are_all_read()
        => Assert.Equal(1500, RowsOfLines.Read(P("""{ "of": "t" }"""), new Dictionary<string, string?> { ["t"] = string.Join('\n', Enumerable.Range(1, 1500)) }).Count);

    [Fact]
    public void A_list_longer_than_the_parameters_of_a_statement_is_one_parameter()
    {
        var type = ModelRecords.Parse("core", "item", """{ "fields": [ { "slug": "name", "type": "text" } ] }""");
        (string Sql, int Parameters) Of(int count)
        {
            var parameters = new List<object?>();
            var filter = new RecordFilter(type, parameters);
            filter.Column(new GridFilter("id", "in", string.Join(',', Enumerable.Range(1, count))), ["id"]);
            return (filter.Sql, parameters.Count);
        }
        Assert.Equal(1000, Of(1000).Parameters);
        Assert.Equal(1, Of(1001).Parameters);
        Assert.Contains("IN (SELECT [value] FROM OPENJSON(@p0))", Of(1001).Sql, StringComparison.Ordinal);
    }

    /// <summary>The shipped writes that took any number of rows before: no number of their own, and their sources are asked by id.</summary>
    [Theory]
    [InlineData("strategy-activate", "record.create-rows")]
    [InlineData("strategy-activate", "record.update-where")]
    [InlineData("maintenance-plan-generate-due", "record.bulk")]
    [InlineData("transmittal-create", "rows.read")]
    [InlineData("transmittal-create", "record.create-rows")]
    public void A_shipped_write_over_a_growing_table_takes_every_row(string action, string handler)
    {
        var steps = ShippedDefinitions.Payload("action", action)["parameters"]!["steps"]!.AsArray().Where(s => (string?)s!["handler"] == handler).Select(s => (JsonObject)s!["parameters"]!).ToList();
        Assert.NotEmpty(steps);
        Assert.All(steps, p => Assert.True(p["lines"] is not null ? p["lines"]!["limit"] is null : RowsInBatches.Asked(p) && p["maxRows"] is null));
        Assert.Equal("rows:id", (string?)ShippedRows.Source("transmittal-chosen-snapshot")["parameters"]!["stages"]!.AsArray().Select(s => s!["join"]).First(j => j is not null)!["args"]!["document"]);
    }
}
