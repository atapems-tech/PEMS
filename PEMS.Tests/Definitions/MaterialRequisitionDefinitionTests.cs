using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250: the material requisition: the gate of each move, the stored status words, the demand an issue raises, and the generic parts it uses: the where operators <c>codeEq</c> / <c>codeHas</c>,
/// the grid provider <c>rows-union</c>, the <c>lines</c> of <c>record.create</c> and the record type of <c>workflow.start</c>.
/// </summary>
public sealed class MaterialRequisitionDefinitionTests
{
    private const string Requisition = "supply.material-requisition", Item = "supply.mr-item";
    private const string StockPart = "supply.material-part", Demand = "supply.demand";

    /// <summary>The shipped container, its pages, forms, sources and actions by their keys.</summary>
    private static JsonObject File(string kind, string key)
        => ShippedDefinitions.Members(kind, key);

    private static JsonObject Section(string key, string section, string name) => (JsonObject)File("model", key)[section]![name]!["payload"]!;

    private static RecordModel Type(string key) => ModelRecords.Parse(key[..key.IndexOf('.')], key[(key.IndexOf('.') + 1)..], ShippedDefinitions.Payload("model", key));

    // ---------------------------------------------------------------- the shipped models

    [Fact]
    public void Each_move_asks_its_gate_and_the_table_keeps_its_status_words()
    {
        var flow = File("flow", Requisition);
        var moves = ((JsonArray)flow["transitions"]!).OfType<JsonObject>()
            .ToDictionary(t => (string)t["slug"]!, t => (From: string.Join(",", ((JsonArray)t["from"]!).Select(f => (string)f!)), To: (string)t["to"]!, Gate: (string?)t["gate"]));
        Assert.Equal(("draft", "submitted", "edit"), moves["submit"]);
        Assert.Equal(("submitted", "technical-review", "edit"), moves["review"]);
        Assert.Equal(("technical-review", "approved", "approve"), moves["approve"]);   // the approval also asks MaterialRequisition.Approve
        Assert.Equal(("approved", "issued", "edit"), moves["issue"]);
        Assert.Equal(("issued", "closed", "edit"), moves["close"]);
        Assert.Equal(("draft,submitted,technical-review,approved", "cancelled", "edit"), moves["cancel"]);
        Assert.Equal(("issued", "approved", "return"), moves["return"]);   // the buyer returns its demand (PreProcurementDefinitionTests)
        Assert.Equal(7, moves.Count);

        var gates = (JsonObject)File("model", Requisition)["access"]!["gates"]!;
        Assert.Equal("MaterialRequisition.Edit", (string)gates["edit"]!["permission"]!);
        Assert.Equal("MaterialRequisition.Approve", (string)gates["approve"]!["permission"]!);
        Assert.Equal("You do not have permission for this action.", (string)gates["approve"]!["message"]!["en"]!);

        // the stored status texts are the ones the tables hold
        var stored = (JsonObject)File("model", Requisition)["storage"]!["adopt"]!["columns"]!["state"]!["values"]!;
        Assert.Equal(["Draft", "Submitted", "Under Technical Review", "Approved", "Issued to Procurement", "Closed", "Cancelled"], stored.Select(v => (string)v.Value!).ToArray());
    }

    [Fact]
    public void An_issued_requisition_raises_one_demand_and_starts_its_review()
    {
        var action = Section(Requisition, "actions", "mr-change-status");
        Assert.Equal("MaterialRequisition.Edit", (string)action["permission"]!);

        // "issue" writes the demand of the buyer's queue (an effect of the move, in its transaction) ...
        var issue = ((JsonArray)File("flow", Requisition)["transitions"]!).OfType<JsonObject>().Single(t => (string)t["slug"]! == "issue");
        var effect = ((JsonArray)issue["effects"]!).OfType<JsonObject>().Single();
        Assert.Equal(("create-record", Demand, "requisition"), ((string)effect["kind"]!, (string)effect["model"]!, (string)effect["field"]!));
        Assert.Equal("'MaterialRequisition'", (string)effect["values"]!["source-type"]!);
        Assert.Equal("'Open'", (string)effect["values"]!["status"]!);
        Assert.Equal("record.id", (string)effect["values"]!["source-requisition"]!);
        Assert.All(effect["values"]!.AsObject(), v => Assert.NotNull(Type(Demand).Field(v.Key)));

        // ... and the review of that demand starts only after an issue that raised one
        var when = (string)((JsonArray)action["parameters"]!["steps"]!).OfType<JsonObject>().Single(s => (string?)s["handler"] == "workflow.start")["when"]!;
        Assert.True(StepsAction.Runs(when, new Dictionary<string, string?> { ["status"] = "issue" }, new Dictionary<string, string?> { ["demand.id"] = "5" }));
        Assert.False(StepsAction.Runs(when, new Dictionary<string, string?> { ["status"] = "issue" }, new Dictionary<string, string?>()));
        Assert.False(StepsAction.Runs(when, new Dictionary<string, string?> { ["status"] = "approve" }, new Dictionary<string, string?> { ["demand.id"] = "5" }));
    }

