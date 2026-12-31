using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1469: the search of a shipped list has a text to look in: a text field of its rows, or a field of the row a lookup points to. A search
/// that names a lookup alone finds nothing out, whatever is typed. No database.</summary>
public sealed class SearchedListsShippedTests
{
    [Fact]
    public void A_search_names_a_text()
    {
        var wrong = new List<string>();
        foreach (var source in ShippedDefinitions.All("data-source"))
        {
            var payload = source.Envelope["payload"]!;
            if ((string?)payload["provider"] != "record" || payload["parameters"] is not JsonObject p || p["search"] is not JsonArray { Count: > 0 } searched) continue;
            var parts = ((string)p["model"]!).Split('.');
            var model = ModelRecords.Parse(parts[0], parts[1], ShippedDefinitions.Payload("model", (string)p["model"]!));
            if (!searched.Any(name => ((string)name!).Contains('.') || model.Field((string)name!)?.IsText == true)) wrong.Add(source.Key);
        }
        Assert.Empty(wrong);
    }
}
