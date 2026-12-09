using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1034: a record grid reads a hierarchy (a lookup of the type to itself) in tree order with depth: the order walk and the definition check of <c>tree</c>.</summary>
public sealed class RecordGridTreeTests
{
    private static Dictionary<string, object?> Row(int id, int? parentId, string title)
        => new(StringComparer.Ordinal) { ["id"] = id, ["parentId"] = parentId, ["title"] = title };

    private static IReadOnlyList<DefinitionFieldError> Grid(string parameters) => new RecordGridProvider(null!).ValidateParameters((JsonObject)JsonNode.Parse(parameters)!);

    [Fact]
    public void Children_follow_their_parent_and_siblings_keep_the_given_order()
    {
        // the given order is the grid's sort (here by title): A, A1, A2, B, B1
        var rows = new[] { Row(1, null, "A"), Row(4, 1, "A1"), Row(3, 1, "A2"), Row(2, null, "B"), Row(5, 2, "B1"), Row(6, 4, "A1a") };
        var walked = RecordGridProvider.Walk(rows, "parentId");
        Assert.Equal(new[] { "A", "A1", "A1a", "A2", "B", "B1" }, walked.Select(w => (string)w.Row["title"]!).ToArray());
        Assert.Equal(new[] { 0, 1, 2, 1, 0, 1 }, walked.Select(w => w.Depth).ToArray());
    }

    [Fact]
    public void A_row_whose_parent_is_not_read_stands_at_the_top_and_a_loop_of_parents_is_still_shown_once()
    {
        var orphan = RecordGridProvider.Walk(new[] { Row(7, 99, "Orphan"), Row(8, 7, "Child") }, "parentId");
        Assert.Equal(new[] { ("Orphan", 0), ("Child", 1) }, orphan.Select(w => ((string)w.Row["title"]!, w.Depth)).ToArray());

        var loop = RecordGridProvider.Walk(new[] { Row(1, 2, "X"), Row(2, 1, "Y"), Row(3, 3, "Self") }, "parentId");
        Assert.Equal(3, loop.Count);
        Assert.Equal(3, loop.Select(w => w.Row["id"]).Distinct().Count());
        Assert.Equal(0, loop[0].Depth);
    }

    [Fact]
    public void A_tree_names_its_parent_and_label_among_the_fields()
    {
        Assert.Empty(Grid("""{ "recordType": "risk-rbs", "fields": ["code", "title", "parentId"], "tree": { "parent": "parentId", "label": "title" } }"""));
        Assert.Empty(Grid("""{ "recordType": "risk-rbs", "fields": ["code", "title", "parentId"], "tree": { "parent": "parentId" } }"""));
        Assert.Contains(Grid("""{ "recordType": "risk-rbs", "fields": ["code", "title"], "tree": { "parent": "parentId" } }"""), e => e.Pointer == "/tree/parent");
        Assert.Contains(Grid("""{ "recordType": "risk-rbs", "fields": ["code", "title", "parentId"], "tree": "parentId" }"""), e => e.Pointer == "/tree/parent");
        Assert.Contains(Grid("""{ "recordType": "risk-rbs", "fields": ["code", "parentId"], "tree": { "parent": "parentId", "label": "title" } }"""), e => e.Pointer == "/tree/label");
    }
}
