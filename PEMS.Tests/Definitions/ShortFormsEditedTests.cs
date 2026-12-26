using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.UI.Manifest;
using PEMS.UI.Rendering;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1446: what a shipped definition leaves out (a part like another one, a value the engine gives by default) is offered by the designer, changed there, published and served; the long form reads the same.</summary>
public sealed class ShortFormsEditedTests(ShippedPackageWorld world) : IClassFixture<ShippedPackageWorld>
{
    private static readonly ComponentManifestCatalog Manifests = new(new PemsComponentRegistry());

    private sealed record Change(string Kind, string Key, JsonNode Before, JsonNode After);

    private static string ReferenceOf(ShippedDefinition container) => $"core:{container.Kind}:{container.Key}{ServedDefinitions.StoredMark}";

    /// <summary>The names the designer offers at a place of a container.</summary>
    private static async Task<List<string>> OfferedAsync(ShippedPackageWorld.Editor e, ShippedDefinition container, string pointer)
    {
        var services = new ServiceCollection().AddSingleton<IDefinitionService>(e.Definitions).AddSingleton(e.Db).BuildServiceProvider();
        return (await PartSchema.ReadAsync(services, Manifests, ReferenceOf(container), pointer, "en", default))!.Properties.Select(p => p.Name).ToList();
    }

    /// <summary>Writes a value as the designer does, publishes it with the checks of a real publish, and answers the served definitions that are not as before.</summary>
    private static async Task<List<Change>> PublishAsync(ShippedPackageWorld.Editor e, ShippedDefinition container, string pointer, JsonNode value)
    {
        var given = DefinitionSections.Expand(container.Kind, container.Key, (JsonObject)JsonNode.Parse(container.PayloadJson)!).Definitions.Where(d => !d.Own).ToList();
        async Task<List<JsonNode>> ServedAsync()
        {
            var served = new List<JsonNode>();
            foreach (var d in given) served.Add(JsonNode.Parse((await e.Store.GetPublishedAsync(d.Kind, d.Key))!.PayloadJson)!);
            return served;
        }
        var before = await ServedAsync();
        var designer = new DefinitionDesigner(e.Definitions, new DefinitionWorkbench(e.Definitions, e.Impact));
        var (saved, error) = await designer.SetValueAsync(ReferenceOf(container), pointer, value.ToJsonString(), ShippedPackageWorld.User);
        Assert.True(saved, $"{container.Key} {pointer}: {error}");
        var id = (await ServedDefinitions.FindAsync(e.Definitions, ReferenceOf(container)))!.Row.Id;
        var published = await e.Definitions.PublishAsync(id, (await e.Definitions.GetDraftAsync(id)).Value!.Info.Revision, ShippedPackageWorld.User);
        Assert.True(published.Success, $"{container.Key} {pointer}: {published.Code} {string.Join("; ", published.Errors?.Select(x => $"{x.Pointer} {x.Message}") ?? [])}");
        var after = await ServedAsync();
        return given.Select((d, i) => new Change(d.Kind, d.Key, before[i], after[i])).Where(c => !JsonNode.DeepEquals(c.Before, c.After)).ToList();
    }

    private static IEnumerable<(string Pointer, JsonObject Object)> Objects(JsonNode? node, string at = "")
        => node switch
        {
            JsonObject o => o.SelectMany(p => Objects(p.Value, JsonPointer.Append(at, p.Key))).Prepend((at, o)),
            JsonArray a => a.SelectMany((x, i) => Objects(x, $"{at}/{i}")),
            _ => [],
        };

    /// <summary>The parts of a page, as they are served.</summary>
    private static List<JsonObject> Parts(JsonNode page) => Objects(page).Select(o => o.Object).Where(o => o["component"] is not null && o["id"] is not null).ToList();

