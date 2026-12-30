using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Surface;

/// <summary>SCRUM-1469: no shipped page offers a button or link that names no right of its own to a reader whom the form or the action behind it refuses by right.</summary>
[Collection(SurfaceCollection.Name)]
public sealed class OfferedButtonsTests(SurfaceFixture fixture)
{
    private sealed class Seen : IPagePartObserver
    {
        public List<JsonObject> Options { get; } = [];

        // a component definition is seen again by the parts it holds
        public void Part(string id, string component, JsonObject instance, JsonObject options, string? hiddenBy)
        {
            if (hiddenBy is null && instance["permission"] is null && !component.StartsWith("def:", StringComparison.Ordinal)) Options.Add(options);
        }
    }

    private static IEnumerable<string> Addresses(JsonNode? node) => node switch
    {
        JsonObject o => (o["permission"] is null ? new[] { "href", "url", "formUrl", "newUrl" } : []).Select(n => SurfaceExtractor.Str(o[n])).OfType<string>()
            .Concat(o.SelectMany(p => Addresses(p.Value))),
        JsonArray a => a.SelectMany(Addresses),
        _ => [],
    };

    private PipelineRequest Request(string kind, string key, string role) => new(kind, key, SurfaceWorld.AppKey, SurfaceWorld.Culture, [role], SurfaceWorld.Probe);

    private async Task<bool> RefusedAsync(string address, string role)
    {
        var key = address.Length > 3 ? address[3..].Split('/', '?')[0] : "";
        if (address.StartsWith("/f/", StringComparison.Ordinal)) return (await fixture.World.Pipeline().OpenedAsync(Request("form", key, role))).Status == PipelineStatus.Forbidden;
        return address.StartsWith("/a/", StringComparison.Ordinal) && await fixture.World.Actions().AccessAsync(key,
            new ActionInvocation(new Dictionary<string, string?>(), SurfaceWorld.Culture, [role], SurfaceWorld.Probe) { Offered = true }) is ActionAccess.Forbidden or ActionAccess.Denied;
    }

    private async Task<List<string>> RefusedOnesAsync(PageRenderer renderer, string role)
    {
        var refused = new List<string>();
        foreach (var (_, page) in SurfaceWorld.ShippedDefinitions().Where(d => d.Kind == "page"))
        {
            var request = Request("page", page, role);
            if (await fixture.World.Pipeline().RunAsync(request) is not { Ok: true, Resolved: { } resolved }) continue;
            var seen = new Seen();
            await renderer.RenderAsync(resolved, request, CultureInfo.GetCultureInfo(SurfaceWorld.Culture), seen);
            foreach (var address in seen.Options.SelectMany(Addresses).Distinct())
                if (await RefusedAsync(address, role)) refused.Add($"{page}: {address}");
        }
        return refused;
    }

    [Theory]
    [InlineData("Knowledge.Contributor")]
    [InlineData("Supply.Planner")]
    public async Task Nobody_is_offered_a_button_that_refuses_them(string role)
    {
        Assert.Contains(role, await fixture.Extractor.KnownRolesAsync());
        Assert.NotEmpty(await RefusedOnesAsync(fixture.World.Renderer(), role));   // what the pages alone would offer
        Assert.Empty(await RefusedOnesAsync(fixture.World.Renderer(offered: true), role));
    }
}
