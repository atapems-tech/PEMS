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

/// <summary>SCRUM-1446: what a shipped definition leaves out (the component of a short part, a value the engine gives by default) is offered by the designer, changed there, published and served; the long form reads the same.</summary>
public sealed class ShortFormsEditedTests(ShippedPackageWorld world) : IClassFixture<ShippedPackageWorld>
{
    private static readonly ComponentManifestCatalog Manifests = new(new PemsComponentRegistry());

    private sealed record Change(string Kind, string Key, JsonNode Before, JsonNode After);

    private static string ReferenceOf(ShippedDefinition container) => $"core:{container.Kind}:{container.Key}{ServedDefinitions.StoredMark}";

    /// <summary>The container as the studio shows it: its pointers are those of this form.</summary>
    private static JsonObject ShownOf(ShippedDefinition container) => SharedPieces.Shown((JsonObject)JsonNode.Parse(container.PayloadJson)!);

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
        var designer = new DefinitionDesigner(e.Definitions, new NoTypeChanges());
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
    public async Task A_short_part_is_changed_and_taken_out_alone()   // no part of a page depends on another one
    {
        var changed = 0;
        foreach (var (container, found) in world.Package.SelectMany(c => Objects(ShownOf(c)).Where(o => JsonPointer.Segments(o.Pointer) is [.., "parts", _, "0"] && (o.Object["table"] ?? o.Object["grid"]) is JsonValue
                && o.Object["columns"] is JsonArray { Count: > 1 } && o.Object.Parent is JsonArray { Count: > 1 }).Take(2).Select(o => (c, o))))
        {
            var part = found.Object;
            var e = world.NewEditor();
            Assert.Contains("columns", await OfferedAsync(e, container, found.Pointer));

            var fewer = new JsonArray(((JsonArray)part["columns"]!).SkipLast(1).Select(c => c?.DeepClone()).ToArray());
            var page = Assert.Single(await PublishAsync(e, container, found.Pointer + "/columns", fewer));
            Assert.Equal("page", page.Kind);
            var (before, after) = (Parts(page.Before), Parts(page.After));
            Assert.Equal(before.Count, after.Count);
            var (_, now) = Assert.Single(before.Zip(after), pair => !JsonNode.DeepEquals(pair.First, pair.Second));
            Assert.Equal((string?)part["id"], (string?)now["id"]);

            var others = new JsonArray(((JsonArray)part.Parent!).Skip(1).Select(p => p?.DeepClone()).ToArray());
            page = Assert.Single(await PublishAsync(e, container, JsonPointer.Parent(found.Pointer), others));
            Assert.All(Parts(page.After), p => Assert.Contains(Parts(page.Before), was => JsonNode.DeepEquals(was, p)));
            Assert.Equal(before.Count - 1, Parts(page.After).Count);
            changed++;
        }
        Assert.True(changed > 0, "no part");   // the tables of nearly all pages are lists of their models now
    }

    [Fact]
    public async Task A_width_that_comes_from_the_engine_is_offered_changed_and_served()
    {
        var (container, pointer) = (from c in world.Package
                                    from o in Objects(ShownOf(c))
                                    where o.Object["grid"] is JsonValue && o.Object["columns"] is JsonArray columns && columns[0] is JsonObject first && !first.ContainsKey("width")
                                        && JsonPointer.Segments(o.Pointer) is [.., "parts", _, _]
                                    select (c, o.Pointer + "/columns/0")).First();
        var e = world.NewEditor();
        Assert.Contains("width", await OfferedAsync(e, container, pointer));
        var page = Assert.Single(await PublishAsync(e, container, pointer + "/width", JsonValue.Create(222)));
        Assert.Contains(Objects(page.After), o => o.Object["width"] is JsonValue width && width.ToString() == "222");
        Assert.DoesNotContain(Objects(page.Before), o => o.Object["width"] is JsonValue width && width.ToString() == "222");
    }

    // the columns of the lists of a model that write their field alone, so their header is the label of the field
    private static IEnumerable<string> ListColumns(ShippedDefinition model)
        => from entry in ShownOf(model)["list"] as JsonObject ?? [] from column in entry.Value?["columns"] as JsonArray ?? [] where column is JsonValue select column.ToString();

    [Fact]
    public async Task A_standard_label_of_a_field_is_offered_changed_and_served_everywhere()
    {
        var (container, pointer) = (from c in world.Package.Where(c => c.Kind == "model")
                                    from o in Objects(ShownOf(c)["fields"], "/fields")
                                    where o.Object["slug"] is JsonValue slug && !o.Object.ContainsKey("title") && ListColumns(c).Contains(slug.ToString())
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
            var payload = (JsonObject)JsonNode.Parse(container.PayloadJson)!;
            var served = DefinitionSections.Expand(container.Kind, container.Key, payload);
            var again = NestedDefinitions.In(container.Kind, payload).Select(n => (n.Nest.Kind, n.Nest.Key)).Prepend((container.Kind, container.Key))   // the held workflows and screens, each on its own
                .Select(d => DefinitionSections.Expand(d.Item1, d.Item2, ShippedDefinitions.ContainerPayload(d.Item1, d.Item2))).ToList();
            Assert.Equal(served.Problems.Count, again.Sum(a => a.Problems.Count));
            var written = again.SelectMany(a => a.Definitions).ToDictionary(d => (d.Kind, d.Key), d => d.PayloadJson);
            foreach (var d in served.Definitions.Where(d => !d.Own))
                Assert.True(JsonNode.DeepEquals(EveryTextEditedTests.InOneOrder(d.PayloadJson), EveryTextEditedTests.InOneOrder(written[(d.Kind, d.Key)])), $"{container.Key}: {d.Kind} {d.Key}");
        }
    }
}
