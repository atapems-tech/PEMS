using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1398: the inputs the record engine got so that no table with a model needs the entity engine: many new records from lists, narrow read grants, the choices of another model's lookup, a condition for a parameter that is not given, and a second name of a group. The parts that need no database.</summary>
public sealed class RecordEngineInputsTests
{
    private static JsonObject Obj(string json) => (JsonObject)JsonNode.Parse(json)!;

    private static string[] Pointers(IEnumerable<DefinitionFieldError> errors) => errors.Select(e => e.Pointer).ToArray();

    // ---- record.createMany

    private static string[] CreateMany(string sources)
        => Pointers(new RecordCreateManyAction(null!).ValidateParameters(Obj($$"""{ "model": "shop.item", "permission": "Shop.Prepare", "sources": {{sources}} }""")));

    [Fact]
    public void Many_records_come_from_the_rows_of_models_and_the_lines_of_a_text()
    {
        Assert.Empty(CreateMany("""
            [ { "model": "shop.test", "where": { "state": "passed", "valid-until": { "gte": "$now" } },
                "map": { "parent": { "input": "id" }, "kind": { "value": "Test" }, "reference": { "from": "id" }, "text": { "text": "{order.number} until {valid-until:yyyy-MM-dd}, {state.stored}" } } },
              { "lines": "notes", "map": { "parent": { "input": "id" }, "text": { "from": "line" } } } ]
            """));
        Assert.Equal(["/sources"], CreateMany("[]"));
    }

    [Theory]
    [InlineData("""{ "map": { "a": { "value": 1 } } }""", "/sources/0/model")]
    [InlineData("""{ "model": "shop.test" }""", "/sources/0/map")]
    [InlineData("""{ "model": "shop.test", "colour": 1, "map": { "a": { "value": 1 } } }""", "/sources/0/colour")]
    [InlineData("""{ "model": "shop.test", "map": { "a": { "from": "x", "value": 1 } } }""", "/sources/0/map/a")]
    [InlineData("""{ "model": "shop.test", "map": { "a": { "text": "no place" } } }""", "/sources/0/map/a")]
    [InlineData("""{ "lines": "notes", "map": { "a": { "from": "title" } } }""", "/sources/0/map/a")]   // a line has no fields
    public void A_wrong_source_is_refused_where_it_stands(string source, string pointer) => Assert.Contains(pointer, CreateMany($"[{source}]"));

    [Fact]
    public void A_value_is_a_field_a_fixed_word_an_input_or_a_text_with_places()
    {
        var row = new Dictionary<string, object?> { ["id"] = 7, ["order"] = 3, ["until"] = new DateTime(2026, 12, 25, 9, 30, 0), ["state"] = "under-review", ["state.stored"] = "UnderReview", ["place"] = null };
        var read = new RecordCreateManySources.Read([row], new Dictionary<string, IReadOnlyDictionary<int, Dictionary<string, object?>>>
            { ["order"] = new Dictionary<int, Dictionary<string, object?>> { [3] = new() { ["number"] = "O-3" } } });
        string? Value(string spec, string culture = "en") => RecordCreateManySources.Value(Obj(spec), row, read, new ActionInvocation(new Dictionary<string, string?> { ["owner"] = "12" }, culture, [], null));
        Assert.Equal(("7", "Test", "12"), (Value("""{ "from": "id" }"""), Value("""{ "value": "Test" }"""), Value("""{ "input": "owner" }""")));
        Assert.Null(Value("""{ "from": "place" }"""));
        Assert.Equal("O-3 () until 2026-12-25 09:30: UnderReview", Value("""{ "text": "{order.number} ({place}) until {until:yyyy-MM-dd HH:mm}: {state.stored}" }"""));

        const string both = """{ "text": { "en": "Status: {state.stored}", "fa": "وضعیت: {state.stored}" } }""";
        Assert.Equal(("Status: UnderReview", "وضعیت: UnderReview"), (Value(both), Value(both, "fa-IR")));

        var (own, pointed) = RecordCreateManySources.Names(Obj("""{ "a": { "from": "id" }, "b": { "text": "{order.number} {state.stored} {until:yyyy}" } }"""));
        Assert.Equal(["id", "order", "state", "until"], own);
        Assert.Equal(["number"], Assert.Single(pointed).Value);
        Assert.Equal(["first", "second"], RecordCreateManySources.Lines(" first \r\n\n second "));
    }

    // ---- access.grants and byGrant

    private const string Supplier = """
        { "titleField": "name", "fields": [ { "slug": "name", "type": "text", "maxLength": 50 }, { "slug": "code", "type": "text", "maxLength": 20 }, { "slug": "tax-no", "type": "text", "maxLength": 20 } ],
          "grants": [ { "permission": "Shop.Order", "fields": ["name", "is-active"] }, { "roles": ["Planner"], "fields": ["code"] }, { "permission": "Shop.View" } ] }
        """;

