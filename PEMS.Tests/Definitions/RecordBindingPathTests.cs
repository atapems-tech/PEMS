using System.Text.Json.Nodes;
using PEMS.Web.Definitions;
using Xunit;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-845: a record binding `map` key may be a dot path, so one row feeds nested options (the counts of the folders of a rail).</summary>
public class RecordBindingPathTests
{
    [Fact]
    public void A_plain_name_sets_the_option_as_before()
    {
        var options = new JsonObject();
        PageRenderer.SetOption(options, "value", JsonValue.Create(5));
        Assert.Equal(5, (int)options["value"]!);
    }

    [Fact]
    public void A_dot_path_sets_a_nested_option_inside_an_array()
    {
        var options = (JsonObject)JsonNode.Parse("""{ "items": [ { "label": "Inbox" }, { "label": "Shared" } ] }""")!;
        PageRenderer.SetOption(options, "items.1.count", JsonValue.Create(3));
        Assert.Equal(3, (int)options["items"]![1]!["count"]!);
        Assert.Null(options["items"]![0]!["count"]);
    }

    [Fact]
    public void A_path_the_definition_did_not_declare_is_ignored()
    {
        var options = (JsonObject)JsonNode.Parse("""{ "items": [ { "label": "Inbox" } ] }""")!;
        PageRenderer.SetOption(options, "items.4.count", JsonValue.Create(1));
        PageRenderer.SetOption(options, "missing.count", JsonValue.Create(1));
        Assert.Single((JsonArray)options["items"]!);
        Assert.Null(options["missing"]);
    }
}
