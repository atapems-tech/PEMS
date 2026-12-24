using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1): the material requisition is the models supply.material-requisition, supply.mr-item and supply.mr-quotation with the flow supply.material-requisition; the service, its
/// page operations and its interface are gone. Spec tests on the shipped definitions and on the generic inputs they use: the where operators <c>codeEq</c> / <c>codeHas</c>, the grid provider
/// <c>rows-union</c>, the <c>lines</c> of <c>record.create</c> and <c>objectType</c> / <c>project</c> of <c>workflow.start</c>.
/// </summary>
public sealed class MaterialRequisitionDefinitionTests
{
    private const string Requisition = "supply.material-requisition", Item = "supply.mr-item", Quotation = "supply.mr-quotation";
    private const string StockPart = "supply.material-part", CataloguePart = "supply.catalogue-part", Demand = "supply.demand";

    /// <summary>The shipped file as it is written (sections and all).</summary>
    private static JsonObject File(string kind, string key)
        => (JsonObject)JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(ShippedDefinitions.Folder, kind, "core", key + ".json")))!["payload"]!;

    private static JsonObject Section(string key, string section, string name) => (JsonObject)File("model", key)[section]![name]!["payload"]!;

    private static RecordType Type(string key) => ModelRecords.Parse("core", key[(key.IndexOf('.') + 1)..], ShippedDefinitions.Payload("model", key));

    // ---------------------------------------------------------------- the shipped models

    [Theory]
    [InlineData(Requisition, "mr-number", "project-id", "discipline-id", "description")]
    [InlineData(Item, "requisition", "description", "part-number", "quantity")]
    [InlineData(Quotation, "requisition", "mrq-number", "vendor-name", "quotation-status")]
    [InlineData(StockPart, "material-code", "description", "manufacturer-part-number", "uom")]
    [InlineData(CataloguePart, "part-number", "status", "supplier-part-number", "description")]
    [InlineData(Demand, "source-type", "source-requisition", "status", "raised-at")]
    public void The_models_are_read_with_the_fields_the_requisition_pages_use(string key, params string[] fields)
    {
        var type = Type(key);
        foreach (var field in fields) Assert.NotNull(type.Field(field));
    }

    [Fact]
    public void The_flow_has_the_status_moves_the_old_service_allowed()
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
    public void The_status_form_offers_the_moves_and_the_action_runs_them_and_then_raises_the_demand_of_an_issued_requisition()
    {
        var form = (JsonObject)File("screen", "core.mr-details")["forms"]!["mr-change-status"]!["payload"]!;
        var options = ((JsonArray)form["fields"]!).OfType<JsonObject>().Single(f => (string?)f["name"] == "status")["options"]!.AsArray().Select(o => (string)o!["value"]!).ToArray();
        Assert.Equal(["submit", "review", "approve", "issue", "close", "cancel"], options);

        var action = Section(Requisition, "actions", "mr-change-status");
        Assert.Equal("MaterialRequisition.Edit", (string)action["permission"]!);
        var steps = ((JsonArray)action["parameters"]!["steps"]!).OfType<JsonObject>().ToList();
        Assert.Equal(("workflow.transition", "field:status"), ((string)steps[0]["handler"]!, (string)steps[0]["values"]!["transition"]!));
        Assert.DoesNotContain("operation.invoke", action.ToJsonString(), StringComparison.Ordinal);

        // "issue" writes the demand of the buyer's queue (an effect of the move, in its transaction) ...
        var issue = ((JsonArray)File("flow", Requisition)["transitions"]!).OfType<JsonObject>().Single(t => (string)t["slug"]! == "issue");
        var effect = ((JsonArray)issue["effects"]!).OfType<JsonObject>().Single();
        Assert.Equal(("create-record", Demand, "requisition"), ((string)effect["kind"]!, (string)effect["model"]!, (string)effect["field"]!));
        Assert.Equal("'MaterialRequisition'", (string)effect["values"]!["source-type"]!);
        Assert.Equal("'Open'", (string)effect["values"]!["status"]!);
        Assert.Equal("record.id", (string)effect["values"]!["source-requisition"]!);
        Assert.All(effect["values"]!.AsObject(), v => Assert.NotNull(Type(Demand).Field(v.Key)));

        // ... and the two steps after the move start the review of that demand under the name the queue's instances have
        Assert.Equal(("record.read", "values.status == 'issue'"), ((string)steps[1]["handler"]!, (string)steps[1]["when"]!));
        Assert.Equal(("workflow.start", "step:demand.id"), ((string)steps[2]["handler"]!, (string)steps[2]["values"]!["recordId"]!));
        var start = (JsonObject)steps[2]["parameters"]!;
        Assert.Empty(new WorkflowStartAction(null!).ValidateParameters(start));
        Assert.Equal("ProcurementDemand", WorkflowStartAction.ObjectTypeOf(start, Demand));
        Assert.Equal("supply-pre-procurement", (string)JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(ShippedDefinitions.Folder, "flow", "core", "supply.pre-procurement.json")))!["payload"]!["flow"]!["origin"]!["key"]!);   // a sectioned file: read as it is
        var when = (string)steps[2]["when"]!;
        Assert.True(StepsAction.Runs(when, new Dictionary<string, string?> { ["status"] = "issue" }, new Dictionary<string, string?> { ["demand.id"] = "5" }));
        Assert.False(StepsAction.Runs(when, new Dictionary<string, string?> { ["status"] = "issue" }, new Dictionary<string, string?>()));
        Assert.False(StepsAction.Runs(when, new Dictionary<string, string?> { ["status"] = "approve" }, new Dictionary<string, string?> { ["demand.id"] = "5" }));
    }

    [Fact]
    public void A_workflow_start_may_name_the_object_type_of_the_runtime_and_the_project_field()
    {
        var action = new WorkflowStartAction(null!);
        JsonObject Parameters(params (string Key, JsonNode? Value)[] more)
        {
            var p = new JsonObject { ["workflow"] = "some-workflow", ["recordType"] = Demand };
            foreach (var (key, value) in more) p[key] = value;
            return p;
        }
        Assert.Empty(action.ValidateParameters(Parameters()));
        Assert.Empty(action.ValidateParameters(Parameters(("objectType", "ProcurementDemand"), ("project", "project"))));
        Assert.Equal(["/objectType"], action.ValidateParameters(Parameters(("objectType", "1 bad name"))).Select(e => e.Pointer).ToArray());
        Assert.Equal(["/project"], action.ValidateParameters(Parameters(("project", 5))).Select(e => e.Pointer).ToArray());
        Assert.Equal(Demand, WorkflowStartAction.ObjectTypeOf(Parameters(), Demand));   // the record type key when none is named
        Assert.Equal("Old.Name-2", WorkflowStartAction.ObjectTypeOf(Parameters(("objectType", "Old.Name-2")), Demand));
    }

    [Fact]
    public void The_screens_keep_no_source_or_action_of_the_requisition()
    {
        foreach (var screen in new[] { "core.material-requisitions", "core.mr-details", "core.mr-quotations" })
        {
            var text = File("screen", screen).ToJsonString();
            Assert.DoesNotContain("\"model\":\"MaterialRequisition\"", text, StringComparison.Ordinal);
        }
        var sources = (JsonObject)File("model", Requisition)["sources"]!;
        foreach (var key in new[] { "mr-grid", "mr-detail", "mr-items", "mr-quotations", "mr-letters", "mr-part-lookup", "mr-part-exact" }) Assert.NotNull(sources[key]);
        Assert.NotNull(File("model", Quotation)["sources"]!["mrq-grid"]);
        Assert.DoesNotContain("operation", File("model", Quotation)["actions"]!.ToJsonString(), StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------- lines of record.create

    private static JsonObject Lines() => (JsonObject)Section(Requisition, "actions", "mr-create")["parameters"]!["lines"]!;

    [Fact]
    public void The_lines_of_the_shipped_create_are_well_formed()
    {
        var errors = new List<DefinitionFieldError>();
        RecordLines.Check((JsonObject)Section(Requisition, "actions", "mr-create")["parameters"]!, errors);
        Assert.Empty(errors);

        var bad = new JsonObject { ["lines"] = new JsonObject { ["from"] = "items", ["recordType"] = Item, ["parent"] = "requisition", ["separator"] = "|", ["cells"] = new JsonArray("a", "a"), ["values"] = new JsonObject { ["description"] = "line.a" } } };
        RecordLines.Check(bad, errors);
        Assert.Single(errors);   // a cell named twice

        errors.Clear();
        var wrong = new JsonObject { ["lines"] = new JsonObject { ["from"] = "items", ["recordType"] = Item, ["parent"] = "requisition", ["separator"] = "|", ["cells"] = new JsonArray("a"),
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

    [Fact]
    public void The_shipped_part_lists_join_the_approved_parts_and_the_stock_items()
    {
        var provider = new RowsUnionProvider(null!);
        var search = (JsonObject)Section(Requisition, "sources", "mr-part-lookup")["parameters"]!;
        var exact = (JsonObject)Section(Requisition, "sources", "mr-part-exact")["parameters"]!;
        Assert.Empty(provider.ValidateParameters(search));
        Assert.Empty(provider.ValidateParameters(exact));
        Assert.Equal(["mr-parts-approved", "mr-parts-stock", "mr-parts-stock-text"], search["sources"]!.AsArray().Select(s => (string)s!).ToArray());
        Assert.Equal(["mr-part-exact-approved", "mr-part-exact-stock"], exact["sources"]!.AsArray().Select(s => (string)s!).ToArray());   // the approved part first, then the stock item
        Assert.Equal("mr-part-exact", (string)Lines()["find"]!["source"]!);

        Assert.NotEmpty(provider.ValidateParameters(new JsonObject { ["sources"] = new JsonArray() }));
        Assert.NotEmpty(provider.ValidateParameters(new JsonObject { ["sources"] = new JsonArray("a-source"), ["other"] = 1 }));
        Assert.NotEmpty(provider.ValidateParameters(new JsonObject { ["sources"] = new JsonArray("a-source"), ["limit"] = 0 }));
        Assert.NotEmpty(provider.ValidateParameters(new JsonObject { ["sources"] = new JsonArray("a-source"), ["min"] = 0 }));
    }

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

        // the shipped lists use them on the numbers of a part
        var stock = Section(Requisition, "sources", "mr-part-exact-stock")["parameters"]!["where"]!;
        Assert.Equal("param:code", (string)stock["material-code"]!["codeEq"]!);
        var approved = Section(Requisition, "sources", "mr-parts-approved")["parameters"]!["where"]!;
        Assert.Equal(4, approved["$or"]!.AsArray().Count);
        Assert.All(approved["$or"]!.AsArray(), group => Assert.Equal("param:code", (string)group!.AsObject().Single().Value!["codeHas"]!));
        Assert.Equal("Completed", (string)approved["status"]!);
    }
}