    [Fact]
    public void A_grant_names_who_and_which_fields()
    {
        var type = ModelRecords.Parse("shop", "supplier", Supplier);
        Assert.Equal([("Shop.Order", 0, 2), (null, 1, 1), ("Shop.View", 0, 0)], type.Grants.Select(g => (g.Permission, g.Roles.Count, g.Fields.Count)));

        static string[] Check(string grants) { var errors = new List<DefinitionFieldError>(); RecordFieldGrants.Validate(Obj($$"""{ "grants": {{grants}} }"""), errors); return Pointers(errors); }
        Assert.Empty(Check("""[ { "permission": "Shop.Order", "fields": ["name"] }, { "roles": ["Planner"], "fields": ["code"] } ]"""));
        Assert.Equal(["/grants"], Check("{}"));
        Assert.All(["""{ "fields": ["name"] }""", """{ "permission": "Shop.Order", "roles": ["Planner"] }""", """{ "permission": "Shop.Order", "fields": [] }""", """{ "permission": "Shop.Order", "colour": 1 }"""],
            grant => Assert.Contains("/grants/0", Check($"[{grant}]")));
    }

    [Fact]
    public void A_grant_is_asked_for_every_field_a_source_reads_also_in_its_conditions()
    {
        var type = ModelRecords.Parse("shop", "supplier", Supplier);
        string[]? Read(params (string Key, string? Value)[] parameters) => RecordFieldGrants.SourceNames(type, parameters.ToDictionary(p => p.Key, p => p.Value))?.Distinct().Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(["is-active", "name"], Read(("model", "shop.supplier")));   // a choice list: the title, and which rows are active
        Assert.Equal(["code", "name", "tax-no"], Read(("model", "shop.supplier"), ("fields", """["code"]"""), ("sort", """["-name"]"""), ("where", """{ "$or": [ { "tax-no": "1" }, { "name": "x" } ] }""")));
        Assert.Contains("tax-no", Read(("model", "shop.supplier"), ("fields", """["code"]"""), ("where", """{ "$expr": "row['tax-no'] == row.code" }"""))!);
        Assert.Contains("tax-no", Read(("model", "shop.supplier"), ("fields", """["code"]"""), ("orderBy", """[{ "expression": "row['tax-no'] == row.code", "desc": true }]"""))!);
        Assert.Null(Read(("model", "shop.supplier"), ("fields", """["code"]"""), ("rowsFrom", "{}")));   // an input a grant does not open
    }

    // ---- the choices of another model's lookup

    [Fact]
    public void The_choices_of_a_lookup_name_its_model_and_its_field_together()
    {
        static string[] Check(string more) => Pointers(new RecordOptionsProvider(null!).ValidateParameters(Obj($$"""{ "model": "shop.supplier", "label": "name"{{more}} }""")));
        Assert.Empty(Check(""", "fieldOf": "shop.order", "field": "supplier" """));
        Assert.Empty(Check(""", "byGrant": true """));
        Assert.Contains("/fieldOf", Check(""", "fieldOf": "shop.order" """));
        Assert.Contains("/fieldOf", Check(""", "fieldOf": "order", "field": "supplier" """));
    }

    // ---- "given": false, and "as" of a total

    [Fact]
    public void A_condition_may_hold_only_while_a_parameter_is_not_given()
    {
        var where = Obj("""{ "is-active": true, "status": "param:status?", "$when": [ { "param": "status", "given": false, "where": { "status": { "in": ["Open"] } } } ] }""");
        Assert.True(RecordWhere.IsWhere(where, requireEntry: true));
        JsonObject Read(string? status) => WhereWords.BindParams(RecordWhereWhen.Apply(where, _ => status), _ => status)!;
        Assert.DoesNotContain("\"in\"", Read("Closed").ToJsonString());
        Assert.Contains("Closed", Read("Closed").ToJsonString());
        Assert.Contains("\"in\":[\"Open\"]", Read(null).ToJsonString());
        Assert.False(RecordWhere.IsWhere(Obj("""{ "$when": [ { "param": "status", "given": "no", "where": { "status": "Open" } } ] }"""), requireEntry: true));
    }

    [Fact]
    public void A_total_gives_its_group_a_second_name()
    {
        static string[] Check(string second) => Pointers(new RecordAggregateProvider(null!).ValidateParameters(
            Obj($$"""{ "model": "shop.order", "groupBy": "supplier", "measures": [ { "name": "orders", "fn": "count" } ], "as": {{second}} }""")));
        Assert.Empty(Check("""{ "supplierId": "supplier" }"""));
        Assert.Contains("/as", Check("""{ "supplierId": "customer" }"""));
        Assert.Contains("/as", Check("""{ "supplier id": "supplier" }"""));
    }
}
