using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Definitions;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-573 (ADR-0014): the pipeline stages resolve, authorize and hydrate.</summary>
public sealed class DefinitionPipelineTests
{
    private sealed class Stub(PublishedDefinition? hit) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default) => Task.FromResult(hit);
    }

    private static PublishedDefinition Def(string kind, string key, string payload = "{\"layout\":\"list-page\",\"regions\":{}}") => new(kind, key, "core", 1, payload, "h");

    private sealed class Access(bool allow) : IDefinitionAccess
    {
        public string? Asked;
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) { Asked = permission; return Task.FromResult(allow); }
    }

    private sealed class Hydrator(int order, string id, List<string> trace) : IDefinitionHydrator
    {
        public int Order => order;
        public Task HydrateAsync(ResolvedDefinition d, PipelineRequest r, CancellationToken ct = default) { trace.Add(id); d.Hydrated[id] = r.Culture; return Task.CompletedTask; }
    }

    private static PipelineRequest Request(string key = "items") => new("page", key, "core", "fa", ["Admin"]);

    [Fact]
    public async Task A_missing_definition_is_not_found_and_nothing_else_runs()
    {
        var access = new Access(true);
        var pipeline = new DefinitionPipeline(new Stub(null), access, []);
        var result = await pipeline.RunAsync(Request());
        Assert.Equal(PipelineStatus.NotFound, result.Status);
        Assert.Null(access.Asked);
        Assert.Equal(new[] { "resolve" }, result.Timings.Keys);
    }

    [Fact]
    public async Task A_user_without_the_permission_gets_forbidden_before_any_hydration()
    {
        var trace = new List<string>();
        var access = new Access(false);
        var pipeline = new DefinitionPipeline(new Stub(Def("page", "items", "{\"layout\":\"list-page\",\"permission\":\"Equipment.View\",\"regions\":{}}")), access, [new Hydrator(1, "a", trace)]);
        var result = await pipeline.RunAsync(Request());
        Assert.Equal(PipelineStatus.Forbidden, result.Status);
        Assert.Equal("Equipment.View", access.Asked);
        Assert.Empty(trace);
        Assert.Null(result.Resolved);
    }

    [Fact]
    public async Task Hydrators_run_in_order_on_a_private_copy_and_the_published_definition_stays_untouched()
    {
        var trace = new List<string>();
        var published = Def("page", "items");
        var pipeline = new DefinitionPipeline(new Stub(published), new Access(true), [new Hydrator(20, "second", trace), new Hydrator(10, "first", trace)]);
        var result = await pipeline.RunAsync(Request());
        Assert.True(result.Ok);
        Assert.Equal(new[] { "first", "second" }, trace);
        Assert.Equal("fa", result.Resolved!.Hydrated["first"]);
        Assert.Equal(new[] { "resolve", "authorize", "hydrate" }, result.Timings.Keys);
        result.Resolved.Payload["layout"] = "changed";                                  // the request's copy
        Assert.Contains("list-page", published.PayloadJson);                            // the shared definition is unchanged
        var again = await pipeline.RunAsync(Request());
        Assert.Equal("list-page", (string?)again.Resolved!.Payload["layout"]);
    }

    [Fact]
    public async Task The_permission_stage_reads_module_dot_action_and_a_malformed_one_never_opens_the_page()
    {
        var access = new PermissionDefinitionAccess(new FakePermissionService());
        Assert.True(await access.CanOpenAsync(null, ["Admin"]));
        Assert.True(await access.CanOpenAsync("", ["Admin"]));
        Assert.False(await access.CanOpenAsync("NoDot", ["Admin"]));
        Assert.False(await access.CanOpenAsync(".View", ["Admin"]));
        Assert.False(await access.CanOpenAsync("Equipment.", ["Admin"]));
        Assert.True(await access.CanOpenAsync("Equipment.View", ["Admin"]));     // reaches the permission service
        var denied = new FakePermissionService();
        denied.Denied.Add(("Equipment", "Edit"));
        Assert.False(await new PermissionDefinitionAccess(denied).CanOpenAsync("Equipment.Edit", ["Admin"]));
        // SCRUM-1069: any one of several rights is enough; malformed parts open nothing
        Assert.True(await new PermissionDefinitionAccess(denied).CanOpenAsync("Equipment.Edit|Equipment.View", ["Admin"]));
        Assert.False(await new PermissionDefinitionAccess(denied).CanOpenAsync("Equipment.Edit|", ["Admin"]));
        Assert.False(await access.CanOpenAsync("|", ["Admin"]));
    }
}