    [Fact]
    public async Task Every_part_that_is_like_another_is_opened_changed_and_published_alone()
    {
        var changed = 0;
        foreach (var container in world.Package)
            foreach (var (pointer, part) in Objects(JsonNode.Parse(container.PayloadJson)).Where(o => o.Object["like"] is not null && JsonPointer.Segments(o.Pointer) is [.., "parts", _, _]).ToList())
            {
                var e = world.NewEditor();
                var segments = JsonPointer.Segments(pointer);
                var regions = JsonPointer.Resolve(JsonNode.Parse(container.PayloadJson), JsonPointer.Of(segments.SkipLast(2)))!;
                var whole = (JsonObject)PartShapes.WholeRegions(regions)[segments[^2]]![int.Parse(segments[^1])]!;
                if (whole["inputs"]?["columns"] is not JsonArray { Count: > 1 } columns || part["columns"] is not null) continue;
                Assert.Contains("columns", await OfferedAsync(e, container, pointer));   // it is offered though the file does not say it

                var fewer = new JsonArray(columns.SkipLast(1).Select(c => c?.DeepClone()).ToArray());
                var page = Assert.Single(await PublishAsync(e, container, JsonPointer.Append(pointer, "columns"), fewer));
                Assert.Equal("page", page.Kind);
                var (before, after) = (Parts(page.Before), Parts(page.After));
                Assert.Equal(before.Count, after.Count);
                var (was, now) = Assert.Single(before.Zip(after), pair => !JsonNode.DeepEquals(pair.First, pair.Second));   // the one it is like stays as it was
                Assert.Equal((string?)part["id"], (string?)now["id"]);
                Assert.Equal(((JsonArray)was["inputs"]!["columns"]!).Count - 1, ((JsonArray)now["inputs"]!["columns"]!).Count);
                changed++;
            }
        Assert.True(changed >= 15, $"{changed} parts");   // it tried what it says
    }

    [Fact]
    public async Task A_width_that_comes_from_the_engine_is_offered_changed_and_served()
    {
        var (container, pointer) = (from c in world.Package
                                    from o in Objects(JsonNode.Parse(c.PayloadJson))
                                    where o.Object["grid"] is JsonValue && o.Object["columns"] is JsonArray columns && columns[0] is JsonObject first && !first.ContainsKey("width")
                                        && JsonPointer.Segments(o.Pointer) is [.., "parts", _, _]
                                    select (c, o.Pointer + "/columns/0")).First();
        var e = world.NewEditor();
        Assert.Contains("width", await OfferedAsync(e, container, pointer));
        var page = Assert.Single(await PublishAsync(e, container, pointer + "/width", JsonValue.Create(222)));
        Assert.Contains(Objects(page.After), o => o.Object["width"] is JsonValue width && width.ToString() == "222");
        Assert.DoesNotContain(Objects(page.Before), o => o.Object["width"] is JsonValue width && width.ToString() == "222");
    }

    [Fact]
    public async Task A_standard_label_of_a_field_is_offered_changed_and_served_everywhere()
    {
        var (container, pointer) = (from c in world.Package.Where(c => c.Kind == "model")
                                    from o in Objects(JsonNode.Parse(c.PayloadJson)?["fields"], "/fields")
                                    where o.Object["slug"] is JsonValue && !o.Object.ContainsKey("title")
                                    select (c, o.Pointer)).First();
        var e = world.NewEditor();
        Assert.Contains("title", await OfferedAsync(e, container, pointer));
        var changes = await PublishAsync(e, container, pointer + "/title", new JsonObject { ["fa"] = "برچسب تازه", ["en"] = "A new label" });
        Assert.NotEmpty(changes);
        Assert.All(changes, c => Assert.Contains("A new label", c.After.ToJsonString()));
    }

    [Fact]
    public void The_writtenform_of_every_container_gives_the_same_definitions()   // a customer's row may still be written that way
    {
        foreach (var container in world.Package)
        {
            var served = DefinitionSections.Expand(container.Kind, container.Key, (JsonObject)JsonNode.Parse(container.PayloadJson)!);
            var again = DefinitionSections.Expand(container.Kind, container.Key, ShippedDefinitions.ContainerPayload(container.Kind, container.Key));
            Assert.Equal(served.Problems.Count, again.Problems.Count);
            var written = again.Definitions.ToDictionary(d => (d.Kind, d.Key), d => d.PayloadJson);
            foreach (var d in served.Definitions.Where(d => !d.Own))
                Assert.True(JsonNode.DeepEquals(JsonNode.Parse(d.PayloadJson), JsonNode.Parse(written[(d.Kind, d.Key)])), $"{container.Key}: {d.Kind} {d.Key}");
        }
    }
}
