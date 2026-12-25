using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1350 (ERP round 1): the engine inputs the purchase order needed, proved through their pure parts on in-memory models: record.read optional, record.measure sum,
/// record.update-where find and refuse, record.createFrom values / empty / source.lookups, workflow.start participants and the step workflow.cancel.
/// </summary>
public sealed class ErpRound1PurchaseInputsTests
{
    private const string Line = """
        { "fields": [
            { "slug": "order", "type": "number", "title": { "fa": "سفارش", "en": "Order" } },
            { "slug": "line-no", "type": "number", "title": { "fa": "ردیف", "en": "Line" } },
            { "slug": "description", "type": "text", "title": { "fa": "شرح", "en": "Description" } },
            { "slug": "code", "type": "text", "title": { "fa": "کد", "en": "Code" } },
            { "slug": "item", "type": "number", "title": { "fa": "قلم", "en": "Item" } },
            { "slug": "stocked", "type": "bool", "title": { "fa": "انبار", "en": "Stocked" } },
            { "slug": "quantity", "type": "decimal", "title": { "fa": "مقدار", "en": "Quantity" } },
            { "slug": "unit-price", "type": "decimal", "title": { "fa": "قیمت", "en": "Price" } } ] }
        """;

    private static RecordType LineType() => ModelRecords.Parse("wq", "line", Line);
    private static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();
    private static List<string> Pointers(IEnumerable<DefinitionFieldError> errors) => errors.Select(e => e.Pointer).ToList();
    private static readonly DateTime Now = new(2026, 12, 23, 10, 0, 0);

    // ---------- record.read: optional ----------

    [Fact]
    public void An_optional_read_needs_a_match_and_no_missing_text()
    {
        var read = new RecordReadAction(null!);
        Assert.Empty(read.ValidateParameters(Obj("""{ "recordType": "wq.line", "match": { "order": "order" }, "where": { "quantity": { "gte": "param:least" } }, "order": "line-no", "optional": true }""")));
        Assert.Contains("/optional", Pointers(read.ValidateParameters(Obj("""{ "recordType": "wq.line", "optional": true }"""))));
        Assert.Contains("/optional", Pointers(read.ValidateParameters(Obj("""{ "recordType": "wq.line", "match": { "order": "order" }, "optional": "yes" }"""))));
        Assert.Contains("/optional", Pointers(read.ValidateParameters(Obj("""{ "recordType": "wq.line", "match": { "order": "order" }, "missing": { "fa": "نیست", "en": "None" }, "optional": true }"""))));
    }

    // ---------- record.measure: sum ----------

    [Fact]
    public void A_sum_measure_is_the_sum_of_a_database_expression_over_the_rows()
    {
        var type = LineType();
        var select = RecordMeasureAction.Select(type, Obj("""{ "name": "total", "recordType": "wq.line", "measure": "sum", "expr": "row.quantity * row['unit-price']" }"""));
        Assert.NotNull(select);
        Assert.StartsWith("COALESCE(SUM(CAST(", select);
        Assert.Contains(RecordSql.Column(type, "quantity"), select);
        Assert.Contains(RecordSql.Column(type, "unit-price"), select);
        Assert.Equal("COUNT(*)", RecordMeasureAction.Select(type, Obj("""{ "name": "n", "recordType": "wq.line" }""")));
        // a field the model does not have: not set up
        Assert.Null(RecordMeasureAction.Select(type, Obj("""{ "name": "total", "recordType": "wq.line", "measure": "sum", "expr": "row.nothing * 2" }""")));
        Assert.Equal(new[] { "quantity", "unit-price" }, RecordMeasureAction.SumNames("row.quantity * row['unit-price']")!);
        // the same sum as a count of a grid (counts: measure sum with expr)
        var errors = new List<DefinitionFieldError>();
        RecordReadColumns.Check(Obj("""{ "counts": [ { "name": "total", "recordType": "wq.line", "parent": "order", "measure": "sum", "expr": "row.quantity * row['unit-price']" } ] }"""), [], errors);
        Assert.Empty(errors);
        RecordReadColumns.Check(Obj("""{ "counts": [ { "name": "total", "recordType": "wq.line", "parent": "order", "measure": "sum", "field": "quantity", "expr": "row.quantity" }, { "name": "n", "recordType": "wq.line", "parent": "order", "expr": "row.quantity" } ] }"""), [], errors);
        Assert.Equal(new[] { "/counts/0/expr", "/counts/1/expr" }, errors.Select(e => e.Pointer));
        Assert.Equal("CAST(" + RecordSql.Column(type, "quantity") + " AS decimal(38, 6))", RecordMeasureAction.SumSql(type, "row.quantity"));
        Assert.Null(RecordMeasureAction.SumNames("row.quantity > 1"));   // a condition is not a number
        Assert.Null(RecordMeasureAction.SumNames("values.x"));           // only row
    }