    [Fact]
    public void A_workflow_start_names_a_record_type_and_a_flow_beside_it()
    {
        var action = new WorkflowStartAction(null!);
        string[] Pointers(params (string Key, JsonNode? Value)[] given)
        {
            var parameters = new JsonObject();
            foreach (var (key, value) in given) parameters[key] = value;
            return [.. action.ValidateParameters(parameters).Select(e => e.Pointer)];
        }
        Assert.Empty(Pointers(("model", Demand), ("flow", ShippedFlows.PreProcurement)));
        Assert.Equal(["/flow"], Pointers(("model", Demand)));
        Assert.Equal(["/flow"], Pointers(("model", Demand), ("flow", "pre procurement")));
        Assert.Equal(["/objectType"], Pointers(("model", Demand), ("flow", ShippedFlows.PreProcurement), ("objectType", "ProcurementDemand")));
    }

    // ---------------------------------------------------------------- lines of record.create

    private static JsonObject Lines() => (JsonObject)Section(Requisition, "actions", "mr-create")["parameters"]!["lines"]!;

    [Fact]
    public void Lines_with_a_cell_named_twice_an_unknown_cell_or_a_broken_expression_are_refused()
    {
        var errors = new List<DefinitionFieldError>();
        var bad = new JsonObject { ["lines"] = new JsonObject { ["from"] = "items", ["model"] = Item, ["parent"] = "requisition", ["separator"] = "|", ["cells"] = new JsonArray("a", "a"), ["values"] = new JsonObject { ["description"] = "line.a" } } };
        RecordLines.Check(bad, errors);
        Assert.Single(errors);   // a cell named twice

        errors.Clear();
        var wrong = new JsonObject { ["lines"] = new JsonObject { ["from"] = "items", ["model"] = Item, ["parent"] = "requisition", ["separator"] = "|", ["cells"] = new JsonArray("a"),
            ["find"] = new JsonObject { ["source"] = "some-source", ["param"] = "code", ["cell"] = "b" }, ["values"] = new JsonObject { ["description"] = "line.a +" } } };
        RecordLines.Check(wrong, errors);
        Assert.Equal(["/lines/find", "/lines/values/description"], errors.Select(e => e.Pointer).ToArray());
    }

    [Fact]
    public void A_posted_text_is_read_line_by_line_into_the_named_cells()
    {
        var rows = RecordLines.Parse("Gasket | G-1 | 4 | EA\r\n\r\n  |  |  | \nBolt M12\n | B-7", ["description", "part", "quantity", "unit"], "|");
        Assert.Equal(3, rows.Count);
        Assert.Equal(("Gasket", "G-1", "4", "EA"), (rows[0]["description"], rows[0]["part"], rows[0]["quantity"], rows[0]["unit"]));
        Assert.Equal(("Bolt M12", "", "", ""), (rows[1]["description"], rows[1]["part"], rows[1]["quantity"], rows[1]["unit"]));
        Assert.Equal(("", "B-7"), (rows[2]["description"], rows[2]["part"]));
    }

