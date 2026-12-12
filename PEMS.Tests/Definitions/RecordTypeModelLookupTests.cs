using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1302 (G-LK): a record type may look up a model (m.x), resolved by the same registry as any lookup. Synthetic data only.</summary>
public sealed class RecordTypeModelLookupTests
{
    private const string Objective = """
        { "titleField": "title", "fields": [
            { "name": "title", "type": "text", "maxLength": 100, "title": { "fa": "عنوان", "en": "Title" } },
            { "name": "indicatorId", "type": "lookup", "target": "kpi.indicator", "title": { "fa": "شاخص", "en": "Indicator" } },
            { "name": "groupId", "type": "lookup", "target": "kpi-group", "title": { "fa": "گروه", "en": "Group" } } ] }
        """;

    [Fact]
    public void A_record_type_lookup_may_name_a_model()
    {
        Assert.Empty(new RecordTypeKind().Validate(Objective, new DefinitionLimits()));
        Assert.Equal("kpi.indicator", RecordTypeKind.Parse("kpi-objective", Objective).Field("indicatorId")!.Target);
    }

    [Fact]
    public void The_reference_names_the_model_kind_for_a_model_and_the_record_type_kind_otherwise()
    {
        var refs = new RecordTypeKind().References(Objective);
        Assert.Contains(refs, r => r.ToKind == SlugKinds.Model && r.ToKey == "kpi.indicator");
        Assert.Contains(refs, r => r.ToKind == "record-type" && r.ToKey == "kpi-group");
    }

    [Theory]
    [InlineData("Kpi.Indicator")]
    [InlineData("kpi.")]
    public void A_target_that_is_neither_is_refused(string target)
        => Assert.Contains(new RecordTypeKind().Validate(Objective.Replace("kpi.indicator", target, StringComparison.Ordinal), new DefinitionLimits()), e => e.Pointer == "/fields/1/target");
}
