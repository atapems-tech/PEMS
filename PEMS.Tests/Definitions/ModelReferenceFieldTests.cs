using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1302 (E1-A10 of SCRUM-1250, A8): a polymorphic reference of a model (<c>"type": "reference"</c>, <c>targets</c>), stored as <c>target/id</c> and labelled one read per target.
/// Synthetic data only.
/// </summary>
public sealed class ModelReferenceFieldTests
{
    private const string Attachment = """
        { "fields": [
            { "slug": "name", "type": "text", "maxLength": 200, "title": { "fa": "نام", "en": "Name" } },
            { "slug": "owner", "type": "reference", "targets": ["desk.ticket", "work.order", "assets.equipment"], "title": { "fa": "مالک", "en": "Owner" } } ] }
        """;

    private static IReadOnlyList<DefinitionFieldError> Check(string payload) => new ModelDefinitionKind().Validate(payload, new DefinitionLimits());

    private static RecordField Owner() => ModelRecords.Parse("docs", "attachment", Attachment).Field("owner")!;

    [Fact]
    public void A_reference_to_models_is_valid()
    {
        Assert.Empty(Check(Attachment));
        Assert.Equal(["desk.ticket", "work.order", "assets.equipment"], Owner().Targets);
        Assert.Equal("nvarchar(160)", Owner().SqlType);
        Assert.Equal(["desk.ticket", "work.order", "assets.equipment"], new ModelDefinitionKind().References(Attachment).Select(r => r.ToKey));
    }

    public static TheoryData<string, string> BadTargets => new()
    {
        { Attachment.Replace("[\"desk.ticket\", \"work.order\", \"assets.equipment\"]", "[]", StringComparison.Ordinal), "/fields/1/targets" },
        { Attachment.Replace("\"work.order\"", "\"workorder\"", StringComparison.Ordinal), "/fields/1/targets/1" },
        { Attachment.Replace("\"work.order\"", "\"entity:WorkOrder\"", StringComparison.Ordinal), "/fields/1/targets/1" },
        { Attachment.Replace("\"type\": \"reference\",", "\"type\": \"reference\", \"targetLabel\": \"name\",", StringComparison.Ordinal), "/fields/1/targetLabel" },   // each target has its own title
        { Attachment.Replace("\"work.order\"", "\"desk.ticket\"", StringComparison.Ordinal), "/fields/1/targets/1" },
        { Attachment.Replace("\"maxLength\": 200,", "\"maxLength\": 200, \"targets\": [\"desk.ticket\"],", StringComparison.Ordinal), "/fields/0/targets" },
    };

    [Theory]
    [MemberData(nameof(BadTargets))]
    public void Empty_or_unknown_targets_are_refused(string payload, string pointer) => Assert.Contains(Check(payload), e => e.Pointer == pointer);

    [Fact]
    public void The_value_round_trips()
    {
        Assert.Equal(new ReferenceValue("desk.ticket", 12), ModelReferences.Parse("desk.ticket/12"));
        Assert.Equal("desk.ticket/12", RecordValues.Convert(Owner(), "desk.ticket/12", null));
        Assert.Equal("assets.equipment/3", RecordValues.Convert(Owner(), "entity:Equipment/3", null));   // a value an earlier version stored
    }

    [Theory]
    [InlineData("hr.person/4")]
    [InlineData("desk.ticket")]
    [InlineData("desk.ticket/0")]
    [InlineData("desk.ticket/x")]
    public void A_value_whose_target_is_not_listed_is_refused(string value)
        => Assert.Equal("NotConvertible", RecordValues.Convert(Owner(), value, null)?.GetType().Name); // EntityJson is internal (pitfall 25)

    [Fact]
    public void Labels_are_read_once_per_target()
    {
        var groups = ModelReferences.Group(["desk.ticket/1", "work.order/9", "desk.ticket/2", "desk.ticket/1", null, "junk"]);
        Assert.Equal(2, groups.Count);
        Assert.Equal([1, 2], groups["desk.ticket"]);
        Assert.Equal([9], groups["work.order"]);
    }

    [Fact]
    public void The_derived_list_labels_the_reference_and_the_form_carries_it_hidden()
    {
        var info = ModelInfo.From(new PublishedDefinition(SlugKinds.Model, "docs.attachment", "core", 1, Attachment, "h", """{ "fa": "پیوست", "en": "Attachment" }"""))!;
        var lookup = ModelDefaults.Grid(info)["parameters"]!["lookups"]!.AsArray().Single(l => (string?)l!["field"] == "owner")!;
        Assert.Equal("owner_label", (string?)lookup["name"]);
        Assert.Null(lookup["label"]);   // each row is named by the title of its own model
        var input = ModelDefaults.FormField(info.Field("owner")!)!;   // IB5: a hidden input the address fills (?owner=m.x/5)
        Assert.Equal(("text", true), ((string?)input["kind"], (bool?)input["hidden"]));
    }
}