    [Fact]
    public void A_line_takes_what_was_typed_and_fills_the_rest_from_the_registered_part()
    {
        var lines = Lines();
        var none = new Dictionary<string, object?>();
        Dictionary<string, object?> Line(string description, string part = "", string quantity = "", string unit = "") => new() { ["description"] = description, ["part"] = part, ["quantity"] = quantity, ["unit"] = unit };

        // nothing registered: the typed cells, one piece when no quantity is typed
        var typed = RecordLines.Work(lines, Line("Gasket", "g-1", "", "EA"), none, DateTime.Now)!;
        Assert.Equal(("Gasket", "g-1", "1", "EA", null, null), (typed["description"], typed["part-number"], typed["quantity"], typed["unit"], typed["material-item"], typed["catalogue-request"]));
        Assert.Equal("2.5", RecordLines.Work(lines, Line("Gasket", "", "2.5"), none, DateTime.Now)!["quantity"]);
        Assert.Equal("1", RecordLines.Work(lines, Line("Gasket", "", "many"), none, DateTime.Now)!["quantity"]);

        // a stock item: its number, description and unit where nothing was typed, and its id
        var stock = new Dictionary<string, object?> { ["partNumber"] = "G-1", ["description"] = " Spiral gasket ", ["unit"] = "EA", ["source"] = "material", ["sourceId"] = 7 };
        var filled = RecordLines.Work(lines, Line("", "g1"), stock, DateTime.Now)!;
        Assert.Equal(("Spiral gasket", "G-1", "1", "EA", "7", null), (filled["description"], filled["part-number"], filled["quantity"], filled["unit"], filled["material-item"], filled["catalogue-request"]));
        var kept = RecordLines.Work(lines, Line("My text", "g1", "3", "SET"), stock, DateTime.Now)!;
        Assert.Equal(("My text", "G-1", "3", "SET"), (kept["description"], kept["part-number"], kept["quantity"], kept["unit"]));

        // an approved catalogue part
        var approved = new Dictionary<string, object?> { ["partNumber"] = "P-9", ["description"] = "Valve", ["unit"] = null, ["source"] = "request", ["sourceId"] = 12 };
        var catalogued = RecordLines.Work(lines, Line("", "p9"), approved, DateTime.Now)!;
        Assert.Equal((null, "12"), (catalogued["material-item"], catalogued["catalogue-request"]));

        // no description typed and none registered: the line is left out
        Assert.Null(RecordLines.Work(lines, Line("", "x-1", "2"), none, DateTime.Now));
    }

    // ---------------------------------------------------------------- rows-union

    [Theory]
    [InlineData("""{ "sources": [] }""")]
    [InlineData("""{ "sources": [ "a-source" ], "other": 1 }""")]
    [InlineData("""{ "sources": [ "a-source" ], "limit": 0 }""")]
    [InlineData("""{ "sources": [ "a-source" ], "min": 0 }""")]
    public void A_union_without_sources_or_with_a_wrong_input_is_refused(string parameters)
        => Assert.NotEmpty(new RowsUnionProvider(null!).ValidateParameters((JsonObject)JsonNode.Parse(parameters)!));

    [Fact]
    public void The_rows_of_the_sources_are_joined_in_order_without_a_value_given_before()
    {
        static IReadOnlyDictionary<string, object?> Row(string? number, string from) => new Dictionary<string, object?> { ["partNumber"] = number, ["from"] = from };
        var first = new List<object> { Row("A-1", "one"), Row("B-2", "one") };
        var second = new List<object> { Row("a-1 ", "two"), Row("C-3", "two"), Row(null, "two"), Row(null, "two") };

        var joined = RowsUnionProvider.Merge([first, second], "partNumber", 50).Cast<IReadOnlyDictionary<string, object?>>().ToList();
        Assert.Equal(["A-1|one", "B-2|one", "C-3|two", "|two", "|two"], joined.Select(r => $"{r["partNumber"]}|{r["from"]}").ToArray());   // a row without the value is always kept
        Assert.Equal(6, RowsUnionProvider.Merge([first, second], null, 50).Count);
        Assert.Equal(3, RowsUnionProvider.Merge([first, second], "partNumber", 3).Count);

        var query = new Dictionary<string, string?> { ["code"] = "ab", ["f.other"] = "x", ["page"] = "4", ["empty"] = " " };
        Assert.Equal(["code=ab", "f.other=x"], RowsUnionProvider.Passed(["code", "other", "empty", "none"], query).Select(p => $"{p.Key}={p.Value}").ToArray());
        Assert.Empty(RowsUnionProvider.Passed(["code"], null));

        Assert.True(RowsUnionProvider.Given(["code"], 2, query));
        Assert.True(RowsUnionProvider.Given(["other"], 1, query));
        Assert.False(RowsUnionProvider.Given(["code"], 3, query));
        Assert.False(RowsUnionProvider.Given(["code", "none"], 1, query));
        Assert.False(RowsUnionProvider.Given(["code"], 1, null));
        Assert.True(RowsUnionProvider.Given([], 1, null));
    }

