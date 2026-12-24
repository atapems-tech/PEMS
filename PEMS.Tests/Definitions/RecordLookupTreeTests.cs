using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1350 (ERP round 1, e08): the path of a lookup whose field does not point to the tree model itself (<c>target</c> next to <c>path</c>), and <c>maxRows</c> of record-options. The work request shows
/// the full path of its location again and its form offers every location by its path; the operation WorkRequestPage.LocationChoices is deleted.
/// </summary>
public sealed class RecordLookupTreeTests
{
    private const string Job = """
        { "fields": [
            { "slug": "title", "type": "text", "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "place", "type": "lookup", "target": "wq.place", "title": { "fa": "محل", "en": "Place" } },
            { "slug": "yard", "type": "lookup", "target": "entity:NoSuchEntity", "title": { "fa": "محوطه", "en": "Yard" } } ] }
        """;

    private static RecordType Type() => ModelRecords.Parse("wq", "job", Job);
    private static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();

    private static List<string> Codes(string lookups)
        => new RecordGridProvider(null!).ValidateParameters(Obj($$"""{ "recordType": "wq.job", "fields": ["title", "place"], "lookups": [ {{lookups}} ] }""")).Select(e => $"{e.Pointer} {e.Code}").ToList();

    [Fact]
    public void A_target_stands_next_to_a_field_only_with_a_path_to_a_model()
    {
        Assert.Empty(Codes("""{ "name": "p", "field": "place", "label": "code", "path": true }"""));
        Assert.Empty(Codes("""{ "name": "p", "field": "place", "target": "wq.place", "label": "code", "path": { "separator": " > " } }"""));
        Assert.Equal(["/lookups/0/target wrong-type"], Codes("""{ "name": "p", "field": "place", "target": "wq.place", "label": "code" }"""));
        Assert.Equal(["/lookups/0/target wrong-type"], Codes("""{ "name": "p", "field": "place", "target": "entity:Place", "label": "code", "path": true }"""));
        Assert.Equal(["/lookups/0/path wrong-lookup"], Codes("""{ "name": "p", "field": "place", "label": "{code} {title}", "path": true }"""));
    }

    [Fact]
    public void The_field_of_a_path_is_read_as_a_lookup_to_the_named_model()
    {
        var type = Type();
        var plain = Obj("""{ "name": "p", "field": "place", "label": "code", "path": true }""");
        var (same, unchanged) = RecordLookupTree.Over(type, plain);
        Assert.Same(type, same);
        Assert.Same(plain, unchanged);

        // the id an earlier lookup gave
        var (chained, lookup) = RecordLookupTree.Over(type, Obj("""{ "name": "p", "from": "unitId", "target": "wq.unit", "label": "code", "path": true }"""));
        Assert.Equal(("lookup", "wq.unit"), (chained.Field("unitId")!.Type, chained.Field("unitId")!.Target));
        Assert.Equal("unitId", (string?)lookup["field"]);
        Assert.Null(lookup["from"]);
        Assert.Null(type.Field("unitId"));   // the shared type is not changed

        Assert.Equal("wq.place", RecordLookupTree.Over(type, Obj("""{ "name": "p", "field": "place", "target": "wq.place", "label": "code", "path": true }""")).Type.Field("place")!.Target);
        // an id of one table names another row in another table: refused
        Assert.Throws<GridQueryException>(() => RecordLookupTree.Over(type, Obj("""{ "name": "p", "field": "place", "target": "wq.unit", "label": "code", "path": true }""")));
        Assert.Throws<GridQueryException>(() => RecordLookupTree.Over(type, Obj("""{ "name": "p", "field": "yard", "target": "wq.place", "label": "code", "path": true }""")));
    }

