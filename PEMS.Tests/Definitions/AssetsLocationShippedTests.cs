using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1, assets): light spec tests over the shipped definitions in place of the deleted functional location reads (list, choices, picker nodes, validation) and the
/// equipment of a location, and over the path of a tree model (lookup <c>path</c>, options <c>path</c>). No database.
/// </summary>
public sealed class AssetsLocationShippedTests
{
    private static JsonObject Model(string slug) => ShippedDefinitions.Payload("model", "assets." + slug);

    [Theory]
    [InlineData("functional-location")]
    [InlineData("equipment")]
    [InlineData("asset")]
    public void The_models_parse_with_their_table(string slug)
        => Assert.NotEmpty(ModelRecords.Parse("assets", slug, Model(slug).ToJsonString()).Fields);

    [Fact]
    public void The_module_lists_its_models_and_no_longer_holds_the_location_sources()
    {
        var payload = JsonNode.Parse(File.ReadAllText(Path.Combine(ShippedDefinitions.Folder, "module", "core", "assets.json")))!["payload"]!;
        var models = payload["contents"]!["models"]!.AsArray().Select(m => m!.GetValue<string>()).ToArray();

        foreach (var slug in new[] { "functional-location", "equipment", "asset" }) Assert.Contains("assets." + slug, models);
        Assert.Null(payload["sources"]!["asset-location-options"]);
        Assert.Null(payload["sources"]!["functional-location-tree-nodes"]);
    }

    [Fact]
    public void The_location_reads_and_the_equipment_of_a_location_are_gone_from_the_code()
    {
        var web = typeof(EngineRegistrations).Assembly;

        Assert.Null(web.GetType("PEMS.Web.Functions.Assets.AssetPagesFunctions"));
        Assert.Null(web.GetType("PEMS.Web.Functions.Assets.EquipmentPagesFunctions"));
        Assert.Null(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly.GetType("PEMS.Application.DTOs.FunctionalLocationListDto"));
    }

    [Theory]
    [InlineData("functional-location-grid")]
    [InlineData("equipment-by-location")]
    public void The_record_sources_pass_the_check_of_the_record_grid(string key)
    {
        var payload = ShippedDefinitions.Payload("data-source", key);

        Assert.Equal("record", payload["provider"]!.GetValue<string>());
        Assert.Empty(new RecordGridProvider(null!).ValidateParameters((JsonObject)payload["parameters"]!));
    }

    [Fact]
    public void The_location_list_keeps_its_permission_its_path_and_its_two_counts()
    {
        var payload = ShippedDefinitions.Payload("data-source", "functional-location-grid");
        var parameters = (JsonObject)payload["parameters"]!;

        Assert.Equal("FunctionalLocation.View", payload["permission"]!.GetValue<string>());
        Assert.Equal(new[] { "parentCode", "path" }, parameters["lookups"]!.AsArray().Select(l => l!["name"]!.GetValue<string>()).ToArray());
        Assert.True(RecordLookupPaths.IsPath(parameters["lookups"]![1]!["path"]));
        Assert.Equal(new[] { "assets.equipment", "assets.asset" }, parameters["counts"]!.AsArray().Select(c => c!["recordType"]!.GetValue<string>()).ToArray());
        Assert.All(parameters["counts"]!.AsArray(), c => Assert.Equal("functional-location", c!["parent"]!.GetValue<string>()));
    }

    [Fact]
    public void The_location_choices_are_the_options_of_the_model_labelled_by_their_path()
    {
        var payload = ShippedDefinitions.Payload("data-source", "asset-location-options");
        var parameters = (JsonObject)payload["parameters"]!;

        Assert.Equal("record-options", payload["provider"]!.GetValue<string>());
        Assert.Empty(new RecordOptionsProvider(null!).ValidateParameters(parameters));
        Assert.True(RecordLookupPaths.IsPath(parameters["path"]));
    }

    [Theory]
    [InlineData("functional-location-create")]
    [InlineData("functional-location-edit")]
    public void A_location_write_holds_the_rules_the_validation_operation_held(string key)
    {
        var parameters = (JsonObject)ShippedDefinitions.Payload("action", key)["parameters"]!;

        Assert.Null(parameters["validate"]);
        Assert.Equal("assets.functional-location", parameters["recordType"]!.GetValue<string>());   // the model holds the tree, the unique active code and the active parent
        Assert.Equal("parent", parameters["map"]!["parentId"]!.GetValue<string>());
        var fields = ShippedDefinitions.Payload("model", "assets.functional-location")["fields"]!.AsArray();
        Assert.All(new[] { "code", "name" }, name => Assert.True((bool?)fields.Single(f => (string?)f!["slug"] == name)!["required"]));   // of every write
    }

