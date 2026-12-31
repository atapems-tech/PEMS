using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>Which form of a model takes one more field, and why another does not. Synthetic definitions only.</summary>
public sealed class FormSavesTests
{
    [Theory]
    [InlineData("""{ "actionKey": "note" }""", null)]                                             // the action beside the form writes the row
    [InlineData("""{ "actionKey": "both" }""", "designer.savesElsewhere")]                        // a button of a page runs it too
    [InlineData("""{ "actionKey": "shop.order.create" }""", null)]                                // by the name of the action it saves what it shows
    [InlineData("""{ "actionKey": "shop.supplier.create" }""", "designer.savesElsewhere")]        // that is a record of another model
    [InlineData("""{ "step": "approve" }""", "designer.savesStep")]
    [InlineData("""{ "save": { "handler": "operation.invoke" } }""", "designer.savesByProgram")]
    [InlineData("""{ "save": { "steps": [ { "handler": "record.create", "model": "shop.note", "map": [ "text" ] } ] } }""", "designer.savesOther")]
    [InlineData("""{ "save": { "steps": [ { "handler": "record.update", "map": [ "code" ] }, { "handler": "record.create", "model": "shop.note", "map": [ "text" ] } ] } }""", null)]
    public void A_form_takes_a_field_when_it_writes_a_record_of_its_model_and_else_says_why_not(string form, string? refused)
    {
        var root = (JsonObject)JsonNode.Parse($$"""
            { "form": { "ask": {{form}} },
              "actions": { "note": { "handler": "record.update", "map": { "code": "code" } }, "both": { "handler": "record.update", "map": { "code": "code" } } },
              "list": { "orders": { "buttons": [ { "url": "/a/both?id={id}" } ] } } }
            """)!;
        var (line, why) = new FormSaves(root, "ask", "shop.order").Take("amount", null);
        Assert.Equal((refused is null ? "amount" : null, refused), ((string?)line, why));
    }

    [Fact]
    public void A_step_that_names_another_model_beside_its_inputs_takes_no_field()
    {
        var root = (JsonObject)JsonNode.Parse("""{ "form": { "ask": { "save": { "steps": [ { "handler": "record.update", "model": "shop.package", "parameters": { "map": { "stage": "stage" } } } ] } } } }""")!;
        Assert.Equal("designer.savesOther", new FormSaves(root, "ask", "shop.order").Refused);
    }

    [Fact]
    public void A_field_the_form_fills_in_another_way_is_not_written_twice()
    {
        var root = (JsonObject)JsonNode.Parse("""{ "form": { "ask": { "save": { "steps": [ { "handler": "record.update", "map": { "total": "amount" }, "values": { "total": "step:v.total" } } ] } } } }""")!;
        Assert.Equal("designer.savedAlready", new FormSaves(root, "ask", "shop.order").Take("amount", null).Refused);
    }
}
