using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250: the grid count that lists composed texts, and the tables, the row access and the order of the writes of the shipped crews. No database.
/// </summary>
public sealed class OrganizationCrewShippedTests
{
    private static JsonObject Json(string text) => JsonNode.Parse(text)!.AsObject();

    private static List<DefinitionFieldError> Checked(string counts)
    {
        var errors = new List<DefinitionFieldError>();
        RecordReadColumns.Check(Json("{ \"counts\": [ " + counts + " ] }"), [], errors);
        return errors;
    }

    [Fact]
    public void A_list_count_takes_a_text_of_placeholders_instead_of_a_field()
    {
        Assert.Empty(Checked("""{ "name": "people", "model": "shop.line", "parent": "order", "measure": "list", "text": "{buyer.first-name} ({kind})", "separator": "; ", "order": "line-no" }"""));
        Assert.Empty(Checked("""{ "name": "ids", "model": "shop.line", "parent": "order", "measure": "list", "field": "kind" }"""));   // the plain list

        Assert.Contains(Checked("""{ "name": "people", "model": "shop.line", "parent": "order", "measure": "list", "text": "{kind}", "field": "kind" }"""), e => e.Pointer.EndsWith("/field"));
        Assert.Contains(Checked("""{ "name": "people", "model": "shop.line", "parent": "order", "measure": "list", "text": "no placeholder" }"""), e => e.Pointer.EndsWith("/text"));
        Assert.Contains(Checked("""{ "name": "people", "model": "shop.line", "parent": "order", "measure": "list", "text": "{kind} {" }"""), e => e.Pointer.EndsWith("/text"));
        Assert.Contains(Checked("""{ "name": "people", "model": "shop.line", "parent": "order", "measure": "list", "text": "{kind}", "separator": "" }"""), e => e.Pointer.EndsWith("/separator"));
        Assert.Contains(Checked("""{ "name": "people", "model": "shop.line", "parent": "order", "text": "{kind}" }"""), e => e.Pointer.EndsWith("/text"));   // only a list has a text
    }

    [Fact]
    public void The_text_of_a_child_row_is_its_columns_between_the_fixed_parts_trimmed()
    {
        var type = ModelRecords.Parse("shop", "line", """{ "fields": [ { "slug": "kind", "type": "text", "title": { "fa": "نوع", "en": "Kind" } }, { "slug": "line-no", "type": "number", "title": { "fa": "ردیف", "en": "No" } } ] }""");
        var parameters = new List<object?>();
        string Param(object? value) { parameters.Add(value); return "@p" + (parameters.Count - 1); }

        var sql = RecordListTexts.Sql(type, "{line-no}: {kind}!", Param);

        Assert.Equal("LTRIM(RTRIM(CONCAT(N'', COALESCE(CONVERT(nvarchar(400), [line-no]), N''), @p0, COALESCE(CONVERT(nvarchar(400), [kind]), N''), @p1)))", sql);
        Assert.Equal(new object?[] { ": ", "!" }, parameters);
        Assert.Null(RecordListTexts.Unknown(type, "{line-no} {kind}"));
        Assert.Equal("{nope}", RecordListTexts.Unknown(type, "{kind} {nope}"));
        Assert.Equal("{kind.name}", RecordListTexts.Unknown(type, "{kind.name}"));   // a field is of the model a lookup points to; kind is no lookup
    }

    [Fact]
    public void The_two_models_adopt_the_crew_tables_and_show_their_rows_to_the_crew_permissions()
    {
        var crew = ShippedDefinitions.Payload("model", "organization.crew");
        var member = ShippedDefinitions.Payload("model", "organization.crew-member");

        Assert.Equal("Crews", crew["adopt"]!["table"]!["name"]!.GetValue<string>());
        Assert.Equal("CrewMembers", member["adopt"]!["table"]!["name"]!.GetValue<string>());
        Assert.True(crew["adopt"]!["write"]!.GetValue<bool>() && member["adopt"]!["write"]!.GetValue<bool>());
        Assert.Equal("none", crew["rowAccess"]!["default"]!.GetValue<string>());
        Assert.Equal(new[] { "Crew.View", "Crew.Create", "Crew.Edit" }, crew["rowAccess"]!["rules"]!.AsArray().Select(r => r!["permission"]!.GetValue<string>()));
        Assert.Equal(new[] { "Crew.View", "Crew.Edit" }, member["rowAccess"]!["rules"]!.AsArray().Select(r => r!["permission"]!.GetValue<string>()));
    }

    /// <summary>The steps run outside one transaction, so the line the gate writes about a refusal stays.</summary>
    [Theory]
    [InlineData("crew-create")]
    [InlineData("crew-add-member")]
    [InlineData("crew-remove-member")]
    [InlineData("work-order-create-crew")]
    public void The_gate_of_the_work_order_decides_before_a_crew_is_written_and_the_change_is_logged(string action)
    {
        var parameters = ShippedDefinitions.Payload("action", action)["parameters"]!;
        var steps = parameters["steps"]!.AsArray().ToList();

        Assert.False((bool)parameters["transaction"]!);
        var gate = steps.FindIndex(s => (string?)s!["parameters"]!["gate"] == "requirements");
        Assert.InRange(gate, 0, steps.FindIndex(s => (string?)s!["handler"] is "record.create" or "record.save" or "record.update-where") - 1);
        Assert.Equal(("record.create", "work.order-change"), ((string?)steps[^1]!["handler"], (string?)steps[^1]!["parameters"]!["model"]));
    }
}