    [Fact]
    public void The_options_of_a_long_list_name_their_cap()
    {
        static List<string> Errors(string more) => new RecordOptionsProvider(null!).ValidateParameters(Obj($$"""{ "recordType": "wq.place", "label": "code" {{more}} }""")).Select(e => e.Pointer).ToList();
        Assert.Empty(Errors(""", "path": true, "maxRows": 20000"""));
        Assert.Equal(["/maxRows"], Errors(""", "maxRows": 0"""));
        Assert.Equal(["/maxRows"], Errors(""", "maxRows": 20001"""));
        Assert.Equal(["/maxRows"], Errors(""", "maxRows": "many" """));

        Assert.Equal(RecordOptionsProvider.MaxOptions, RecordOptionRows.Of(new Dictionary<string, string?>()));
        Assert.Equal(20000, RecordOptionRows.Of(new Dictionary<string, string?> { ["maxRows"] = "20000" }));
        Assert.Contains("TOP (5000)", RecordOptionsProvider.OptionsSql(Type(), ["[title]"], "", null, ["[title]"], false, 5000), StringComparison.Ordinal);
    }

    [Fact]
    public void The_work_request_shows_the_path_of_its_location()
    {
        var parameters = (JsonObject)ShippedDefinitions.Payload("data-source", "work-request-head")["parameters"]!;
        Assert.Empty(new RecordGridProvider(null!).ValidateParameters(parameters));
        var location = parameters["lookups"]!.AsArray().OfType<JsonObject>().Single(l => (string?)l["name"] == "location");
        Assert.True(RecordLookupTree.Names(location));
        Assert.Equal(("assets.functional-location", "code", "WorkRequest.View"), ((string?)location["target"], (string?)location["label"], (string?)location["permission"]));

        // the field points to the entity whose table the tree model adopts, by the same key
        var field = ShippedDefinitions.Payload("model", "work.work-request")["fields"]!.AsArray().Single(f => (string?)f!["slug"] == (string?)location["field"])!;
        var tree = ShippedDefinitions.Payload("model", "assets.functional-location");
        Assert.Equal("entity:" + (string?)tree["adopt"]!["entity"], (string?)field["target"]);
        Assert.Equal(("FunctionalLocations", "FunctionalLocationId"), ((string?)tree["adopt"]!["table"]!["name"], (string?)tree["adopt"]!["table"]!["key"]));
        Assert.Null(tree["adopt"]!["write"]);
        Assert.Equal("parent", RecordLookupPaths.ParentOf(ModelRecords.Parse("assets", "functional-location", tree.ToJsonString()))!.Name);
    }

    [Fact]
    public void The_request_form_offers_every_active_location_by_its_path_under_the_right_to_create_a_request()
    {
        var payload = ShippedDefinitions.Payload("data-source", "work-request-locations");
        var parameters = (JsonObject)payload["parameters"]!;
        Assert.Equal(("record-options", "WorkRequest.Create"), ((string?)payload["provider"], (string?)payload["permission"]));
        Assert.Empty(new RecordOptionsProvider(null!).ValidateParameters(parameters));
        Assert.True(RecordLookupPaths.IsPath(parameters["path"]));
        Assert.Null(parameters["activeOnly"]);   // the active ones, as before
        Assert.Equal(("WorkRequest.Create", RecordOptionRows.Most), ((string?)parameters["permission"], (int)parameters["maxRows"]!));
        Assert.Null(typeof(RecordLookupTree).Assembly.GetType("PEMS.Web.Functions.Work.WorkRequestFunctions"));
    }

    [Fact]
    public void A_path_is_root_first_and_ends_at_a_missing_ancestor_or_a_cycle()
    {
        var nodes = new Dictionary<int, (int? Parent, string Text)> { [1] = (null, "PLANT"), [2] = (1, "AREA"), [3] = (2, "UNIT"), [4] = (9, "ORPHAN"), [5] = (5, "LOOP") };
        Assert.Equal("PLANT / AREA / UNIT", RecordLookupPaths.Path(nodes, 3, " / ", 20));
        Assert.Equal("ORPHAN", RecordLookupPaths.Path(nodes, 4, " / ", 20));
        Assert.Equal("LOOP", RecordLookupPaths.Path(nodes, 5, " / ", 20));
    }
}
