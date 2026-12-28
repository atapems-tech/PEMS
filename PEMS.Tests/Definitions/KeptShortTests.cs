using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>An edit of a definition that is written short keeps it short: only what the edit changes is written out (<see cref="KeptShort"/>).</summary>
public sealed class KeptShortTests
{
    private const string Written = """
        { "shared": { "yes-no": [ { "value": "y" }, { "value": "n" } ], "gate": { "roles": ["Desk"] } },
          "fields": [
            { "slug": "closed", "choices": { "use": "yes-no" }, "title": "Closed" },
            { "slug": "late", "let": { "due": "days(end)", "old": "let.due > 9" }, "formula": "let.due > 3", "visible": "let.old", "title": "Late" } ],
          "extra": { "use": "gate" } }
        """;

    private static readonly JsonObject Stored = JsonNode.Parse(Written)!.AsObject();

    private static JsonObject Full()
    {
        var problems = new List<DefinitionFieldError>();
        var whole = SharedPieces.Whole(Stored, problems).DeepClone().AsObject();
        Assert.Empty(problems);
        return whole;
    }

    private static JsonNode? Kept(string section, Action<JsonNode> edit)
    {
        var after = Full()[section]!.DeepClone();
        edit(after);
        return KeptShort.Of(Stored[section], Full()[section], after);
    }

    private static void Same(string expected, JsonNode? actual)
        => Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), actual), actual?.ToJsonString());

    [Fact]
    public void What_is_saved_as_it_is_stays_as_it_was_written()
    {
        Assert.True(JsonNode.DeepEquals(Stored["fields"], Kept("fields", _ => { })));
        Assert.True(JsonNode.DeepEquals(Stored["extra"], Kept("extra", _ => { })));
    }

    [Fact]
    public void A_name_another_name_uses_stays_in_whatever_order_they_are_stored()
    {
        var field = JsonNode.Parse("""{ "let": { "a": "let.b", "b": "x", "c": "let.a", "old": "y" }, "formula": "let.c" }""")!.AsObject();
        SharedPieces.DropUnusedNames(field, JsonNode.Parse("""{ "let": { "old": "y" }, "formula": "let.old" }""")!.AsObject());
        Same("""{ "let": { "a": "let.b", "b": "x", "c": "let.a" }, "formula": "let.c" }""", field);
    }

    [Fact]
    public void One_changed_property_leaves_the_others_and_the_other_lines_short()
    {
        var kept = Kept("fields", f => { f[0]!["title"] = "Shut"; f.AsArray().Add(new JsonObject { ["slug"] = "note" }); })!;
        Same("""{ "slug": "closed", "choices": { "use": "yes-no" }, "title": "Shut" }""", kept[0]);
        Assert.True(JsonNode.DeepEquals(Stored["fields"]![1], kept[1]));
        Same("""{ "slug": "note" }""", kept[2]);
    }

    [Fact]
    public void A_changed_expression_is_written_out_and_a_name_nobody_uses_any_more_goes()
    {
        var kept = Kept("fields", f => { f[1]!["visible"] = "true"; f.AsArray().RemoveAt(0); })!;
        Same("""{ "slug": "late", "let": { "due": "days(end)" }, "formula": "let.due > 3", "visible": "true", "title": "Late" }""", kept[0]);
    }

    [Fact]
    public void A_name_that_only_a_piece_reads_stays_when_something_beside_it_changes()
    {
        const string written = """
            { "shared": { "trend": "row.{of} < let.steady", "asked": { "let": { "one": "count == 1" }, "message": "No" } },
              "field": { "let": { "steady": "9" }, "title": "A", "a": { "use": "trend", "with": { "of": "a" } } },
              "rule": { "use": "asked", "when": "let.one" } }
            """;
        var stored = JsonNode.Parse(written)!.AsObject();
        Assert.Null(SharedPieces.Edit(stored, shown => { shown["field"]!["title"] = "B"; shown["shared"]!["asked"]!["message"] = "Never"; return null; }));
        var problems = new List<DefinitionFieldError>();
        var whole = SharedPieces.Whole(stored, problems);
        Assert.Empty(problems);
        Same("""{ "title": "B", "a": "row.a < (9)" }""", whole["field"]);
        Same("""{ "message": "Never", "when": "(count == 1)" }""", whole["rule"]);
        Same("""{ "let": { "one": "count == 1" }, "message": "Never" }""", stored["shared"]!["asked"]);
    }

    [Fact]
    public void A_changed_piece_is_written_out_where_it_stands()
    {
        Same("""{ "roles": ["Desk", "Admin"] }""", Kept("extra", e => e["roles"]!.AsArray().Add("Admin")));
        Same("""[ { "value": "y" } ]""", Kept("fields", f => f[0]!["choices"]!.AsArray().RemoveAt(1))![0]!["choices"]);
    }
}
