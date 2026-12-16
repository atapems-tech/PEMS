using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1006 (ADR-0017): a record lookup to a platform entity ("entity:Department"), its checks against the entity catalog, the grid lookup label, and the options of a user field.</summary>
public sealed class RecordEntityLookupsTests
{
    private const string Payload = """
        { "titleField": "title",
          "fields": [
            { "name": "title", "type": "text", "maxLength": 200, "required": true, "title": { "fa": "عنوان", "en": "Title" } },
            { "name": "departmentId", "type": "lookup", "target": "entity:Department", "title": { "fa": "واحد", "en": "Unit" } },
            { "name": "parentId", "type": "lookup", "target": "strategy-goal", "title": { "fa": "هدف بالادست", "en": "Parent goal" } },
            { "name": "owner", "type": "user", "title": { "fa": "مسئول", "en": "Owner" } } ] }
        """;

    [Fact]
    public void A_lookup_may_name_a_platform_entity_and_only_record_types_are_references()
    {
        Assert.Empty(new RecordTypeKind().Validate(Payload, new DefinitionLimits()));
        var refs = new RecordTypeKind().References(Payload);
        Assert.Contains(refs, r => r is { ToKind: "record-type", ToKey: "strategy-goal" });
        Assert.DoesNotContain(refs, r => r.ToKey.StartsWith("entity:", StringComparison.Ordinal));

        var lower = Payload.Replace("entity:Department", "entity:department", StringComparison.Ordinal);
        Assert.Contains(new RecordTypeKind().Validate(lower, new DefinitionLimits()), e => e.Pointer == "/fields/1/target");
    }

    [Theory]
    [InlineData("entity:Department", "Department")]
    [InlineData("entity:Employee", "Employee")]
    [InlineData("strategy-goal", null)]
    [InlineData(null, null)]
    public void EntityName_reads_the_entity_of_an_entity_target(string? target, string? expected)
        => Assert.Equal(expected, RecordEntityLookups.EntityName(target));

    [Fact]
    public void The_catalog_decides_whether_an_entity_target_can_be_used()
    {
        var catalog = EntityCatalog.Default();
        Assert.Null(RecordEntityLookups.Problem(catalog, "Department"));
        Assert.Null(RecordEntityLookups.Problem(catalog, "Department", "Name"));
        Assert.Null(RecordEntityLookups.Problem(catalog, "Employee", "PersonnelCode"));
        Assert.Contains("not an entity of the catalog", RecordEntityLookups.Problem(catalog, "NoSuchThing"));
        Assert.Contains("not a whole number", RecordEntityLookups.Problem(catalog, "DefinitionGrantSummary"));   // a text key cannot be stored in a lookup
        Assert.Contains("not a readable property", RecordEntityLookups.Problem(catalog, "Department", "Secret"));
    }

    [Fact]
    public void A_grid_lookup_label_may_be_an_entity_property_name()
    {
        var grid = new RecordGridProvider(null!);
        Assert.Empty(grid.ValidateParameters((JsonObject)JsonNode.Parse("""{ "recordType": "strategy-unit-plan", "fields": ["title", "departmentId"], "lookups": [ { "name": "unit", "field": "departmentId", "label": "Name" } ] }""")!));
        Assert.Contains(grid.ValidateParameters((JsonObject)JsonNode.Parse("""{ "recordType": "strategy-unit-plan", "fields": ["title", "departmentId"], "lookups": [ { "name": "unit", "field": "departmentId", "label": "Name; DROP" } ] }""")!), e => e.Pointer == "/lookups/0");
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
