using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Tests.TestSupport;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1164: an <c>entity.update</c> (or <c>entity.toggle</c>) step returns the row's readable values before and after the change, so a later step of <c>action.steps</c> writes a status history row
/// (FromStatus = <c>step:upd.before.Status</c>) without trusting a posted value. A before/after source naming a property that is not readable is refused when the definition is loaded.
/// </summary>
public sealed class StepBeforeAfterTests
{
    private sealed class AllowAll : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
    }

    private sealed class NoTransaction : IActionTransaction
    {
        public Task<ActionOutcome> RunAsync(Func<Task<ActionOutcome>> body, CancellationToken ct) => body();
    }

    private static readonly EntityCatalog Catalog = new EntityCatalog()
        .Add<GasTest>("GasTestId", e => e.Readable("Status", "InvalidationReason", "IsActive").Writable("Status", "InvalidationReason", "IsActive"))
        .Add<GasTestStatusHistory>("GasTestStatusHistoryId", e => e.Readable("GasTestId", "FromStatus", "ToStatus", "Reason").Writable("GasTestId", "FromStatus", "ToStatus", "Reason"));

    private static (StepsAction Steps, IServiceScopeFactory Scopes, string Db) Setup()
    {
        var db = "steps-before-" + Guid.NewGuid();
        var sp = new ServiceCollection().AddScoped(_ => PemsDbContextFactory.CreateInMemory(db)).AddSingleton<IDefinitionAccess>(new AllowAll()).BuildServiceProvider();
        var scopes = sp.GetRequiredService<IServiceScopeFactory>();
        IActionHandler[] handlers = [new EntityUpdateAction(scopes, Catalog), new EntityCreateAction(scopes, Catalog), new EntityToggleAction(scopes, Catalog)];
        var services = new ServiceCollection().AddSingleton<IEnumerable<IActionHandler>>(handlers).BuildServiceProvider();
        return (new StepsAction(services, new NoTransaction()), scopes, db);
    }

    private const string Invalidate = """
        { "steps": [
            { "as": "upd", "handler": "entity.update", "parameters": { "entity": "GasTest", "map": { "status": "Status", "reason": "InvalidationReason" } },
              "values": { "status": "literal:Invalidated" } },
            { "as": "history", "handler": "entity.create", "parameters": { "entity": "GasTestStatusHistory", "map": { "gasTestId": "GasTestId", "from": "FromStatus", "to": "ToStatus", "reason": "Reason" } },
              "values": { "gasTestId": "field:id", "from": "step:upd.before.Status", "to": "step:upd.after.Status", "reason": "field:reason" } }
        ] }
        """;

    private static ActionInvocation Invocation(string parameters, params (string, string?)[] values)
        => new(values.ToDictionary(v => v.Item1, v => v.Item2, StringComparer.Ordinal), "en", ["Admin"], "hamid", (JsonObject)JsonNode.Parse(parameters)!);

    [Fact]
    public async Task An_update_followed_by_a_history_create_writes_the_status_before_and_after_the_change()
    {
        var (steps, _, db) = Setup();
        int id;
        using (var seed = PemsDbContextFactory.CreateInMemory(db))
        {
            var test = new GasTest { Location = "Tank T-1", Status = "Valid", TestedAt = DateTime.Now };
            seed.GasTests.Add(test);
            await seed.SaveChangesAsync();
            id = test.GasTestId;
        }
        Assert.Empty(steps.ValidateParameters((JsonObject)JsonNode.Parse(Invalidate)!));

        // a posted "status" is ignored for the history row: FromStatus comes from the row as it was read, not from the form
        var outcome = await steps.ExecuteAsync(Invocation(Invalidate, ("id", id.ToString(CultureInfo.InvariantCulture)), ("reason", "Reading out of range"), ("from", "Forged")), default);
        Assert.True(outcome.Ok, outcome.FormError?.ToString());
        Assert.Equal(("Valid", "Invalidated"), (outcome.Returned!["upd.before.Status"], outcome.Returned["upd.after.Status"]));

        using var ctx = PemsDbContextFactory.CreateInMemory(db);
        Assert.Equal("Invalidated", (await ctx.GasTests.SingleAsync()).Status);
        var history = await ctx.GasTestStatusHistories.SingleAsync();
        Assert.Equal((id, "Valid", "Invalidated", "Reading out of range"), (history.GasTestId, history.FromStatus, history.ToStatus, history.Reason));
    }

    [Fact]
    public async Task A_toggle_returns_the_flag_before_and_after_and_only_readable_properties()
    {
        var (_, scopes, db) = Setup();
        using (var seed = PemsDbContextFactory.CreateInMemory(db))
        {
            seed.GasTests.Add(new GasTest { Location = "Tank T-2", Status = "Valid", TestedAt = DateTime.Now, IsActive = true });
            await seed.SaveChangesAsync();
        }
        string id;
        using (var ctx = PemsDbContextFactory.CreateInMemory(db)) id = (await ctx.GasTests.SingleAsync()).GasTestId.ToString(CultureInfo.InvariantCulture);
        var outcome = await new EntityToggleAction(scopes, Catalog).ExecuteAsync(Invocation("""{"entity":"GasTest","property":"IsActive"}""", ("id", id)), default);
        Assert.True(outcome.Ok);
        Assert.Equal(("true", "false"), (outcome.Returned!["before.IsActive"], outcome.Returned["after.IsActive"]));
        Assert.DoesNotContain(outcome.Returned.Keys, k => k.EndsWith(".Location", StringComparison.Ordinal));   // Location is not readable in this catalog
    }

    [Theory]
    [InlineData("step:upd.before.Location")]    // not readable on GasTest
    [InlineData("step:upd.after.Nope")]         // not a property at all
    public void A_before_or_after_source_that_is_not_readable_is_refused_when_loaded(string source)
    {
        var (steps, _, _) = Setup();
        var bad = Invalidate.Replace("step:upd.before.Status", source, StringComparison.Ordinal);
        Assert.Contains(steps.ValidateParameters((JsonObject)JsonNode.Parse(bad)!), e => e.Pointer == "/steps/1/values/from" && e.Code == "not-readable");
    }

    [Fact]
    public void Other_step_sources_are_checked_as_before()
    {
        var (steps, _, _) = Setup();
        // a plain key of an update step is not a before/after key: it stays accepted as it was (no new refusal for existing definitions)
        var plain = Invalidate.Replace("step:upd.before.Status", "step:upd.Status", StringComparison.Ordinal);
        Assert.Empty(steps.ValidateParameters((JsonObject)JsonNode.Parse(plain)!));
        var unknown = Invalidate.Replace("step:upd.before.Status", "step:nope.before.Status", StringComparison.Ordinal);
        Assert.Contains(steps.ValidateParameters((JsonObject)JsonNode.Parse(unknown)!), e => e.Code == "unknown-step");
    }
}
