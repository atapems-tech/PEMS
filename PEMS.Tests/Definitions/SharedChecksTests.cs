using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1445: the checks and refusals many engine parts share: each entry of a list at its place, and the reason of a separation-of-duties refusal. Synthetic, no database.</summary>
public sealed class SharedChecksTests
{
    private static List<DefinitionFieldError> Palette(string json)
    {
        var errors = new List<DefinitionFieldError>();
        ModelLinks.ValidatePalette(JsonNode.Parse(json), "/palette", errors);
        return errors;
    }

    [Fact]
    public void An_entry_that_is_no_object_is_refused_at_its_place_and_the_others_are_still_checked()
    {
        var errors = Palette("""[ "x", { "url": "/a", "icon": "bi-plus", "title": { "fa": "الف", "en": "A" } }, { "url": "//evil", "icon": "plus", "title": { "en": "A" } } ]""");

        Assert.Equal([("/palette/0", "wrong-type"), ("/palette/2/url", "required"), ("/palette/2/icon", "required"), ("/palette/2/title", "required")], errors.Select(e => (e.Pointer, e.Code)));
    }

    [Theory]
    [InlineData("", "Under the separation-of-duties policy you may not do this.")]
    [InlineData("The same person asked for it.", "The same person asked for it.")]
    public void A_separation_of_duties_refusal_tells_the_reason_of_the_decision(string detail, string expected)
        => Assert.Equal(expected, RefusalTexts.Sod(new AccessDecision { Detail = detail }).Resolve(new System.Globalization.CultureInfo("en")));
}
