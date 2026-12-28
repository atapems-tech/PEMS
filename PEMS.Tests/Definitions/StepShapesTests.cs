using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1444: a step that is written short gives the same step as before (tools/unify/test_step_shapes.py holds the same cases).</summary>
public class StepShapesTests
{
    private const string Head = """ "model": { "module": "shop", "slug": "order" } """;

    private static JsonObject O(string json) => (JsonObject)JsonNode.Parse(json)!;

    private static JsonObject Whole(string step, string head = Head)
        => (JsonObject)StepShapes.Whole(O($$"""{ {{head}}, "actions": { "shop-close": { "steps": [ {{step}} ] } } }"""))["actions"]!["shop-close"]!["steps"]![0]!;

    private static void Same(string expected, JsonObject actual)
        => Assert.True(JsonNode.DeepEquals(O(expected), actual), actual.ToJsonString());

    /// <summary>The row sets of a source or a step (tools/unify/test_step_shapes.py holds the same case).</summary>
    [Fact]
    public void A_short_row_set_is_written_out()
    {
        static JsonObject Of(string set)
            => (JsonObject)StepShapes.Whole(O($$"""{ {{Head}}, "sources": { "a": { "sets": { "lines": {{set}} } } } }"""))["sources"]!["a"]!["sets"]!["lines"]!;
        const string Whole = """
            { "model": "shop.order", "fields": { "id": "id", "workOrder": "work-order", "size": "quantity" },
            "join": { "stock": { "set": "stocks", "on": { "item": "row.item", "store": "row.store" } }, "unit": { "set": "units", "on": "row.unit" } },
            "by": { "field": "order", "set": "orders", "column": "id" },
            "codes": { "blocking": [{ "list": "row.issues" }, { "code": "Missing", "when": "isEmpty(stock)" }, { "code": "Late", "when": "row.late" }, { "code": "list", "when": "row.held" }] },
            "group": { "by": ["item"], "measures": { "gross": { "fn": "sum", "expr": "row.gross" }, "lines": { "fn": "count", "expr": "1" },
            "wrong": { "fn": "count", "expr": "1", "when": "row.wrong" }, "net": { "fn": "sum", "expr": "row.gross - 1" } } } }
            """;
        Same(Whole, Of("""
            { "model": "shop.order", "fields": ["id", "workOrder", { "size": "quantity" }], "join": { "stock": { "set": "stocks", "on": ["item", "store"] }, "unit": { "set": "units", "on": "row.unit" } },
            "by": { "order": "orders" }, "codes": { "blocking": ["row.issues", { "Missing": "isEmpty(stock)", "Late": "row.late" }, { "code": "list", "when": "row.held" }] },
            "group": { "by": ["item"], "measures": { "gross": "sum", "lines": "count", "wrong": { "fn": "count", "when": "row.wrong" }, "net": { "fn": "sum", "expr": "row.gross - 1" } } } }
            """));
        Same(Whole, Of(Whole));
        Same("""{ "entity": "Order", "fields": { "WorkOrder": "WorkOrder" }, "by": { "field": "order", "set": "a", "column": "b" } }""",
            Of("""{ "entity": "Order", "fields": ["WorkOrder"], "by": { "order": "a.b" } }"""));   // an entity has its own names
    }

    [Theory]
    // the parameters stand on the step itself; the parameter "values" is written "compute"
    [InlineData("""{ "as": "sum", "handler": "values.compute", "when": "values.a == '1'", "compute": { "b": "1 + 1" }, "values": { "a": "field:a" } }""",
        """{ "as": "sum", "handler": "values.compute", "when": "values.a == '1'", "parameters": { "values": { "b": "1 + 1" } }, "values": { "a": "field:a" } }""")]
    [InlineData("""{ "handler": "record.read", "recordType": "shop.line", "match": { "order": "id" } }""",
        """{ "handler": "record.read", "parameters": { "recordType": "shop.line", "match": { "order": "id" } } }""")]
    // the model the step stands in, and the posted record
    [InlineData("""{ "handler": "workflow.transition", "values": { "actionType": "literal:close" } }""",
        """{ "handler": "workflow.transition", "parameters": { "recordType": "shop.order" }, "values": { "actionType": "literal:close", "id": "field:id" } }""")]
    [InlineData("""{ "handler": "record.update-where", "where": { "owner": "param:id" }, "set": { "is-active": false } }""",
        """{ "handler": "record.update-where", "parameters": { "recordType": "shop.order", "where": { "owner": "param:id" }, "set": { "is-active": false } } }""")]
    // the record a step works on
    [InlineData("""{ "handler": "record.read", "recordType": "shop.line", "id": "step:made.id" }""",
        """{ "handler": "record.read", "parameters": { "recordType": "shop.line" }, "values": { "id": "step:made.id" } }""")]
    [InlineData("""{ "handler": "record.attach", "id": "made" }""", """{ "handler": "record.attach", "parameters": { "id": "made" } }""")]
    [InlineData("""{ "handler": "rows.read", "source": "lines", "first": [ "code", { "text": "name" } ] }""",
        """{ "handler": "rows.read", "parameters": { "source": "lines", "first": { "code": "code", "text": "name" } } }""")]
    // what the designer writes under "parameters" is joined with what stands on the step
    [InlineData("""{ "handler": "record.create", "gate": "create", "map": { "a": "a" }, "parameters": { "recordType": "shop.order", "map": { "b": "b" } } }""",
        """{ "handler": "record.create", "parameters": { "recordType": "shop.order", "map": { "b": "b", "a": "a" }, "gate": "create" } }""")]
    public void A_short_step_is_written_out(string written, string expected) => Same(expected, Whole(written));

