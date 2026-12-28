using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>A definition of an earlier version names a table and its columns where one of today names a model and its fields (tools/unify/test_model_targets.py holds the same cases).</summary>
public class OldTargetsTests
{
    private static JsonObject O(string json) => (JsonObject)JsonNode.Parse(json)!;

    /// <summary>A definition with a lookup to each table the cases below read through.</summary>
    private static JsonObject With(string rest) => O($$"""
        { "fields": [ { "slug": "worker", "type": "lookup", "target": "entity:Employee" }, { "slug": "account", "type": "lookup", "target": "entity:ApplicationUser" },
                      { "slug": "seller", "type": "lookup", "target": "entity:Vendor" }, { "slug": "place", "type": "lookup", "target": "desk.place" } ], {{rest}} }
        """);

    private static void Becomes(string expected, JsonNode? actual) => Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), actual), actual?.ToJsonString());

    [Fact]
    public void A_field_names_the_model_over_its_table()
    {
        var old = O("""
            { "fields": [
                { "slug": "worker", "type": "lookup", "target": "entity:Employee", "targetLabel": "{FirstName} {LastName}", "labelWith": "model",
                  "mustExist": { "where": { "IsActive": true }, "message": { "fa": "یافت نشد", "en": "Not found" } } },
                { "slug": "owner", "type": "reference", "targets": [ "entity:WorkOrder", "desk.ticket" ] } ] }
            """);
        var before = old.DeepClone();
        Becomes("""
            { "fields": [
                { "slug": "worker", "type": "lookup", "target": "organization.employee", "targetLabel": "{first-name} {last-name}", "labelWith": "model",
                  "mustExist": { "where": { "is-active": true }, "message": { "fa": "یافت نشد", "en": "Not found" } } },
                { "slug": "owner", "type": "reference", "targets": [ "work.work-order", "desk.ticket" ] } ] }
            """, OldTargets.Read(old));
        Assert.True(JsonNode.DeepEquals(before, old));   // the stored definition is not changed
    }

    [Theory]
    [InlineData("""[ { "name": "who", "field": "worker", "label": "{FirstName} {LastName}", "columns": { "job": "Position", "code": "PersonnelCode" } } ]""",
        """[ { "name": "who", "field": "worker", "label": "{first-name} {last-name}", "columns": { "job": "job-title", "code": "personnel-code" } } ]""")]
    [InlineData("""{ "who": "worker.LastName", "where": "place.name" }""", """{ "who": "worker.last-name", "where": "place.name" }""")]
    [InlineData("""[ { "name": "unit", "from": "unitId", "target": "entity:Department", "label": { "fa": "NameFa", "en": "Name" } } ]""",
        """[ { "name": "unit", "from": "unitId", "target": "organization.department", "label": { "fa": "name-fa", "en": "name" } } ]""")]
    [InlineData("""[ { "name": "unit", "via": "place", "field": "department", "label": "Name" } ]""", """[ { "name": "unit", "via": "place", "field": "department", "label": "name" } ]""")]
    [InlineData("""[ { "name": "job", "field": "account", "label": "{EmployeeId.Position}" } ]""", """[ { "name": "job", "field": "account", "label": "{employee-id.job-title}" } ]""")]
    public void A_lookup_of_a_list_names_fields(string old, string today)
        => Becomes(today, OldTargets.Read(With($"\"lookups\": {old}"))["lookups"]);

    [Theory]
    [InlineData("""{ "sort": [ "seller.Name" ], "search": [ "code", "seller.VendorCode" ] }""", """{ "sort": [ "seller.name" ], "search": [ "code", "seller.vendor-code" ] }""")]
    [InlineData("""{ "sort": [ "-seller.Name" ] }""", """{ "sort": [ "-seller.name" ] }""")]
    [InlineData("""{ "defaultSort": "seller.Name" }""", """{ "defaultSort": "seller.name" }""")]
    [InlineData("""{ "text": "{worker.FirstName} ({code})" }""", """{ "text": "{worker.first-name} ({code})" }""")]
    [InlineData("""{ "sort": [ "vendor.Name" ] }""", """{ "sort": [ "vendor.name" ] }""")]                     // a source that reads another model: by the name of the field
    [InlineData("""{ "sort": [ "place.Name" ] }""", """{ "sort": [ "place.Name" ] }""")]                       // the field names a model already
    [InlineData("""{ "note": "seller.Name" }""", """{ "note": "seller.Name" }""")]                             // not a text that names fields
    [InlineData("""{ "where": { "seller": "$own" }, "model": "entity:Vendor" }""", """{ "where": { "seller": "$own" }, "model": "supply.vendor" }""")]
    public void A_text_that_names_a_column_of_a_lookup_names_its_field(string old, string today)
        => Becomes(today, OldTargets.Read(With($"\"list\": {old}"))["list"]);

    [Fact]
    public void The_texts_of_a_link_list_and_a_followed_model_name_no_table()
    {
        Becomes("""[ { "name": "names", "field": "links", "model": "organization.discipline", "label": "name", "second": "name-fa", "active": "is-active" } ]""",
            OldTargets.Read(O("""{ "linkTexts": [ { "name": "names", "field": "links", "entity": "Discipline", "label": "Name", "second": "NameFa", "active": "IsActive" } ] }"""))["linkTexts"]);
        Becomes("""{ "field": "seller", "values": { "name": "{name}", "code": "{vendor-code}", "kind": "Vendor" } }""",
            OldTargets.Read(O("""{ "follows": { "entity": "Vendor", "field": "seller", "values": { "name": "{Name}", "code": "{VendorCode}", "kind": "Vendor" } } }"""))["follows"]);
    }

    [Fact]
    public void An_import_still_maps_columns()
    {
        const string import = """{ "stage": { "lookups": { "worker": { "code": "PersonnelCode", "name": "LastName" } }, "sort": [ "worker.LastName" ] } }""";
        Becomes(import, OldTargets.Read(With($"\"import\": {import}"))["import"]);
    }

    [Fact]
    public void A_definition_in_the_words_of_today_is_not_copied()
    {
        var today = O("""
            { "fields": [ { "slug": "worker", "type": "lookup", "target": "organization.employee", "targetLabel": "{first-name} {last-name}" } ],
              "lookups": [ { "name": "who", "field": "worker", "label": "last-name" } ], "sort": [ "worker.last-name" ], "text": "Read e.g. No.5 of the Annex." }
            """);
        Assert.Same(today, OldTargets.Read(today));
    }

    [Fact]
    public void A_table_has_one_model_and_a_column_one_field()
    {
        Assert.Equal("work.work-order", OldTargets.Model("entity:WorkOrder"));
        Assert.Equal("entity:Nothing", OldTargets.Model("entity:Nothing"));   // no model holds it
        Assert.Equal("desk.place", OldTargets.Model("desk.place"));
        Assert.Null(OldTargets.Model(null));
        Assert.Equal("WorkOrder", OldTargets.TableOf("work.work-order"));
        Assert.Equal("WorkOrder", OldTargets.TableOf("entity:WorkOrder"));
        Assert.Null(OldTargets.TableOf("desk.place"));

        Assert.Equal("stage", OldTargets.Field("WorkOrder", "Status"));        // named otherwise by the model
        Assert.Equal("tag-number", OldTargets.Field("Equipment", "TagNumber"));
        Assert.Equal("id", OldTargets.Field("Employee", "EmployeeId"));
        Assert.Equal("department", OldTargets.Field("Employee", "DepartmentId"));
        Assert.Equal("employee-id.job-title", OldTargets.Field("ApplicationUser", "EmployeeId.Position"));
    }

    [Fact]
    public void A_stored_reference_to_a_table_points_to_its_model()
    {
        Assert.Equal(new ReferenceValue("work.work-order", 3), ModelReferences.Parse("entity:WorkOrder/3"));
        Assert.Null(ModelReferences.Parse("entity:Nothing/3"));
    }

    [Fact]
    public void No_shipped_definition_is_changed()
        => Assert.Empty(ShippedDefinitions.Kinds().SelectMany(kind => ShippedDefinitions.All(kind))
            .Where(d => !JsonNode.DeepEquals(d.Payload, OldTargets.Read(d.Payload))).Select(d => $"{d.Kind} {d.Key}"));
}