    [Fact]
    public void A_measure_is_checked_for_its_kind_its_expression_and_unknown_properties()
    {
        var measure = new RecordMeasureAction(null!);
        Assert.Empty(measure.ValidateParameters(Obj("""{ "measures": [ { "name": "total", "recordType": "wq.line", "where": { "order": "param:id" }, "measure": "sum", "expr": "row.quantity * row['unit-price']" }, { "name": "lines", "recordType": "wq.line", "where": { "order": "param:id" } } ] }""")));
        Assert.Contains("/measures/0/expr", Pointers(measure.ValidateParameters(Obj("""{ "measures": [ { "name": "total", "recordType": "wq.line", "where": { "order": "param:id" }, "measure": "sum" } ] }"""))));
        Assert.Contains("/measures/0/expr", Pointers(measure.ValidateParameters(Obj("""{ "measures": [ { "name": "total", "recordType": "wq.line", "where": { "order": "param:id" }, "expr": "row.quantity" } ] }"""))));
        Assert.Contains("/measures/0/measure", Pointers(measure.ValidateParameters(Obj("""{ "measures": [ { "name": "total", "recordType": "wq.line", "where": { "order": "param:id" }, "measure": "avg" } ] }"""))));
        Assert.Contains("/measures/0/extra", Pointers(measure.ValidateParameters(Obj("""{ "measures": [ { "name": "total", "recordType": "wq.line", "where": { "order": "param:id" }, "extra": 1 } ] }"""))));
    }

    // ---------- record.update-where: find and refuse ----------

    private const string Linking = """
        { "recordType": "wq.line", "where": { "order": "param:id", "stocked": true, "item": { "null": true } },
          "find": { "source": "items-by-code", "params": { "code": "row.code", "order": "values.id" } },
          "refuse": [ { "when": "isEmpty(found.id)", "message": { "fa": "ردیف {= row['line-no']}: {= coalesce(row.code, row.description)}", "en": "Line {= row['line-no']}: {= coalesce(row.code, row.description)} has no item." } } ],
          "set": { "item": "found.id" } }
        """;

    [Fact]
    public void Find_and_refuse_of_an_update_where_are_checked()
    {
        var update = new RecordUpdateWhereAction(null!);
        Assert.Empty(update.ValidateParameters(Obj(Linking)));
        var noSource = Obj(Linking); noSource["find"] = Obj("""{ "params": { "code": "row.code" } }""");
        Assert.Contains("/find", Pointers(update.ValidateParameters(noSource)));
        var foundInParam = Obj(Linking); foundInParam["find"] = Obj("""{ "source": "items-by-code", "params": { "code": "found.id" } }""");
        Assert.Contains("/find/params/code", Pointers(update.ValidateParameters(foundInParam)));
        var noMessage = Obj(Linking); noMessage["refuse"] = JsonNode.Parse("""[ { "when": "isEmpty(found.id)" } ]""");
        Assert.Contains("/refuse/0/message", Pointers(update.ValidateParameters(noMessage)));
        var wrongRoot = Obj(Linking); wrongRoot["refuse"] = JsonNode.Parse("""[ { "when": "user.name == 'a'", "message": { "fa": "نه", "en": "No" } } ]""");
        Assert.Contains("/refuse/0/when", Pointers(update.ValidateParameters(wrongRoot)));
    }

