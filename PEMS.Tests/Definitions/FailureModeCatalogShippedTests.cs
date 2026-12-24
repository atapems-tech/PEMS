using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1, e13): the failure mode catalogue on the model <c>maintenance.failure-mode</c> in place of the deleted catalogue service, and the generic parts it brought
/// (where <c>inTree</c>, grid <c>searchWords</c> and <c>linkTexts</c>, normalize <c>replace</c>). No database.
/// </summary>
public sealed class FailureModeCatalogShippedTests
{
    private static JsonObject Mode() => ShippedDefinitions.Payload("model", "maintenance.failure-mode");
    private static JsonObject Source(string key) => (JsonObject)ShippedDefinitions.Payload("data-source", key)["parameters"]!;

    [Fact]
    public void The_catalogue_operations_are_gone_and_the_model_serves_them()
    {
        var catalog = OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly);
        foreach (var (model, action) in new[] { ("FailureMode", "Create"), ("FailureMode", "Edit"), ("FailureModePage", "List"), ("FailureModePage", "One"), ("StrategyForm", "Modes"), ("StrategyForm", "Causes"), ("StrategyPage", "FailureModes") })
            Assert.Null(catalog.Get(model, action));

        Assert.Equal("record.create", ShippedDefinitions.Payload("action", "failure-mode-create")["handler"]!.GetValue<string>());
        Assert.Equal("record.update", ShippedDefinitions.Payload("action", "failure-mode-edit")["handler"]!.GetValue<string>());
        foreach (var key in new[] { "failure-mode-grid", "strategy-form-modes", "strategy-form-causes" })
            Assert.Equal("record", ShippedDefinitions.Payload("data-source", key)["provider"]!.GetValue<string>());
        foreach (var key in new[] { "strategy-form-modes-opts", "strategy-form-causes-opts" })
            Assert.Equal("record-options", ShippedDefinitions.Payload("data-source", key)["provider"]!.GetValue<string>());
        Assert.False(ShippedDefinitions.Exists("data-source", "strategy-failure-modes"));
    }

    [Fact]
    public void The_model_parses_with_its_code_rule_its_cause_list_and_the_rights_the_service_asked()
    {
        var payload = Mode();
        var type = ModelRecords.Parse("maintenance", "failure-mode", payload.ToJsonString());

        // the code as the service stored it: trimmed, upper case, a space becomes an underscore
        Assert.Equal("PUMP_SEAL_LEAK", FieldNormalize.Apply(type.Field("code")!.Normalize, "  pump seal leak "));
        Assert.Null(FieldNormalize.Apply(type.Field("name-fa")!.Normalize, "   "));
        Assert.Equal("lookup", type.Field("equipment-class")!.Type);
        Assert.Equal("entity:EquipmentClass", type.Field("equipment-class")!.Target);

        var links = (JsonObject)payload["adopt"]!["columns"]!["causes"]!;
        Assert.Equal("FailureModeCause", links["links"]!.GetValue<string>());
        Assert.Equal("FailureModeId", links["key"]!.GetValue<string>());
        Assert.Equal("FailureCauseId", links["value"]!.GetValue<string>());

        Assert.Contains(payload["rules"]!.AsArray(), r => r!["when"]!.GetValue<string>() == "len(values.code) < 3");
        Assert.Equal("code", payload["unique"]![0]!["fields"]![0]!.GetValue<string>());

        var gates = (JsonObject)payload["gates"]!;
        Assert.Equal("MaintenanceMasterData.Create", gates["create"]!["permission"]!.GetValue<string>());
        Assert.Equal("MaintenanceMasterData.Edit", gates["edit"]!["permission"]!.GetValue<string>());
        Assert.Equal("create", ShippedDefinitions.Payload("action", "failure-mode-create")["parameters"]!["gate"]!.GetValue<string>());
        Assert.Equal("edit", ShippedDefinitions.Payload("action", "failure-mode-edit")["parameters"]!["gate"]!.GetValue<string>());
        Assert.Equal("causes", ShippedDefinitions.Payload("action", "failure-mode-edit")["parameters"]!["map"]!["causeIds"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("failure-mode-grid")]
    [InlineData("strategy-form-modes")]
    [InlineData("strategy-form-causes")]
    public void The_shipped_lists_are_valid_record_grids(string key)
        => Assert.Empty(new RecordGridProvider(null!).ValidateParameters(Source(key)));

    [Fact]
    public void The_list_keeps_the_modes_of_the_class_its_parent_classes_and_the_general_ones()
    {
        var where = (JsonObject)Source("failure-mode-grid")["where"]!;
        Assert.True(RecordWhere.IsWhere(where, requireEntry: true));
        var tree = (JsonObject)where["equipment-class"]![RecordTreeWhere.Key]!;
        Assert.Equal("EquipmentClass", tree["entity"]!.GetValue<string>());
        Assert.Equal("ParentEquipmentClassId", tree["parent"]!.GetValue<string>());
        Assert.Equal("param:classId?", tree["of"]!.GetValue<string>());
        Assert.Equal("up", tree["side"]!.GetValue<string>());
        Assert.True(tree["orEmpty"]!.GetValue<bool>());
    }

    [Fact]
    public void A_tree_walk_gives_the_node_with_its_ancestors_or_its_descendants_and_ends_on_a_loop()
    {
        var parents = new Dictionary<int, int?> { [1] = null, [2] = 1, [3] = 2, [4] = 2, [5] = 1, [9] = null };
        Assert.Equal(new[] { 1, 2, 3 }, RecordTreeWhere.Walk(parents, 3, down: false));
        Assert.Equal(new[] { 2, 3, 4 }, RecordTreeWhere.Walk(parents, 2, down: true));
        Assert.Equal(new[] { 9 }, RecordTreeWhere.Walk(parents, 9, down: false));
        Assert.Equal(new[] { 77 }, RecordTreeWhere.Walk(parents, 77, down: true));   // a node the table does not hold is only itself

        var loop = new Dictionary<int, int?> { [1] = 2, [2] = 1 };
        Assert.Equal(new[] { 1, 2 }, RecordTreeWhere.Walk(loop, 1, down: false));
        Assert.Equal(new[] { 1, 2 }, RecordTreeWhere.Walk(loop, 1, down: true));
    }

    [Fact]
    public void The_tree_part_has_a_shape_and_reads_no_row_until_it_is_resolved()
    {
        Assert.True(RecordTreeWhere.IsShape(JsonNode.Parse("""{ "entity": "EquipmentClass", "parent": "ParentEquipmentClassId", "of": 5 }""")));
        Assert.False(RecordTreeWhere.IsShape(JsonNode.Parse("""{ "entity": "EquipmentClass", "of": 5 }""")));
        Assert.False(RecordTreeWhere.IsShape(JsonNode.Parse("""{ "entity": "EquipmentClass", "parent": "P", "of": 5, "side": "sideways" }""")));
        Assert.False(RecordTreeWhere.IsShape(JsonNode.Parse("""{ "entity": "Equipment Class", "parent": "P", "of": 5 }""")));
        // the node may be the field of a row another where finds; that where holds no tree itself
        Assert.True(RecordTreeWhere.IsShape(JsonNode.Parse("""{ "entity": "E", "parent": "P", "of": { "recordType": "shop.product", "field": "category", "where": { "code": "param:code" }, "optional": true } }""")));
        Assert.False(RecordTreeWhere.IsShape(JsonNode.Parse("""{ "entity": "E", "parent": "P", "of": { "recordType": "shop.product", "field": "category" } }""")));
        Assert.False(RecordTreeWhere.IsShape(JsonNode.Parse("""{ "entity": "E", "parent": "P", "of": { "recordType": "shop.product", "field": "category", "where": { "c": { "inTree": { "entity": "E", "parent": "P", "of": 5 } } } } }""")));
        // inside "$or" the part is refused: it is resolved at the top level of a where only
        Assert.False(RecordWhere.IsWhere(JsonNode.Parse("""{ "$or": [ { "a": 1 }, { "b": { "inTree": { "entity": "E", "parent": "P", "of": 5 } } } ] }"""), requireEntry: true));

        Assert.Equal("1 = 0", RecordTreeWhere.Sql("[c]", (JsonObject)JsonNode.Parse("""{ "entity": "E", "parent": "P", "of": 5 }""")!));
        Assert.Equal("1 = 0", RecordTreeWhere.Sql("[c]", (JsonObject)JsonNode.Parse("""{ "ids": [], "orEmpty": false }""")!));
        Assert.Equal("[c] IS NULL", RecordTreeWhere.Sql("[c]", (JsonObject)JsonNode.Parse("""{ "ids": [], "orEmpty": true }""")!));
        Assert.Equal("[c] IN (1, 2)", RecordTreeWhere.Sql("[c]", (JsonObject)JsonNode.Parse("""{ "ids": [1, 2], "orEmpty": false }""")!));
        Assert.Equal("([c] IS NULL OR [c] IN (1, 2))", RecordTreeWhere.Sql("[c]", (JsonObject)JsonNode.Parse("""{ "ids": [1, 2], "orEmpty": true }""")!));
    }

    [Theory]
    [InlineData("pump no flow", "pump|no|flow")]
    [InlineData("PUMP_NO_FLOW", "pump|no|flow")]
    [InlineData("pump-no-flow", "pump|no|flow")]
    [InlineData("no flow", "no|flow")]
    [InlineData(" - _ ", "")]
    public void The_search_text_is_read_as_words_without_separators_and_case(string text, string words)
        => Assert.Equal(words, string.Join("|", RecordSearchWords.Split(text)));

    [Fact]
    public void A_searched_column_loses_the_same_separators()
    {
        var sql = RecordSearchWords.Bare("[Code]");
        Assert.StartsWith("REPLACE(", sql);
        Assert.Contains("LOWER([Code])", sql);
        Assert.Contains("N'_'", sql);
        Assert.Contains("N'-'", sql);
        Assert.Contains("NCHAR(8204)", sql);
        Assert.True(Source("failure-mode-grid")[RecordSearchWords.Key]!.GetValue<bool>());
        Assert.Equal("q", Source("failure-mode-grid")["searchParam"]!.GetValue<string>());
    }

    [Fact]
    public void The_cause_names_of_a_row_are_the_active_linked_causes_in_name_order_with_the_persian_name()
    {
        var values = new Dictionary<int, Dictionary<string, object?>>
        {
            [1] = new() { ["Name"] = "Wear", ["NameFa"] = "سایش", ["IsActive"] = true },
            [2] = new() { ["Name"] = "Corrosion", ["NameFa"] = null, ["IsActive"] = true },
            [3] = new() { ["Name"] = "Old cause", ["NameFa"] = null, ["IsActive"] = false },
        };
        Assert.Equal("Corrosion, Wear / سایش", RecordLinkTexts.Compose([1, 2, 3, 8], values, "Name", "NameFa", "IsActive", ", "));
        Assert.Equal("", RecordLinkTexts.Compose([], values, "Name", "NameFa", "IsActive", ", "));

        var errors = new List<DefinitionFieldError>();
        RecordLinkTexts.Check(JsonNode.Parse("""{ "linkTexts": [ { "name": "code", "field": "nope", "entity": "x y", "label": "Name", "other": 1 } ] }""") as JsonObject, ["code", "causes"], errors);
        Assert.Contains(errors, e => e.Pointer == "/linkTexts/0/name");
        Assert.Contains(errors, e => e.Pointer == "/linkTexts/0/field");
        Assert.Contains(errors, e => e.Pointer == "/linkTexts/0/entity");
        Assert.Contains(errors, e => e.Pointer == "/linkTexts/0/other");
    }

    [Fact]
    public void A_normalize_step_may_replace_a_text()
    {
        var steps = FieldNormalize.Parse(JsonNode.Parse("""["trim", "upper", { "replace": [" ", "_"] }]"""));
        Assert.NotNull(steps);
        Assert.Equal("A_B_C", FieldNormalize.Apply(steps, " a b c "));
        Assert.Null(FieldNormalize.Parse(JsonNode.Parse("""[{ "replace": ["", "_"] }]""")));
        Assert.Null(FieldNormalize.Parse(JsonNode.Parse("""[{ "replace": [" "] }]""")));
    }

    [Fact]
    public void The_cause_choices_of_a_mode_are_the_causes_the_mode_links()
    {
        var where = (JsonObject)Source("strategy-form-causes")["where"]!;
        var linked = (JsonObject)where["id"]!["linkedFrom"]!;
        Assert.Equal("maintenance.failure-mode", linked["model"]!.GetValue<string>());
        Assert.Equal("causes", linked["field"]!.GetValue<string>());
        Assert.Equal("param:modeId", linked["id"]!.GetValue<string>());
        Assert.True(where["is-active"]!.GetValue<bool>());
    }
}
