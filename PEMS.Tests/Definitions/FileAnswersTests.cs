using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>What answers at <c>GET /x/{key}</c>.</summary>
public sealed class FileAnswersTests
{
    private static readonly List<string> Sources = ShippedKinds.OptionsProviders().OfType<IFileSource>().Select(p => p.Key).ToList();

    [Fact]
    public void The_providers_that_answer_themselves_are_known()
        => Assert.Equal(new[] { "code-image", "link-to", "object-json", "pdf", "record-object", "rows-json", "rows-tree", "workbook" }, Sources.Order());

    [Fact]
    public void Every_shipped_layout_is_a_source_that_answers()
    {
        var layouts = ShippedDefinitions.All("data-source").Select(d => (JsonObject)JsonNode.Parse(d.PayloadJson)!).Where(d => d["parameters"]?["layout"] is JsonObject).ToList();
        Assert.NotEmpty(layouts);
        Assert.All(layouts, d => Assert.Contains((string?)d["provider"], Sources));
    }
}
