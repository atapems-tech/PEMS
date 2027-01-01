using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>A form that takes a step of a flow, a part that follows the filters of its page, and the word for what a model derives (tools/unify/test_short_forms.py holds the same cases).</summary>
public class ShortFormsTests
{
    private const string Model = "shop.order";

    private static readonly ModelFieldLines Order = new(O("""{ "model": { "module": "shop", "slug": "order" }, "fields": [ { "slug": "due-date", "type": "date" } ] }"""));

    private static JsonObject O(string json) => (JsonObject)JsonNode.Parse(json)!;

    private static void Same(string expected, JsonNode? actual) => Assert.True(JsonNode.DeepEquals(O(expected), actual), actual?.ToJsonString());

    [Theory]
    [InlineData("""{ "step": "reject", "fields": [ "id", { "name": "comment", "required": true } ] }""",
        """{ "transition": "literal:reject", "id": "field:id", "comment": "field:comment" }""")]
    [InlineData("""{ "step": { "take": [ "check", "final" ], "id": "orderId", "comment": "reason" }, "fields": [ "orderId", "reason" ] }""",
        """{ "transition": "literal:check,final", "id": "field:orderId", "comment": "field:reason" }""")]
    [InlineData("""{ "step": "close", "fields": [ "id" ] }""", """{ "transition": "literal:close", "id": "field:id" }""")]
    [InlineData("""{ "step": { "take": "field:decision", "values": { "reason": "field:note", "note": null } }, "fields": [ "id", "decision", "note", { "field": "due-date" } ] }""",
        """{ "transition": "field:decision", "id": "field:id", "decision": "field:decision", "reason": "field:note", "dueDate": "field:dueDate" }""")]
    public void A_form_that_names_a_step_saves_with_it(string form, string values)
    {
        var written = O(form);
        var step = FormSteps.Whole(written, Order)["save"]!["steps"]!.AsArray().Single();
        Same($$"""{ "as": "move", "handler": "workflow.transition", "parameters": { "model": "{{Model}}" }, "values": {{values}} }""", step);
        Same(form, written);   // the stored form is not changed
    }

    [Fact]
    public void The_steps_of_the_save_run_first_and_the_rest_of_the_save_stays()
    {
        var form = FormSteps.Whole(O("""{ "step": "close", "save": { "redirect": "/p/orders", "steps": [ { "as": "a", "handler": "record.update" } ] }, "fields": [ "id" ] }"""), Order);
        Assert.Equal(["a", "move"], form["save"]!["steps"]!.AsArray().Select(s => (string?)s!["as"]));
        Assert.Equal("/p/orders", (string?)form["save"]!["redirect"]);
        Assert.False(form.ContainsKey(FormSteps.Step));
    }

    [Theory]
    [InlineData("", 1, "Close", "/p/order-details?id={id}")]
    [InlineData(""", "columns": 2, "submitLabel": { "en": "Go" }, "redirect": "/p/orders" """, 2, "Go", "/p/orders")]
    [InlineData(""", "redirectBack": true, "submitLabel": null""", 1, null, null)]
    public void What_every_form_of_a_step_says_stands_unless_the_form_says_otherwise(string said, int columns, string? button, string? next)
    {
        var form = FormSteps.Whole(O($$"""{ "title": { "en": "Close" }, "step": { "take": "close", "permission": "Order.Close" }, "fields": [ "id" ]{{said}} }"""), Order,
            "order-details");
        Assert.Equal((columns, button, next), ((int)form["columns"]!, (string?)form["submitLabel"]?["en"], (string?)form["save"]!["redirect"]));
        Assert.Equal("Order.Close", (string?)form["save"]!["permission"]);
    }

    [Fact]
    public void A_form_that_only_takes_a_step_says_no_save_no_button_and_no_record()
    {
        var problems = new List<DefinitionFieldError>();
        JsonObject Given(string kind, string entry) => O(ModelSections.Read(O($$"""{ "model": {}, "fields": [], "form": { "order-close": {{entry}} } }"""), problems).Single(d => d.Kind == kind).PayloadJson);
        const string Short = """{ "title": { "en": "Close", "fa": "بستن" }, "step": { "take": "close", "id": "orderId" }, "success": { "en": "Closed.", "fa": "بسته شد." }, "redirect": "/p/orders" }""";
        var form = Given("form", Short);
        Assert.Empty(problems);
        Same("""{ "en": "Close", "fa": "بستن" }""", form["submitLabel"]);
        Assert.False(form.ContainsKey("redirect"));
        var record = form["fields"]!.AsArray().Single()!;
        Assert.Equal(("orderId", "number", true, true), ((string?)record["name"], (string?)record["kind"], (bool)record["required"]!, (bool)record["hidden"]!));
        var action = Given("action", Short);
        Assert.Equal("/p/orders", (string?)action["redirect"]);
        Assert.Equal("field:orderId", (string?)action["parameters"]!["steps"]![0]!["values"]!["id"]);

        // a line of its own for the record stays the only one
        Assert.Single(Given("form", Short[..^1] + """, "fields": [ { "name": "orderId", "kind": "number" } ] }""")["fields"]!.AsArray());
        Assert.Empty(ModelSections.Read(O("""{ "form": { "x": { "title": { "en": "X", "fa": "X" }, "redirect": "/p/orders", "fields": [] } } }"""), problems));
        Assert.Equal("/form/x", Assert.Single(problems).Pointer);
    }