    [Fact]
    public void A_joined_list_says_that_a_source_could_not_be_read()
    {
        static IReadOnlyList<string> Told(DataResult result, string culture)
        {
            var request = new GridDataRequest(new GridRequest(1, 10, [], [], null), culture, [], null, new Dictionary<string, string?>());
            RowsUnionProvider.Tell(request, result);
            return request.Told;
        }

        Assert.NotEqual(Assert.Single(Told(new(DataStatus.Invalid), "fa")), Assert.Single(Told(new(DataStatus.NotFound), "en")));
        Assert.Equal(["why"], Told(new(DataStatus.Ok, [], Told: "why"), "en"));
        Assert.Empty(Told(new(DataStatus.Ok, []), "en"));
        Assert.Empty(Told(new(DataStatus.Forbidden), "en"));   // what the user may not read is not told
    }

    // ---------------------------------------------------------------- codeEq / codeHas

    [Fact]
    public void A_code_is_compared_without_its_separators_and_case()
    {
        Assert.Equal("AB123", RecordCodeKey.Of(" ab-12/3 "));
        Assert.Equal("AB123", RecordCodeKey.Of("A.B_12 3"));
        Assert.Equal("", RecordCodeKey.Of(" -/._"));

        var bound = new List<object?>();
        string Param(object? value) { bound.Add(value); return "@p" + (bound.Count - 1); }
        Assert.Equal("UPPER(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE([Code], N' ', N''), N'-', N''), N'/', N''), N'.', N''), N'_', N'')) = @p0", RecordCodeKey.Condition(RecordCodeKey.Equal, "[Code]", JsonValue.Create("ab-1"), Param));
        Assert.Equal("AB1", bound[0]);
        Assert.EndsWith("LIKE @p1 ESCAPE '\\'", RecordCodeKey.Condition(RecordCodeKey.Has, "[Code]", JsonValue.Create("b_1"), Param));
        Assert.Equal("%B1%", bound[1]);
        Assert.Equal("1 = 0", RecordCodeKey.Condition(RecordCodeKey.Has, "[Code]", JsonValue.Create("b"), Param));       // a typed key under two characters finds nothing
        Assert.Equal("1 = 0", RecordCodeKey.Condition(RecordCodeKey.Equal, "[Code]", JsonValue.Create(" - "), Param));
        Assert.Equal("1 = 0", RecordCodeKey.Condition(RecordCodeKey.Equal, "[Code]", null, Param));
        Assert.Equal(2, bound.Count);
    }

    [Fact]
    public void The_operators_are_part_of_a_record_where_on_a_text_field()
    {
        var type = Type(StockPart);
        ModelAdoptions.Set(type.Key, new AdoptedTable("[dbo].[MaterialItems]", new Dictionary<string, string>
        {
            ["id"] = "[MaterialItemId]", ["material-code"] = "[MaterialCode]", ["description"] = "[Description]", ["long-description"] = "[LongDescription]",
            ["manufacturer-part-number"] = "[ManufacturerPartNumber]", ["uom"] = "[UomId]", ["is-active"] = "[IsActive]",
        }));

        var parameters = new List<object?>();
        var filter = new RecordFilter(type, parameters);
        filter.Fixed(new JsonObject { ["material-code"] = new JsonObject { ["codeEq"] = "m-1" } }, null);
        Assert.Contains("[MaterialCode]", filter.Sql, StringComparison.Ordinal);
        Assert.Contains("UPPER(REPLACE(", filter.Sql, StringComparison.Ordinal);
        Assert.Contains("M1", parameters);

        var onNumber = new RecordFilter(type, new List<object?>());
        Assert.Throws<GridQueryException>(() => onNumber.Fixed(new JsonObject { ["uom"] = new JsonObject { ["codeHas"] = "ab" } }, null));
    }
}
