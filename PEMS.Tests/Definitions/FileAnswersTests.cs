using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Controllers;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1480: what answers at <c>GET /x/{key}</c>.</summary>
public sealed class FileAnswersTests
{
    [Theory]
    [InlineData("operation-file"), InlineData("pdf"), InlineData(WorkbookProvider.ProviderKey), InlineData(RowsJsonProvider.ProviderKey), InlineData(ObjectJsonProvider.ProviderKey)]
    [InlineData(LinkToProvider.ProviderKey), InlineData(CodeImageProvider.ProviderKey), InlineData(RecordObjectProvider.ProviderKey), InlineData(RowsTreeProvider.ProviderKey)]
    public void A_file_provider_has_its_answer(string provider) => Assert.NotNull(FileAnswers.Of(provider));

    [Theory]
    [InlineData(null), InlineData("record"), InlineData("Pdf")]
    public void Another_provider_does_not_answer_here(string? provider) => Assert.Null(FileAnswers.Of(provider));

    [Fact]
    public void Every_shipped_layout_is_a_source_that_answers()
    {
        var layouts = ShippedDefinitions.All("data-source").Select(d => (JsonObject)JsonNode.Parse(d.PayloadJson)!).Where(d => d["parameters"]?["layout"] is JsonObject).ToList();
        Assert.NotEmpty(layouts);
        Assert.All(layouts, d => Assert.NotNull(FileAnswers.Of((string?)d["provider"])));
    }
}