    [Theory]
    [InlineData("""{ "step": "issue" }""", """[ { "values": { "id": "field:id", "transition": "literal:issue" } } ]""")]
    [InlineData("""{ "steps": [ { "as": "a", "handler": "record.update" } ], "step": { "take": [ "check", "final" ], "comment": "reason" } }""",
        """[ null, { "values": { "id": "field:id", "transition": "literal:check,final", "comment": "field:reason" } } ]""")]
    public void An_action_that_names_a_step_takes_it_after_its_steps(string action, string expected)
    {
        var steps = FormSteps.WholeAction(O(action), Order)["steps"]!.AsArray();
        var last = JsonNode.Parse(expected)!.AsArray();
        Assert.Equal(last.Count, steps.Count);
        Same($$"""{ "as": "move", "handler": "workflow.transition", "parameters": { "model": "{{Model}}" }, "values": {{last[^1]!["values"]!.ToJsonString()}} }""", steps[^1]);
    }

    [Fact]
    public void A_step_does_not_stand_beside_a_handler()
        => Assert.Throws<FormatException>(() => FormSteps.WholeAction(O("""{ "handler": "record.update", "step": "issue" }"""), Order));

    [Fact]
    public void What_else_the_step_says_belongs_to_the_step()
        => Same("""
            { "as": "move", "handler": "workflow.transition", "parameters": { "model": "shop.order", "deny": [] }, "values": { "id": "field:id", "transition": "literal:close" } }
            """, FormSteps.Whole(O("""{ "step": { "take": "close", "deny": [] }, "fields": [ "id" ] }"""), Order)["save"]!["steps"]![0]);

    [Fact]
    public void The_line_id_is_the_record_the_form_works_on()
    {
        var lines = new ModelFieldLines(O("""{ "fields": [ { "slug": "code", "type": "text" } ] }"""));
        var record = (JsonObject)lines.FormLine("id", null);
        Assert.True((bool)record["hidden"]!);
        Assert.True((bool)record["required"]!);
        Assert.False(((JsonObject)lines.FormLine(O("""{ "name": "id" }"""), null)).ContainsKey("hidden"));   // a line that says more stays as it was
    }

    [Theory]
    [InlineData("""{ "record": "id" }""", "id")]
    [InlineData("""{ "record": [ "id", "lineId" ] }""", "id,lineId")]
    [InlineData("""{ "record": "lineId", "step": "close" }""", "lineId,id")]
    [InlineData("""{ "record": "id", "step": "close" }""", "id")]
    [InlineData("""{ "record": "due-date" }""", "dueDate:due-date")]
    [InlineData("{ }", "")]
    public void A_form_carries_the_records_it_names_and_the_one_of_its_step(string form, string expected)
        => Assert.Equal(expected, string.Join(',', FormSteps.Carried(O(form), Order).Select(r => r.Field is null ? r.Name : r.Name + ":" + r.Field)));

    [Fact]
    public void A_record_is_named_by_text() => Assert.Throws<FormatException>(() => FormSteps.Carried(O("""{ "record": [ 1 ] }"""), Order));

    [Theory]
    [InlineData("\"searchSource\": \"items\"", false)]
    [InlineData("\"options\": [ { \"value\": \"a\" } ]", false)]
    [InlineData("\"searchSource\": \"items\", \"kind\": \"multiSelect\"", true)]
    [InlineData("\"required\": true", true)]
    [InlineData("\"kind\": \"number\"", false)]
    [InlineData("\"kind\": \"file\"", false)]
    public void A_line_with_choices_of_its_own_leaves_out_the_list_of_its_field(string said, bool listed)
    {
        var lines = new ModelFieldLines(O("""{ "fields": [ { "slug": "item", "type": "lookup", "target": "shop.item" } ] }"""));
        foreach (var name in new[] { "name", "field" })
            Assert.Equal(listed, lines.FormLine(O($"{{ \"{name}\": \"item\", {said} }}"), null).ContainsKey("optionsFrom"));
    }