    [Theory]
    [InlineData("""{ "handler": "record.create", "parameters": { "recordType": "shop.line", "map": { "a": "a" } }, "values": { "a": "field:b" } }""")]
    [InlineData("""{ "handler": "values.compute", "parameters": { "values": { "a": "1" } } }""")]
    [InlineData("""{ "handler": "values.compute", "other": 1 }""")]             // no parameter of the handler: the check of the steps refuses it
    [InlineData("""{ "handler": "shop.unknown", "compute": { "a": "1" } }""")]
    [InlineData("""{ "handler": "record.read", "parameters": "x", "gate": "read" }""")]
    public void What_is_written_out_or_wrong_stays_as_it_is(string written) => Same(written, Whole(written));

    [Fact]
    public void Outside_a_model_a_step_names_its_record_type()
        => Same("""{ "handler": "record.create", "parameters": { "map": { "a": "a" } } }""",
            Whole("""{ "handler": "record.create", "map": { "a": "a" } }""", """ "module": { "slug": "shop" } """));

    [Fact]
    public void The_stored_sections_are_not_changed_and_sections_without_steps_are_given_back()
    {
        var stored = O($$"""{ {{Head}}, "form": { "shop-close": { "save": { "steps": [ { "handler": "record.toggle" } ] } } } }""");
        var before = stored.ToJsonString();
        var whole = StepShapes.Whole(stored);
        Assert.Equal(before, stored.ToJsonString());
        Assert.NotEqual(before, whole.ToJsonString());
        Assert.True(JsonNode.DeepEquals(whole, StepShapes.Whole(whole)));   // written out twice is the same
        var plain = O($$"""{ {{Head}}, "form": { "wizard": { "steps": [ { "title": "a" } ] } } }""");
        Assert.Same(plain, StepShapes.Whole(plain));
    }

    [Fact]
    public void A_container_gives_the_action_with_its_whole_steps()
    {
        var held = DefinitionSections.Expand("model", "shop.order", O($$"""
            { {{Head}}, "actions": { "shop-close": { "title": { "en": "Close", "fa": "بستن" }, "steps": [ { "as": "order", "handler": "record.read" } ] } } }
            """)).Definitions.Single(d => d.Key == "shop-close");
        var step = (JsonObject)JsonNode.Parse(held.PayloadJson)!["parameters"]!["steps"]![0]!;
        Same("""{ "as": "order", "handler": "record.read", "parameters": { "recordType": "shop.order" }, "values": { "id": "field:id" } }""", step);
    }

    [Fact]
    public void An_edit_of_the_action_of_a_short_form_keeps_what_the_other_short_steps_do()   // a form gives its action too: an edit of one writes the entry out
    {
        var payload = O($$"""
            { {{Head}}, "fields": [ { "slug": "note", "type": "text", "title": { "en": "Note", "fa": "یادداشت" } } ],
              "form": { "order-note": { "title": { "en": "Note", "fa": "یادداشت" }, "fields": [ "note" ], "save": { "steps": [
                { "as": "order", "handler": "record.read" },
                { "handler": "record.update", "writes": [ "note" ], "gate": "note", "map": { "by": "author" }, "values": { "by": "context:employeeId" } }
              ] } } } }
            """);
        SectionedDefinition Action() => DefinitionSections.Expand("model", "shop.order", payload).Definitions.Single(d => d.Kind == "action");
        var before = O(Action().PayloadJson);
        Same("""
            { "handler": "record.update", "parameters": { "recordType": "shop.order", "gate": "note", "map": { "note": "note", "by": "author" } },
              "values": { "note": "field:note", "by": "context:employeeId", "id": "field:id" } }
            """, (JsonObject)before["parameters"]!["steps"]![1]!);
        var form = DefinitionSections.Expand("model", "shop.order", payload).Definitions.Single(d => d.Kind == "form");
        var edited = O(form.PayloadJson);
        edited["columns"] = 1;
        Assert.Null(DefinitionSections.Replace("model", payload, form, edited));
        Assert.True(JsonNode.DeepEquals(before, O(Action().PayloadJson)), Action().PayloadJson);
    }

    [Fact]
    public void Every_shipped_step_reaches_the_engine_with_its_parameters_in_one_place()
    {
        var own = new HashSet<string> { "as", "handler", "parameters", "values", "when", "afterRefusal" };
        var steps = ShippedDefinitions.All("action").Select(d => d.Payload["parameters"]?["steps"]).OfType<JsonArray>()
            .SelectMany(s => s).OfType<JsonObject>().ToList();
        Assert.True(steps.Count > 500, "the package was read: " + steps.Count);
        Assert.All(steps, step => Assert.Empty(step.Select(p => p.Key).Except(own)));
    }
}
