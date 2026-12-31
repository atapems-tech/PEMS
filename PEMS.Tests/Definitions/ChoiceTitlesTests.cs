using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using static PEMS.Application.Definitions.JsonText;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1469: a list or a record shows the title of a choice, also under a second name, for borrowed choices and for a value list, never the stored word.</summary>
public sealed class ChoiceTitlesTests
{
    private static readonly ModelFieldLines Order = new((JsonObject)JsonNode.Parse("""
        { "model": { "module": "shop", "slug": "order" }, "fields": [
            { "slug": "kind", "choices": [ { "slug": "new", "title": { "fa": "نو", "en": "New" } } ] },
            { "slug": "old-kind", "choices": "shop.order.kind" }, { "slug": "maker", "choices": "used" },
            { "slug": "level", "type": "choice", "list": "shop.level" }, { "slug": "state", "type": "status" }, { "slug": "note", "type": "text" } ] }
        """)!);

    [Theory]
    [InlineData("kind", "shop.order.kind")]
    [InlineData("oldKind", "shop.order.old-kind")]
    [InlineData("orderKind", "shop.order.kind")]   // the second name of a field
    [InlineData("levelText", "shop.order.level")]
    [InlineData("state", "shop.order.state")]
    [InlineData("maker", null)]   // the words in use have no titles
    [InlineData("note", null)]
    [InlineData("elsewhere", null)]
    public void A_column_and_a_detail_name_the_titles_of_their_field(string name, string? titles)
    {
        var names = new Dictionary<string, string> { ["orderKind"] = "kind", ["levelText"] = "level", ["elsewhere"] = "gone" };
        Assert.Equal(titles, Str(Order.ListColumn(name, names, null)["labels"]));
        Assert.Equal(titles, Str(Order.DetailField(name, names)["labels"]));
    }

    [Fact]
    public void A_value_list_is_read_with_both_titles_whole_or_for_the_words_asked()
    {
        var level = ModelRecords.Parse("shop", "level", (JsonObject)JsonNode.Parse("""
            { "fields": [ { "slug": "code", "type": "text", "maxLength": 20 }, { "slug": "list", "type": "text", "maxLength": 20 },
                { "slug": "title", "type": "text", "maxLength": 50, "twin": "title-fa" }, { "slug": "title-fa", "type": "text", "maxLength": 50 } ] }
            """)!);
        var (whole, none) = RecordLookups.ListSql(level, null, "title", null);
        Assert.DoesNotContain("WHERE", whole);
        Assert.Contains(RecordFields.Shown(level, "title", "fa"), whole);
        Assert.Empty(none);
        var (some, values) = RecordLookups.ListSql(level, "levels", "title", ["high", "low"]);
        Assert.Contains($"{RecordSql.Column(level, "code")} IN (", some);
        Assert.Equal(["high", "low", "levels"], values);
    }

    [Fact]
    public void Every_shipped_list_shows_the_titles_of_its_choices()
    {
        var (seen, bare) = (0, new List<string>());
        foreach (var key in ShippedDefinitions.Keys("model"))
        {
            var payload = ShippedDefinitions.ContainerPayload("model", key);
            var fields = Lines(payload["fields"]).Where(f => Str(f["slug"]) is not null).ToDictionary(f => Str(f["slug"])!);
            var held = DefinitionSections.Expand("model", key, payload).Definitions.Select(d => (d.Kind, d.Key, Node: JsonNode.Parse(d.PayloadJson))).ToList();
            // the second names of the rows that are the model's own
            var rows = held.Where(d => d.Kind == "data-source" && Str(d.Node?["parameters"]?["model"]) == key)
                .ToDictionary(d => d.Key, d => d.Node!["parameters"]!["as"] as JsonObject);
            foreach (var table in held.Where(d => d.Kind is "page" or "component").SelectMany(d => Tables(d.Node)))
            {
                if (Str(table["url"]) is not { } url || !url.StartsWith("/d/", StringComparison.Ordinal) || !rows.TryGetValue(url[3..].Split('?', '$', '/')[0], out var names)) continue;
                foreach (var column in Lines(table["columns"]))
                {
                    if (Str(column["key"]) is not { } name || (fields.GetValueOrDefault(name) ?? fields.GetValueOrDefault(Str(names?[name]) ?? "")) is not { } field) continue;
                    if (field["choices"] is null && field["list"] is null && Str(field["type"]) != "status" || Str(field["choices"]) == "used") continue;
                    seen++;
                    if (column["labels"] is null) bare.Add($"{key} {url}: {name}");
                }
            }
        }
        Assert.Empty(bare);
        Assert.NotEqual(0, seen);
    }

    private static IEnumerable<JsonObject> Lines(JsonNode? list) => (list as JsonArray ?? []).OfType<JsonObject>();

    private static IEnumerable<JsonObject> Tables(JsonNode? node) => node switch
    {
        JsonObject o => (o["columns"] is JsonArray ? [o] : Array.Empty<JsonObject>()).Concat(o.SelectMany(p => Tables(p.Value))),
        JsonArray a => a.SelectMany(Tables),
        _ => [],
    };
}
