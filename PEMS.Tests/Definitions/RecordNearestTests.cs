using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1086 (ERP finish B3): the record whose number is nearest to a text of the row, and a source count that asks the counted source for each row. No database.</summary>
public sealed class RecordNearestTests
{
    private static readonly HashSet<string> Columns = ["id", "drawing-no", "site"];

    private static List<DefinitionFieldError> Nearest(string json)
    {
        var errors = new List<DefinitionFieldError>();
        RecordNearest.Check(JsonNode.Parse(json)!.AsObject(), "/nearest/0", Columns, errors);
        return errors;
    }

    private static List<DefinitionFieldError> Count(string json)
    {
        var errors = new List<DefinitionFieldError>();
        RecordSourceCounts.Check(JsonNode.Parse(json)!.AsObject(), "/sourceCounts/0", Columns, errors);
        return errors;
    }

    [Fact]
    public void The_same_number_wins_then_the_one_without_its_revision_then_the_longest_beginning()
    {
        RecordNearest.Candidate[] drawings = [new(1, "PID-100"), new(2, "PID-1005"), new(3, null), new(4, "XY-7")];

        Assert.Equal(2, RecordNearest.Of(drawings, "PID-1005"));
        Assert.Equal(1, RecordNearest.Of(drawings, " pid-100 "));
        Assert.Equal(4, RecordNearest.Of(drawings, "XY-7 Rev 2"));
        Assert.Null(RecordNearest.Of(drawings, "ZZ"));
        Assert.Null(RecordNearest.Of(drawings, " "));
        Assert.Null(RecordNearest.Of([], "PID-100"));
    }

    [Fact]
    public void A_nearest_column_names_its_text_its_model_and_its_number()
    {
        Assert.Empty(Nearest("""{ "name": "drawingId", "field": "drawing-no", "recordType": "shop.drawing", "code": "number", "match": { "site": "site" }, "where": { "is-active": true }, "everyRow": true }"""));
        Assert.Equal("/nearest/0/field", Assert.Single(Nearest("""{ "name": "n", "field": "other", "recordType": "shop.drawing", "code": "number" }""")).Pointer);
        Assert.Equal("/nearest/0/code", Assert.Single(Nearest("""{ "name": "n", "field": "drawing-no", "recordType": "shop.drawing" }""")).Pointer);
        Assert.Equal("/nearest/0/match", Assert.Single(Nearest("""{ "name": "n", "field": "drawing-no", "recordType": "shop.drawing", "code": "number", "match": { "site": "other" } }""")).Pointer);
        Assert.Equal("/nearest/0/near", Assert.Single(Nearest("""{ "name": "n", "field": "drawing-no", "recordType": "shop.drawing", "code": "number", "near": 1 }""")).Pointer);
    }

    [Fact]
    public void A_source_count_names_a_column_or_what_it_asks_the_source_with()
    {
        Assert.Empty(Count("""{ "name": "n", "source": "customer-orders", "column": "customerId" }"""));
        Assert.Empty(Count("""{ "name": "n", "source": "customer-orders", "match": { "id": "id" } }"""));
        Assert.Equal("/sourceCounts/0/match", Assert.Single(Count("""{ "name": "n", "source": "customer-orders", "match": { "id": "other" } }""")).Pointer);
        Assert.Equal("/sourceCounts/0/match", Assert.Single(Count("""{ "name": "n", "source": "customer-orders", "match": { "id": "id" }, "column": "customerId" }""")).Pointer);
        Assert.Equal("/sourceCounts/0/column", Assert.Single(Count("""{ "name": "n", "source": "customer-orders" }""")).Pointer);
    }
}
