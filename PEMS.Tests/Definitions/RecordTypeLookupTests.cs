using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>The lookups of a record type, the label of a grid lookup, and the options of a user field.</summary>
public sealed class RecordTypeLookupTests
{
    private const string Payload = """
        { "titleField": "title",
          "fields": [
            { "name": "title", "type": "text", "maxLength": 200, "required": true, "title": { "fa": "عنوان", "en": "Title" } },
            { "name": "departmentId", "type": "lookup", "target": "desk.department", "title": { "fa": "واحد", "en": "Unit" } },
            { "name": "parentId", "type": "lookup", "target": "strategy-goal", "title": { "fa": "هدف بالادست", "en": "Parent goal" } } ] }
        """;

    [Fact]
    public void A_lookup_names_a_model_or_a_record_type()
    {
        var kind = new RecordTypeKind();
        Assert.Empty(kind.Validate(Payload, new DefinitionLimits()));
        Assert.Equal(["desk.department", "strategy-goal"], kind.References(Payload).Select(r => r.ToKey).Order(StringComparer.Ordinal));
        Assert.Null(RecordTypeKind.Parse("desk-request", Payload).Field("departmentId")!.TargetLabel);
        Assert.Contains(kind.Validate(Payload.Replace("desk.department", "entity:Department", StringComparison.Ordinal), new DefinitionLimits()), e => e.Pointer == "/fields/1/target");
    }

    [Fact]
    public void A_grid_lookup_label_is_a_name()
    {
        static IReadOnlyList<DefinitionFieldError> Check(string label) => new RecordGridProvider(null!).ValidateParameters((JsonObject)JsonNode.Parse($$"""
            { "recordType": "strategy-unit-plan", "fields": ["title", "departmentId"], "lookups": [ { "name": "unit", "field": "departmentId", "label": "{{label}}" } ] }
            """)!);
        Assert.Empty(Check("name"));
        Assert.Contains(Check("name; DROP"), e => e.Pointer == "/lookups/0");
    }

    [Fact]
    public void User_options_take_only_activeOnly_as_true_or_false()
    {
        var users = new UserOptionsProvider(null!);
        Assert.Equal("user-options", users.Key);
        Assert.Null(users.AllowedRoles);
        Assert.Empty(users.ValidateParameters(null));
        Assert.Empty(users.ValidateParameters((JsonObject)JsonNode.Parse("""{ "activeOnly": false }""")!));
        Assert.Contains(users.ValidateParameters((JsonObject)JsonNode.Parse("""{ "activeOnly": "yes" }""")!), e => e.Pointer == "/activeOnly");
    }
}
