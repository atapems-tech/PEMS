using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1242: a template parameter default may name the page key (<c>${page}</c>); a list page leaves out the arguments that follow from its key.</summary>
public class TemplatePageDefaultTests
{
    private static readonly JsonObject Definition = (JsonObject)JsonNode.Parse("""
        {"parameters":{"id":{"type":"string","required":true,"default":"${page}"},"idField":{"type":"string","required":true,"default":"id"}},
         "regions":{"content":[{"id":"grid","component":"data-grid","inputs":{"id":"${id}","idField":"${idField}"}}]}}
        """)!;

    [Fact]
    public void A_page_default_takes_the_key_of_the_page()
    {
        var values = ComponentTemplate.Bind(Definition, new JsonObject(), "assets");
        Assert.Equal("assets", (string?)values["id"]);
        Assert.Equal("id", (string?)values["idField"]);
        var grid = ComponentTemplate.ExpandRegions(Definition, null, "assets")["content"]![0]!;
        Assert.Equal("assets", (string?)grid["inputs"]!["id"]);
    }

    [Fact]
    public void A_written_argument_wins_and_without_a_page_the_default_is_missing()
    {
        Assert.Equal("grid-a", (string?)ComponentTemplate.Bind(Definition, new JsonObject { ["id"] = "grid-a" }, "assets")["id"]);
        Assert.Throws<ComponentTemplateException>(() => ComponentTemplate.Bind(Definition, new JsonObject()));   // required, and no page gives it
    }
}
