using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1250 (wave 2d): the discipline code of a VDR item is trimmed and upper-cased as the details edit did before the service went.</summary>
public sealed class VdrDisciplineCodeShippedTests
{
    [Fact]
    public void The_discipline_code_field_trims_and_upper_cases()
    {
        var field = ShippedDefinitions.Payload("model", "vdr.item")["fields"]!.AsArray().OfType<JsonObject>().Single(f => f["slug"]!.GetValue<string>() == "discipline-code");
        Assert.Equal(new[] { "trim", "upper" }, field["normalize"]!.AsArray().Select(n => n!.GetValue<string>()));
    }
}