    [Fact]
    public void The_find_is_asked_with_the_values_of_the_row_and_its_row_feeds_the_refusal_and_the_change()
    {
        var p = Obj(Linking);
        var values = new Dictionary<string, object?> { ["id"] = "7" };
        var row = new Dictionary<string, object?> { ["line-no"] = 3, ["code"] = "P-100", ["description"] = "Pump" };
        // the request parameters: each expression as a text
        Assert.Equal(new List<KeyValuePair<string, string?>> { new("code", "P-100"), new("order", "7") }, RecordRowFind.Asked((JsonObject)p["find"]!, values, row, Now)!);
        // an empty one is not sent
        Assert.Equal(new List<KeyValuePair<string, string?>> { new("order", "7") }, RecordRowFind.Asked((JsonObject)p["find"]!, values, new Dictionary<string, object?> { ["code"] = null }, Now)!);
        // nothing found: the first rule refuses, with the row in its text
        var refusal = RecordRowFind.Refused(p, values, row, new Dictionary<string, object?>(), Now);
        Assert.Equal("Line 3: P-100 has no item.", refusal!.Resolve(System.Globalization.CultureInfo.GetCultureInfo("en")));
        // found: no refusal, and set reads found
        var found = new Dictionary<string, object?> { ["id"] = 41 };
        Assert.Null(RecordRowFind.Refused(p, values, row, found, Now));
        var (changes, problem) = RecordUpdateWhereAction.Changes(LineType(), (JsonObject)p["set"]!, new Dictionary<string, string?> { ["id"] = "7" }, row, "ali", found);
        Assert.Null(problem);
        Assert.Equal(41, Convert.ToInt32(changes!["item"]));
        // no refuse input: never refused
        Assert.Null(RecordRowFind.Refused(Obj("""{ "set": { "item": "1" } }"""), values, row, found, Now));
    }

    // ---------- record.createFrom: values, empty, source.lookups ----------

    private const string FromItems = """
        { "recordType": "wq.line", "parent": "order",
          "source": { "recordType": "wq.line", "match": { "order": "from" }, "where": { "notExists": { "model": "wq.line", "match": { "item": "id" } }, "stocked": "param:stocked?" }, "order": "line-no",
                      "lookups": [ { "name": "itemCode", "field": "item", "label": "code" } ] },
          "map": { "quantity": "quantity" },
          "values": { "description": "left(source.description, 5)", "stocked": "source.item != null", "code": "values.code", "unit-price": "source.quantity * 2" },
          "empty": { "fa": "چیزی نمانده است.", "en": "Nothing is left." } }
        """;

    [Fact]
    public void The_worked_out_values_of_a_create_from_are_checked()
    {
        var errors = new List<DefinitionFieldError>();
        RecordCreateFromValues.Check(Obj(FromItems), errors);
        Assert.Empty(errors);
        var wrong = Obj(FromItems);
        wrong["values"] = Obj("""{ "description": "row.description", "code": "left(source.code" }""");
        wrong["empty"] = Obj("""{ "en": "only one language" }""");
        ((JsonObject)wrong["source"]!)["lookups"] = Obj("""{ "name": "x" }""");
        RecordCreateFromValues.Check(wrong, errors);
        Assert.Contains("/values/description", Pointers(errors));   // row is not a root here
        Assert.Contains("/values/code", Pointers(errors));
        Assert.Contains("/empty", Pointers(errors));
        Assert.Contains("/source/lookups", Pointers(errors));
        Assert.True(RecordCreateFromValues.Has(Obj(FromItems)));
        Assert.False(RecordCreateFromValues.Has(Obj("""{ "map": { "quantity": "quantity" } }""")));
        Assert.Equal("Nothing is left.", RecordCreateFromValues.EmptyText(Obj(FromItems))!.Resolve(System.Globalization.CultureInfo.GetCultureInfo("en")));
        Assert.Null(RecordCreateFromValues.EmptyText(Obj("""{ "map": { "quantity": "quantity" } }""")));
    }

