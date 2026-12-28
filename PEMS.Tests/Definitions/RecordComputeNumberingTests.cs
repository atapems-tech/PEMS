using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-35: computed fields (an expression over values, worked out on create and update) and number patterns (the next number per prefix, filled by the insert).</summary>
public sealed class RecordComputeNumberingTests
{
    private const string Risk = """
        { "titleField": "code", "fields": [
            { "slug": "code", "type": "text", "maxLength": 30, "numbering": "RSK-{jyyyy}-{seq:4}", "required": true, "title": { "fa": "شماره", "en": "Number" } },
            { "slug": "likelihood", "type": "number", "min": 1, "max": 5, "title": { "fa": "احتمال", "en": "Likelihood" } },
            { "slug": "impact", "type": "number", "min": 1, "max": 5, "title": { "fa": "پیامد", "en": "Impact" } },
            { "slug": "score", "type": "number", "formula": "values.likelihood * values.impact", "title": { "fa": "امتیاز", "en": "Score" } },
            { "slug": "level", "type": "text", "formula": "values.score >= 15 ? 'high' : (values.score >= 8 ? 'medium' : 'low')", "title": { "fa": "سطح", "en": "Level" } } ] }
        """;

    private static IReadOnlyList<DefinitionFieldError> Check(string payload) => new ModelDefinitionKind().Validate(payload, new DefinitionLimits());

    [Fact]
    public void Computed_fields_follow_the_values_in_order()
    {
        Assert.Empty(Check(Risk));
        var type = ModelRecords.Parse("risk", "register", Risk);
        var row = new Dictionary<string, object?>(StringComparer.Ordinal) { ["likelihood"] = 4, ["impact"] = 4, ["score"] = 1 };
        Assert.Null(RecordComputed.Apply(type, row, "u", new DateTime(2026, 12, 3)));
        Assert.Equal(16, row["score"]);
        Assert.Equal("high", row["level"]);
    }

    [Fact]
    public void A_wrong_compute_or_numbering_is_refused()
    {
        Assert.Contains(Check(Risk.Replace("values.likelihood * values.impact", "values.likelihood * (")), e => e.Pointer == "/fields/3/formula");
        Assert.Contains(Check(Risk.Replace("values.likelihood * values.impact", "user.name")), e => e.Pointer == "/fields/3/formula");
        Assert.Contains(Check(Risk.Replace("RSK-{jyyyy}-{seq:4}", "RSK-{seq:4}-X")), e => e.Pointer == "/fields/0/numbering");
        Assert.Contains(Check(Risk.Replace("RSK-{jyyyy}-{seq:4}", "RSK %{seq:4}")), e => e.Pointer == "/fields/0/numbering");
    }

    [Fact]
    public void A_number_pattern_gives_its_prefix_and_width()
    {
        Assert.Equal("RSK-1405-", RecordNumbering.Prefix("RSK-{jyyyy}-{seq:4}", new DateTime(2026, 12, 3)));
        Assert.Equal("KM/2026/12/", RecordNumbering.Prefix("KM/{yyyy}/{mm}/{seq:3}", new DateTime(2026, 12, 3)));
        Assert.Equal(4, RecordNumbering.Width("RSK-{jyyyy}-{seq:4}"));
        Assert.Matches(RecordNumbering.ModelPattern, "SRV-{jyyyy}{jmm}-{seq:5}");
    }
}
