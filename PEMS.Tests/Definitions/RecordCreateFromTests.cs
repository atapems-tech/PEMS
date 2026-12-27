using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1004 (ADR-0017): the record.createFrom step copies the rows of a template record type into child records: its parameters, the mapping of one row, the row limit and the names it reads.</summary>
public sealed class RecordCreateFromTests
{
    private static JsonObject Json(string text) => (JsonObject)JsonNode.Parse(text)!;

    private static readonly RecordType Template = ModelRecords.Parse("audit", "template-item", """
        { "titleField": "title", "fields": [
          { "slug": "title", "type": "text", "maxLength": 200, "title": { "fa": "عنوان", "en": "Title" } },
          { "slug": "category", "type": "text", "maxLength": 50, "title": { "fa": "دسته", "en": "Category" } },
          { "slug": "weight", "type": "decimal", "title": { "fa": "وزن", "en": "Weight" } },
          { "slug": "sort-order", "type": "number", "title": { "fa": "ترتیب", "en": "Order" } } ] }
        """);

    private static readonly RecordType Item = ModelRecords.Parse("audit", "item", """
        { "titleField": "title", "fields": [
          { "slug": "title", "type": "text", "maxLength": 200, "required": true, "title": { "fa": "عنوان", "en": "Title" } },
          { "slug": "weight", "type": "decimal", "title": { "fa": "وزن", "en": "Weight" } },
          { "slug": "points", "type": "number", "title": { "fa": "امتیاز", "en": "Points" } },
          { "slug": "audit-id", "type": "lookup", "target": "audit.audit", "title": { "fa": "ممیزی", "en": "Audit" } } ] }
        """);

    private const string Valid = """
        { "recordType": "audit.item", "source": { "recordType": "audit.template-item", "where": { "is-active": true }, "match": { "category": "category" }, "order": "sort-order" },
          "map": { "title": "title", "weight": "weight" }, "parent": "audit-id", "defaults": { "points": 0 }, "limit": 100 }
        """;

    private static IReadOnlyList<DefinitionFieldError> Validate(string parameters) => new RecordCreateFromAction(null!).ValidateParameters(Json(parameters));

    [Fact]
    public void The_step_names_a_child_a_source_and_a_map()
    {
        Assert.Equal("record.createFrom", new RecordCreateFromAction(null!).Key);
        Assert.Empty(Validate(Valid));
        Assert.Contains(Validate("""{ "recordType": "audit.item", "map": { "title": "title" } }"""), e => e.Pointer == "/source");
        Assert.Contains(Validate("""{ "recordType": "audit.item", "source": { "recordType": "audit.template-item" } }"""), e => e.Pointer == "/map");
        Assert.Contains(Validate("""{ "recordType": "audit.item", "source": { "recordType": "Bad Key" }, "map": { "title": "title" } }"""), e => e.Pointer == "/source/recordType");
        Assert.Contains(Validate("""{ "recordType": "audit.item", "source": { "recordType": "audit.template-item", "match": { "category": 3 } }, "map": { "title": "title" } }"""), e => e.Pointer == "/source/match/category");
        Assert.Contains(Validate("""{ "recordType": "audit.item", "source": { "recordType": "audit.template-item", "sql": "x" }, "map": { "title": "title" } }"""), e => e.Pointer == "/source/sql");
        Assert.Contains(Validate("""{ "recordType": "audit.item", "source": { "recordType": "audit.template-item" }, "map": { "title; DROP": "title" } }"""), e => e.Pointer == "/map");
        Assert.Contains(Validate("""{ "recordType": "audit.item", "source": { "recordType": "audit.template-item" }, "map": { "title": "title" }, "parent": "audit id" }"""), e => e.Pointer == "/parent");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("5001")]
    [InlineData("\"10\"")]
    public void The_limit_is_a_whole_number_up_to_5000(string limit)
        => Assert.Contains(Validate($$"""{ "recordType": "audit.item", "source": { "recordType": "audit.template-item" }, "map": { "title": "title" }, "limit": {{limit}} }"""), e => e.Pointer == "/limit");

    [Fact]
    public void Without_a_limit_at_most_500_rows_are_copied()
    {
        Assert.Equal(RecordCreateFromAction.MaxRows, RecordCreateFromAction.Limit(Json("""{ }""")));
        Assert.Equal(500, RecordCreateFromAction.MaxRows);
        Assert.Equal(100, RecordCreateFromAction.Limit(Json(Valid)));
        Assert.Equal(5000, RecordCreateFromAction.Limit(Json("""{ "limit": 5000 }""")));   // SCRUM-1350: a definition may ask for more than the usual 500
    }

    [Fact]
    public void A_template_row_is_mapped_into_the_child_fields_and_a_value_that_does_not_fit_names_its_source_field()
    {
        var row = new Dictionary<string, object?>(StringComparer.Ordinal);
        var source = new Dictionary<string, object?> { ["title"] = "Fire exits are clear", ["weight"] = 2.5m, ["sort-order"] = 3 };
        Assert.Null(RecordCreateFromAction.MapRow(Item, Json("""{ "title": "title", "weight": "weight", "sort-order": "points" }"""), source, "user1", row));
        Assert.Equal("Fire exits are clear", row["title"]);
        Assert.Equal(2.5m, row["weight"]);
        Assert.Equal(3, row["points"]);

        var empty = new Dictionary<string, object?>(StringComparer.Ordinal);
        Assert.Null(RecordCreateFromAction.MapRow(Item, Json("""{ "weight": "weight" }"""), new Dictionary<string, object?> { ["weight"] = null }, null, empty));
        Assert.Null(empty["weight"]);

        Assert.Equal("title", RecordCreateFromAction.MapRow(Item, Json("""{ "title": "points" }"""), source, null, new Dictionary<string, object?>()));   // text into a number
        Assert.Equal("title", RecordCreateFromAction.MapRow(Item, Json("""{ "title": "missing" }"""), source, null, new Dictionary<string, object?>()));  // not a child field
    }

    [Fact]
    public void The_names_read_from_the_source_are_checked_against_the_source_record_type()
    {
        var types = new Dictionary<string, RecordType> { [Template.Key] = Template, [Item.Key] = Item };
        Assert.Empty(RecordSchemaApplier.SourceUsage("action a", Json(Valid), types));
        Assert.Empty(RecordSchemaApplier.Usage("action a", Json(Valid), types));
        Assert.Contains(RecordSchemaApplier.SourceUsage("action a", Json(Valid.Replace("\"order\": \"sort-order\"", "\"order\": \"rank\"", StringComparison.Ordinal)), types), p => p.Contains("'rank'", StringComparison.Ordinal));
        Assert.Contains(RecordSchemaApplier.SourceUsage("action a", Json(Valid.Replace("\"weight\": \"weight\"", "\"score\": \"weight\"", StringComparison.Ordinal)), types), p => p.Contains("'score'", StringComparison.Ordinal));
        Assert.Contains(RecordSchemaApplier.SourceUsage("action a", Json(Valid.Replace("audit.template-item", "no.such-list", StringComparison.Ordinal)), types), p => p.Contains("does not exist", StringComparison.Ordinal));
        Assert.Empty(RecordSchemaApplier.SourceUsage("action a", Json("""{ "recordType": "audit.item", "map": { "a": "title" } }"""), types));   // record.create has no source
    }
}