    [Fact]
    public void A_child_row_takes_its_worked_out_values_from_the_source_row_and_the_step()
    {
        var type = LineType();
        var row = new Dictionary<string, object?> { ["quantity"] = 9m };
        var source = new Dictionary<string, object?> { ["description"] = "Centrifugal pump", ["item"] = 12, ["quantity"] = 2.5m };
        Assert.Null(RecordCreateFromValues.Work(type, Obj(FromItems), source, new Dictionary<string, string?> { ["code"] = "P-1" }, "ali", row, Now));
        Assert.Equal("Centr", row["description"]);
        Assert.Equal(true, row["stocked"]);
        Assert.Equal("P-1", row["code"]);
        Assert.Equal(5m, Convert.ToDecimal(row["unit-price"]));
        Assert.Equal(9m, row["quantity"]);   // the mapped field stays
        // no item: the flag is false; an empty result empties the field
        var other = new Dictionary<string, object?>();
        Assert.Null(RecordCreateFromValues.Work(type, Obj(FromItems), new Dictionary<string, object?> { ["description"] = "", ["item"] = null, ["quantity"] = 1m }, new Dictionary<string, string?>(), "ali", other, Now));
        Assert.Equal(false, other["stocked"]);
        Assert.Null(other["description"]);
        // a field the child does not have, or a value that does not fit: the name comes back
        Assert.Equal("nothing", RecordCreateFromValues.Work(type, Obj("""{ "values": { "nothing": "1" } }"""), source, new Dictionary<string, string?>(), "ali", [], Now));
        Assert.Equal("quantity", RecordCreateFromValues.Work(type, Obj("""{ "values": { "quantity": "source.description" } }"""), source, new Dictionary<string, string?>(), "ali", [], Now));
    }

    // ---------- workflow.start participants, workflow.cancel ----------

    [Fact]
    public void The_participants_of_a_start_are_the_named_roles_each_once()
    {
        Assert.Equal(new[] { "Buyer", "Head" }, WorkflowStartAction.ParticipantsOf(" Buyer, Head ,buyer,")!);
        Assert.Null(WorkflowStartAction.ParticipantsOf(""));
        Assert.Null(WorkflowStartAction.ParticipantsOf(null));
        Assert.Null(WorkflowStartAction.ParticipantsOf(" , "));
    }

    [Fact]
    public void A_cancel_step_names_a_record_type_its_flow_and_the_step_that_ends_it()
    {
        var cancel = new WorkflowCancelAction(null!);
        Assert.Equal("workflow.cancel", cancel.Key);
        Assert.Empty(cancel.ValidateParameters(Obj("""{ "recordType": "wq.line", "flow": "wq.line-check", "transition": "cancel" }""")));
        Assert.Contains("/flow", Pointers(cancel.ValidateParameters(Obj("""{ "recordType": "wq.line", "transition": "cancel" }"""))));
        Assert.Contains("/transition", Pointers(cancel.ValidateParameters(Obj("""{ "recordType": "wq.line", "flow": "wq.line-check" }"""))));
        Assert.Contains("/objectType", Pointers(cancel.ValidateParameters(Obj("""{ "recordType": "wq.line", "flow": "wq.line-check", "transition": "cancel", "objectType": "Line" }"""))));
        Assert.NotEmpty(cancel.ValidateParameters(Obj("""{ }""")));
        Assert.Equal(new[] { "cancelled" }, cancel.ReturnedKeys(null)!);
    }
}