    [Fact]
    public void The_model_holds_the_tree_and_the_unique_active_code()
    {
        var type = ModelRecords.Parse("assets", "functional-location", Model("functional-location").ToJsonString());

        Assert.Equal("parent", RecordLookupPaths.ParentOf(type)!.Name);
        Assert.Equal("code", Model("functional-location")["unique"]![0]!["fields"]![0]!.GetValue<string>());
        Assert.True(Model("functional-location")["unique"]![0]!["where"]!["is-active"]!.GetValue<bool>());
        Assert.Equal("parent-equipment", RecordLookupPaths.ParentOf(ModelRecords.Parse("assets", "equipment", Model("equipment").ToJsonString()))!.Name);
        Assert.Null(RecordLookupPaths.ParentOf(ModelRecords.Parse("assets", "asset", Model("asset").ToJsonString())));
    }

    /// <summary>SCRUM-1086: one writer per table: the models write these four, the catalog only reads them, and the create and edit actions keep the permissions the catalog asked.</summary>
    [Theory]
    [InlineData("Equipment", "equipment-create", "Equipment.Create")]
    [InlineData("FunctionalLocation", "functional-location-create", "FunctionalLocation.Create")]
    [InlineData("FunctionalLocation", "functional-location-edit", "FunctionalLocation.Edit")]
    [InlineData("Instrument", "instrument-create", null)]
    [InlineData("Instrument", "instrument-edit", null)]
    [InlineData("MechanicalEquipment", "mechanical-equipment-create", null)]
    [InlineData("MechanicalEquipment", "mechanical-equipment-edit", null)]
    public void The_model_writes_the_table_the_catalog_only_reads(string entity, string action, string? permission)
    {
        var registered = EntityCatalog.Default().Get(entity)!;
        var payload = ShippedDefinitions.Payload("action", action);

        Assert.Empty(registered.Writable);
        Assert.Null(registered.CreatePermission);
        Assert.Null(registered.EditPermission);
        Assert.StartsWith("record.", payload["handler"]!.GetValue<string>());
        Assert.Equal(permission, (string?)payload["permission"]);
    }

    // ---- the path of a tree model (engine input)

    private static readonly Dictionary<int, (int? Parent, string Text)> Nodes = new()
    {
        [1] = (null, "PLANT"), [2] = (1, "AREA"), [3] = (2, "UNIT"), [4] = (9, "ORPHAN"), [5] = (6, "LOOP-A"), [6] = (5, "LOOP-B"),
    };

    [Fact]
    public void A_path_is_the_label_of_the_row_and_of_its_ancestors_root_first()
    {
        Assert.Equal("PLANT / AREA / UNIT", RecordLookupPaths.Path(Nodes, 3, " / ", 20));
        Assert.Equal("PLANT", RecordLookupPaths.Path(Nodes, 1, " / ", 20));
        Assert.Equal("PLANT > AREA", RecordLookupPaths.Path(Nodes, 2, " > ", 20));
        Assert.Equal("AREA PLANT / AREA", RecordLookupPaths.Shown(System.Text.Json.Nodes.JsonNode.Parse("""{ "own": true }"""), Nodes, 2, 20));   // SCRUM-1385: the own label first
    }

    [Fact]
    public void A_path_ends_at_a_missing_ancestor_a_cycle_or_the_depth_of_the_tree()
    {
        Assert.Equal("ORPHAN", RecordLookupPaths.Path(Nodes, 4, " / ", 20));
        Assert.Equal("LOOP-B / LOOP-A", RecordLookupPaths.Path(Nodes, 5, " / ", 20));
        Assert.Equal("AREA / UNIT", RecordLookupPaths.Path(Nodes, 3, " / ", 2));
        Assert.Null(RecordLookupPaths.Path(Nodes, 77, " / ", 20));
    }

    [Theory]
    [InlineData("""{ "name": "p", "field": "id", "label": "code", "path": true }""", true)]
    [InlineData("""{ "name": "p", "field": "id", "label": "code", "path": { "separator": " > " } }""", true)]
    [InlineData("""{ "name": "p", "field": "id", "label": "code", "path": "yes" }""", false)]
    [InlineData("""{ "name": "p", "field": "id", "label": "{code} {name}", "path": true }""", false)]
    [InlineData("""{ "name": "p", "field": "id", "path": true }""", false)]
    [InlineData("""{ "name": "p", "field": "id", "label": "code", "path": true, "visibleAs": "seen" }""", false)]
    [InlineData("""{ "name": "p", "field": "id", "label": "code", "path": { "separator": "123456789" } }""", false)]
    public void The_path_of_a_lookup_is_checked(string lookup, bool fits)
    {
        var errors = new List<DefinitionFieldError>();

        RecordLookupPaths.Check((JsonObject)JsonNode.Parse(lookup)!, 0, errors);

        Assert.Equal(fits, errors.Count == 0);
    }

    [Theory]
    [InlineData("""{ "recordType": "assets.functional-location", "label": "code", "path": true }""", true)]
    [InlineData("""{ "recordType": "assets.functional-location", "label": "{code} {name}", "path": true }""", false)]
    [InlineData("""{ "recordType": "assets.functional-location", "label": "code", "path": true, "distinct": true }""", false)]
    public void The_path_of_the_options_is_checked(string parameters, bool fits)
    {
        var errors = new List<DefinitionFieldError>();

        RecordLookupPaths.CheckOptions((JsonObject)JsonNode.Parse(parameters)!, errors);

        Assert.Equal(fits, errors.Count == 0);
    }
}