    [Theory]
    [InlineData("name", "", "text", 256)]
    [InlineData("name", ", \"optionsFrom\": \"users\"", "select", null)]
    [InlineData("field", ", \"optionsFrom\": \"users\"", "select", null)]
    public void At_the_address_of_the_model_a_user_is_chosen_when_the_line_names_the_users(string named, string said, string kind, int? size)   // SCRUM-1469
    {
        var line = new ModelFieldLines(O("""{ "fields": [ { "slug": "owner", "type": "user" } ] }"""))
            .FormLine(O($"{{ \"{named}\": \"owner\"{said} }}"), null, ofModel: true);
        Assert.Equal((kind, size), ((string?)line["kind"], (int?)line["maxLength"]));
    }

    private const string Filters = """{ "id": "find", "filters": [ { "name": "state" }, { "name": "site" } ] }""";

    [Theory]
    [InlineData("""{ "table": "/d/orders", "filtered": true }""", """{ "table": "/d/orders?f.state={{params.state|url}}&f.site={{params.site|url}}" }""")]
    [InlineData("""{ "table": "/d/orders?f.site=1", "filtered": true }""", """{ "table": "/d/orders?f.site=1&f.state={{params.state|url}}" }""")]
    [InlineData("""{ "tiles": [], "source": "/d/count", "filtered": [ "site" ] }""", """{ "tiles": [], "source": "/d/count?f.site={{params.site|url}}" }""")]
    [InlineData("""{ "component": "chart", "bindings": { "rows": { "source": "/d/orders" } }, "inputs": { "href": "/p/orders" }, "filtered": true }""",
        """
        { "component": "chart", "bindings": { "rows": { "source": "/d/orders?f.state={{params.state|url}}&f.site={{params.site|url}}" } }, "inputs": { "href": "/p/orders" } }
        """)]
    [InlineData("""{ "table": "/d/orders" }""", """{ "table": "/d/orders" }""")]
    [InlineData("""{ "component": "link", "inputs": { "href": "/a/orders-export" }, "filtered": [ "site" ] }""",
        """{ "component": "link", "inputs": { "href": "/a/orders-export?f.site={{params.site|url}}" } }""")]
    [InlineData("""{ "component": "link", "inputs": { "href": "/x/orders-book?sheet=a" }, "filtered": [ "site" ] }""",
        """{ "component": "link", "inputs": { "href": "/x/orders-book?sheet=a&site={{params.site|url}}" } }""")]
    public void A_part_follows_the_filters_of_its_page(string part, string expected)
    {
        var regions = O($$"""{ "content": [ {{Filters}}, {{part}} ] }""");
        Same(expected, FilteredParts.Whole(regions)["content"]![1]);
        Same(part, regions["content"]![1]);
    }

    [Fact]
    public void A_list_page_and_what_a_table_is_asked_follow_the_filters_too()
    {
        const string State = "f.state={{params.state|url}}", Site = "f.site={{params.site|url}}";
        var page = FilteredParts.WholeLists(O($$"""
            { "list": { "orders": { "args": { "url": "/d/orders", "exportUrl": "/a/orders-export?f.kind=a", "idField": "id", "filtered": true }, "parts": { "filters": [ {{Filters}} ] } } } }
            """))["list"]!["orders"]!;
        Same($$"""{ "url": "/d/orders?{{State}}&{{Site}}", "exportUrl": "/a/orders-export?f.kind=a&{{State}}&{{Site}}", "idField": "id" }""", page["args"]);
        var regions = O($$"""{ "content": [ {{Filters}}, { "component": "def:lines", "inputs": { "asked": "?" }, "filtered": [ "site" ] } ] }""");
        Same($$"""{ "component": "def:lines", "inputs": { "asked": "?{{Site}}" } }""", FilteredParts.Whole(regions)["content"]![1]);
        var wrong = O("""{ "list": { "orders": { "args": { "filtered": "all" } } } }""");
        Assert.Same(wrong, FilteredParts.WholeLists(wrong));
    }

    [Theory]
    [InlineData("\"none\"", "create,delete,edit,export,read,toggle,transition")]
    [InlineData("\"read\"", "create,delete,edit,export,toggle,transition")]
    [InlineData("""["read", "create", "edit"]""", "delete,export,toggle,transition")]
    public void One_word_says_what_a_model_derives(string derived, string off)
    {
        var model = O($$"""{ "derived": {{derived}} }""");
        Assert.Equal(off, string.Join(',', ModelDerivedOff.Of(model).Order(StringComparer.Ordinal)));
        var errors = new List<DefinitionFieldError>();
        ModelDerivedOff.Validate(model, errors);
        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("""{ "derived": "all" }""")]
    [InlineData("""{ "derived": [ "print" ] }""")]
    [InlineData("""{ "derived": "none", "derivedOff": [ "edit" ] }""")]
    public void A_wrong_word_is_refused(string model)
    {
        var errors = new List<DefinitionFieldError>();
        ModelDerivedOff.Validate(O(model), errors);
        Assert.Contains(errors, e => e.Pointer.StartsWith("/derived", StringComparison.Ordinal));
    }
}
