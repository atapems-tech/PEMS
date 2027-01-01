using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1423: "editable from the database" as a test. Every text of every shipped definition (pages, forms, lists, sources, actions, fields, statuses, steps, menu places) is changed through the general editor,
/// published with the checks of a real publish, and read back by its address, as a page of the users reads it.
/// </summary>
[Collection(PublishedPieces.Name)]
public sealed partial class EveryTextEditedTests(ShippedPackageWorld world) : IClassFixture<ShippedPackageWorld>
{
    private const string Mark = " (edited)";

    /// <summary>A value by language that is worked out: the name of a field, or an expression. It is changed like any other value, but not by words behind it.</summary>
    [GeneratedRegex(@"^(\(|'|[a-z][A-Za-z0-9]*(\(|\.|$))")]
    private static partial Regex Formula();

    /// <summary>A screen or layout the program shows itself (sign-in, recovery, errors) is read-only in the editor: definition-catalog.json, <c>readOnly</c>. See ProgramPagesTests.</summary>
    private static bool OfTheProgram(JsonObject part) => part["payload"] is JsonObject payload && (bool?)(payload["program"] ?? payload["screen"]?["program"]) == true;

    /// <summary>The English texts of the bilingual values under a node; with <paramref name="mark"/> each gets the mark.</summary>
    private static List<string> Texts(JsonNode? node, bool mark = false)
    {
        var found = new List<string>();
        void Walk(JsonNode? n)
        {
            if (n is JsonArray items) { foreach (var item in items) Walk(item); return; }
            if (n is not JsonObject o || OfTheProgram(o)) return;
            if (o["en"] is JsonValue text && text.GetValueKind() == JsonValueKind.String && o.ContainsKey("fa") && !Formula().IsMatch(text.ToString()))
            {
                if (mark && !text.ToString().EndsWith(Mark, StringComparison.Ordinal)) o["en"] = text.ToString() + Mark;
                found.Add(o["en"]!.ToString());
            }
            foreach (var (_, value) in o) Walk(value);
        }
        Walk(node);
        return found;
    }

    private static string Around(string text, int at) => text.Length == 0 ? "nothing" : text[Math.Max(0, at - 60)..Math.Min(text.Length, at + 60)];

    [Theory]
    [InlineData(0), InlineData(1), InlineData(2), InlineData(3)]
    public async Task Every_text_of_every_definition_is_changed_published_and_served(int part)
    {
        var problems = new List<string>();
        var (containers, definitions, texts) = (0, 0, 0);
        foreach (var shipped in world.Package.Where((p, i) => i % 4 == part && Batch.Takes(p.Key)))
        {
            var name = $"{shipped.Kind} {shipped.Key}";
            var before = (JsonObject)JsonNode.Parse(shipped.PayloadJson)!;
            var e = world.NewEditor();
            var designer = new DefinitionDesigner(e.Definitions, new NoTypeChanges());
            var reference = $"core:{shipped.Kind}:{shipped.Key}{ServedDefinitions.StoredMark}";
            var after = (JsonObject)before.DeepClone();
            foreach (var (section, value) in before)
            {
                if (Texts(value).Count == 0) continue;
                Texts(after[section], mark: true);
                var (saved, error) = await designer.SetValueAsync(reference, DefinitionSections.PlaceOf(section, "").TrimEnd('/'), after[section]!.ToJsonString(), ShippedPackageWorld.User);
                if (!saved) problems.Add($"{name}, saving {section}: {error}");
            }
            var changed = Texts(after).Count(t => t.EndsWith(Mark, StringComparison.Ordinal));
            if (changed == 0) continue;   // it holds no text of its own
            if (await ServedDefinitions.FindAsync(e.Definitions, reference) is not { } found) { problems.Add($"{name} is not found after the save."); continue; }
            var id = found.Row.Id;
            var published = await e.Definitions.PublishAsync(id, (await e.Definitions.GetDraftAsync(id)).Value!.Info.Revision, ShippedPackageWorld.User);
            if (!published.Success)
            {
                problems.Add($"{name}, publish: {published.Code} {string.Join("; ", published.Errors?.Take(3).Select(x => $"{x.Pointer} {x.Message}") ?? [])}");
                await ShippedPackageWorld.DiscardAsync(e, id);
                continue;
            }
            (containers, texts) = (containers + 1, texts + changed);
            await e.Store.GetPublishedAsync(shipped.Kind, shipped.Key);   // what it takes from a module is that of the last publish
            foreach (var expected in DefinitionSections.Expand(shipped.Kind, shipped.Key, after).Definitions)
            {
                var served = await e.Store.GetPublishedAsync(expected.Kind, expected.Key);
                definitions++;
                if (served is not null && JsonNode.DeepEquals(InOneOrder(expected.PayloadJson), InOneOrder(served.PayloadJson))) continue;
                var (asked, given) = (InOneOrder(expected.PayloadJson).ToJsonString(), served is null ? "" : InOneOrder(served.PayloadJson).ToJsonString());
                var at = asked.Zip(given).TakeWhile(pair => pair.First == pair.Second).Count();
                problems.Add($"{name}, {expected.Kind} {expected.Key}: the users do not get the change: {Around(asked, at)} <> {Around(given, at)}");
            }
        }
        Assert.True(problems.Count == 0, $"{containers} containers, {definitions} definitions, {texts} texts; {problems.Count} not editable:\n{string.Join('\n', problems.Take(60))}");
        Assert.True(!Batch.Whole || containers > 110 && texts > 3000, $"{containers} containers, {definitions} definitions, {texts} texts");   // it tried what it says
    }

    /// <summary>The lookups by name: a model writes them as an object, and the store keeps the names of an object in its own order.</summary>
    internal static JsonNode InOneOrder(string payload)
    {
        var node = JsonNode.Parse(payload)!;
        if (node["parameters"]?["lookups"] is JsonArray lookups)
            node["parameters"]!["lookups"] = new JsonArray(lookups.OrderBy(l => (string?)l?["name"], StringComparer.Ordinal).Select(l => l?.DeepClone()).ToArray());
        return Sorted(node)!;
    }

    // a row set sorts the codes it gives, so the order they are written in says nothing
    private static JsonObject Codes(JsonObject codes) => new(codes.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => KeyValuePair.Create(c.Key,
        c.Value is JsonArray list ? new JsonArray(list.Select(Sorted).OrderBy(e => e?.ToJsonString(), StringComparer.Ordinal).ToArray()) : Sorted(c.Value))));

    private static JsonNode? Sorted(JsonNode? node) => node switch
    {
        JsonObject o => new JsonObject(o.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => KeyValuePair.Create(p.Key, p is { Key: "codes", Value: JsonObject codes } ? Codes(codes) : Sorted(p.Value)))),
        JsonArray a => new JsonArray(a.Select(Sorted).ToArray()),
        _ => node?.DeepClone(),
    };
}
