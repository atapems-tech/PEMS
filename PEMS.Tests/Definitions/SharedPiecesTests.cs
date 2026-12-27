using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>The rules of the pieces a container shares; tools/unify/test_shared_pieces.py asks the tool the same.</summary>
public class SharedPiecesTests
{
    private static JsonObject O(string json) => JsonNode.Parse(json)!.AsObject();

    private static void Gives(string expected, string payload)
    {
        var problems = new List<DefinitionFieldError>();
        var whole = SharedPieces.Whole(O(payload), problems);
        Assert.Empty(problems);
        Assert.True(JsonNode.DeepEquals(O(expected), whole), whole.ToJsonString());
    }

    [Fact]
    public void A_piece_stands_where_it_is_used_with_what_differs()
        => Gives("""{ "a": { "x": 1, "in": { "p": 1, "q": 3 } }, "b": { "in": { "p": 1, "q": 2 } } }""",
            """{ "shared": { "one": { "x": 1, "in": { "p": 1, "q": 2 } } }, "a": { "use": "one", "in": { "q": 3 } }, "b": { "use": "one", "x": null } }""");

    [Fact]
    public void A_list_goes_into_the_list_and_words_are_filled()
        => Gives("""{ "a": [ 0, { "n": "/d/letter-rows" }, { "n": 7 }, 9 ] }""",
            """{ "shared": { "two": [ { "n": "/d/{key}-rows" }, { "n": "{count}" } ] }, "a": [ 0, { "use": "two", "with": { "key": "letter", "count": 7 } }, 9 ] }""");

    [Fact]
    public void Each_stands_once_per_entry()
        => Gives("""{ "a": [ { "id": "x", "title": { "en": "X", "fa": "ایکس" } }, { "id": "y", "title": null } ] }""",
            """{ "a": [ { "each": [ { "id": "x", "title": { "en": "X", "fa": "ایکس" } }, { "id": "y", "title": null } ], "part": { "id": "{id}", "title": "{title}" } } ] }""");

    [Fact]
    public void Let_names_an_expression_and_a_later_name_uses_an_earlier_one()
        => Gives("""{ "a": { "when": "((due) < today()) && ok", "in": [ { "show": "(due)" } ] } }""",
            """{ "a": { "let": { "d": "due", "late": "let.d < today()" }, "when": "let.late && ok", "in": [ { "show": "let.d" } ] } }""");

    [Theory]
    [InlineData("""{ "shared": { "a": { "b": { "use": "a" } } }, "x": { "use": "a" } }""", "/x/b/use")]
    [InlineData("""{ "x": { "use": "none" } }""", "/x/use")]
    [InlineData("""{ "x": { "let": { "d": 3 } } }""", "/x/let/d")]
    public void What_cannot_be_written_out_is_told_at_its_place(string payload, string at)
    {
        var problems = new List<DefinitionFieldError>();
        SharedPieces.Whole(O(payload), problems);
        Assert.Equal(at, Assert.Single(problems).Pointer);
    }

    [Fact]
    public void A_container_without_shared_words_is_left_as_it_is()
    {
        var payload = O("""{ "a": { "each": { "model": "m.x" }, "part": "one" } }""");
        Assert.Same(payload, SharedPieces.Whole(payload, []));
    }

    [Fact]
    public void A_model_that_shares_a_piece_gives_the_same_definitions()
    {
        const string Columns = """[ { "field": "a", "title": { "en": "A", "fa": "آ" } } ]""";
        var written = O($$"""{ "sources": { "one": { "payload": { "kind": "grid", "columns": {{Columns}} } }, "two": { "payload": { "kind": "grid", "columns": {{Columns}} } } } }""");
        var shared = O($$"""{ "shared": { "columns": {{Columns}} }, "sources": { "one": { "payload": { "kind": "grid", "columns": { "use": "columns" } } }, "two": { "payload": { "kind": "grid", "columns": { "use": "columns" } } } } }""");
        var (before, after) = (DefinitionSections.Expand("model", "m.x", written), DefinitionSections.Expand("model", "m.x", shared));
        Assert.Empty(after.Problems);
        Assert.Equal(before.Definitions.Select(d => (d.Key, d.PayloadJson)), after.Definitions.Select(d => (d.Key, d.PayloadJson)));
    }
}
