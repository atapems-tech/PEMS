using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>The label of a grid lookup, and the options of a user field.</summary>
public sealed class RecordLookupParameterTests
{
    [Fact]
    public void A_grid_lookup_label_is_a_name()
    {
        static IReadOnlyList<DefinitionFieldError> Check(string label) => new RecordGridProvider(null!).ValidateParameters((JsonObject)JsonNode.Parse($$"""
            { "recordType": "strategy.unit-plan", "fields": ["title", "department"], "lookups": [ { "name": "unit", "field": "department", "label": "{{label}}" } ] }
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
