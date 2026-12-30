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
    public void A_list_of_the_piece_goes_on_with_more()
        => Gives("""{ "a": { "fields": [ "a", "b", "z" ], "save": { "steps": [ 1, 2 ] }, "more": { "en": "More" }, "key": "k", "sort": [ "a" ] } }""", """
            { "shared": { "rows": { "fields": [ "a" ], "save": { "steps": [ 1 ] }, "more": { "en": "More" } }, "z": "z" },
              "a": { "use": "rows", "key": "k", "more": { "fields": [ "b", { "use": "z" } ], "save": { "steps": [ 2 ] }, "sort": [ "a" ] } } }
            """);

    [Fact]
    public void A_list_goes_into_the_list_and_words_are_filled()
        => Gives("""{ "a": [ 0, { "n": "/d/letter-rows" }, { "n": 7 }, 9 ] }""",
            """{ "shared": { "two": [ { "n": "/d/{key}-rows" }, { "n": "{count}" } ] }, "a": [ 0, { "use": "two", "with": { "key": "letter", "count": 7 } }, 9 ] }""");

    [Fact]
    public void A_named_expression_uses_names_before_and_after_it_as_a_stored_definition_sorts_them()
    {
        Gives("""{ "a": { "v": "((1 + 2) * 2) > (1 + 2)" } }""",
            """{ "a": { "let": { "b": "let.c * 2", "c": "1 + 2" }, "v": "let.b > let.c" } }""");
    }

    [Fact]
    public void The_pieces_of_a_container_are_not_told_as_unread()
        => Assert.Empty(DefinitionSections.Unread("model", O("""{ "shared": { "code": [ { "slug": "code" } ] }, "model": { "slug": "x" }, "fields": [ { "use": "code" } ] }""")));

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
    [InlineData("""{ "x": { "let": { "d": "let.d" }, "v": [ "let.d" ] } }""", "/x/v/0")]   // a name that means itself
    [InlineData("""{ "x": { "let": { "use": "none" }, "v": "let.none" } }""", "/x/v")]   // a let is no piece
    [InlineData("""{ "shared": { "a": { "b": "text" } }, "x": { "use": "a", "more": { "b": [ 1 ] } } }""", "/x/more/b")]
    public void What_cannot_be_written_out_is_told_at_its_place(string payload, string at)
    {
        var problems = new List<DefinitionFieldError>();
        SharedPieces.Whole(O(payload), problems);
        Assert.Equal(at, Assert.Single(problems).Pointer);
    }

    [Fact]
    public void A_piece_of_a_module_stands_in_every_container_that_names_it()
    {
        var module = O("""{ "module": {}, "shared": { "side": [ { "href": "/p/{page}" } ], "deep": { "in": { "use": "pieces-of-test.side", "with": { "page": "b" } } } } }""");
        var pieces = new ModulePieces();
        pieces.Add("pieces-of-test", module);
        var problems = new List<DefinitionFieldError>();
        var whole = SharedPieces.Whole(O("""{ "a": [ { "use": "pieces-of-test.side", "with": { "page": "a" } } ], "b": { "use": "pieces-of-test.deep" } }"""), problems, pieces);
        Assert.Empty(problems);
        Assert.True(JsonNode.DeepEquals(O("""{ "a": [ { "href": "/p/a" } ], "b": { "in": [ { "href": "/p/b" } ] } }"""), whole), whole.ToJsonString());

        SharedPieces.Whole(O("""{ "a": { "use": "pieces-of-test.other" } }"""), problems, pieces);
        Assert.Equal("/a/use", Assert.Single(problems).Pointer);
    }

    [Fact]
    public void A_stored_model_is_served_with_the_pieces_of_its_stored_module()
    {
        static StoredContainer Row(string kind, string key, string payload) => new(kind, key, "core", 1, payload, null);
        string Served(string label) => DefinitionSectionIndex.Build([
            Row("model", "pieces-of-row.x", """{ "model": {}, "sources": { "one": { "payload": { "kind": "grid", "columns": { "use": "pieces-of-row.columns" } } } } }"""),
            Row("module", "pieces-of-row", $$"""{ "module": {}, "shared": { "columns": [ { "field": "{{label}}" } ] } }""")]).Find("data-source", "one")!.Definition.ContentHash;
        Assert.NotEqual(Served("a"), Served("b"));   // another piece is another content, so what is remembered by content is read again
    }

    [Fact]
    public void The_head_of_a_stored_model_has_its_pieces_filled_in()
    {
        var head = O(DefinitionSections.HeadOf("model", "pieces.flat", """
            { "model": { "module": "pieces", "slug": "flat" }, "shared": { "who": { "everyone": [ "read" ], "gates": { "create": { "permission": "Shop.Edit" } } } },
              "fields": [ { "slug": "name", "type": "text" } ], "access": { "use": "who" } }
            """)!);
        Assert.Equal("Shop.Edit", (string?)head["gates"]?["create"]?["permission"]);   // the check of a flow asks the model for its gates
    }

    private const string ModuleWithAccess = """
        { "module": { "slug": "access-of-test" }, "contents": { "models": [ "access-of-test.a", "access-of-test.b" ] },
          "access": { "view": { "models": [ "access-of-test.a" ], "permissions": { "read": "Shop.View" }, "derived": "read" } } }
        """;

    private static JsonObject ModelOf(string slug, string? access = null)
    {
        var payload = O($$"""{ "model": { "module": "access-of-test", "slug": "{{slug}}" }, "fields": [ { "slug": "name" } ] }""");
        if (access is not null) payload["access"] = O(access);
        return payload;
    }

    private static ModulePieces AccessPieces()
    {
        var pieces = new ModulePieces();
        pieces.Add("access-of-test", O(ModuleWithAccess));
        return pieces;
    }

    [Fact]
    public void A_model_without_an_access_has_the_one_its_module_gives_it()
    {
        JsonObject Whole(JsonObject payload) => SharedPieces.Whole(payload, [], AccessPieces());
        Assert.True(JsonNode.DeepEquals(O("""{ "permissions": { "read": "Shop.View" }, "derived": "read" }"""), Whole(ModelOf("a"))["access"]));
        Assert.Null(Whole(ModelOf("b"))["access"]);   // no group names it: nothing is opened
        Assert.Empty(Whole(ModelOf("a", "{}"))["access"]!.AsObject());   // an empty access is an access of its own
        Assert.Equal("none", (string?)Whole(ModelOf("a", """{ "derived": "none" }"""))["access"]!["derived"]);
    }

    [Fact]
    public void An_access_a_customer_took_away_stays_away_when_the_module_gives_one()
    {
        JsonObject Whole(JsonObject payload) => SharedPieces.Whole(payload, [], AccessPieces());
        JsonObject Titled(string? access)
        {
            var model = ModelOf("a", access);
            model["model"]!["titleField"] = "name";
            return model;
        }
        JsonObject Upgraded(JsonObject before, JsonObject mine) => O(DefinitionMembers.Upgrade("model", "access-of-test.a", before, mine, ModelOf("a")).PayloadJson);
        var before = ModelOf("a", """{ "derived": "read" }""");
        Assert.Empty(Whole(Upgraded(before, Titled(null)))["access"]!.AsObject());
        Assert.Equal("read", (string?)Whole(Upgraded(before, Titled("""{ "derived": "read" }""")))["access"]!["derived"]);
        // the customer changed something else after the module began to give the access: it still does
        Assert.False(Upgraded(ModelOf("a"), Titled(null)).ContainsKey("access"));
    }

    /// <summary>SCRUM-1541: a new part of the product used a new piece the customized model did not get, so the whole update was left out.</summary>
    [Fact]
    public void A_product_update_of_a_customized_model_brings_its_shared_pieces_one_by_one()
    {
        JsonObject Model(string titleField, string gone, string shared)
        {
            var model = ModelOf("a");
            (model["model"]!["titleField"], model["shared"]) = (titleField, O(shared));
            if (gone.Length > 0) model["model"]![gone] = true;
            return model;
        }
        var before = Model("code", "softDelete", """{ "same": { "v": 1 }, "mine": { "v": 1 }, "dropped": { "v": 1 } }""");
        var customer = Model("name", "softDelete", """{ "same": { "v": 1 }, "mine": { "v": 7 }, "dropped": { "v": 1 }, "own": { "v": 9 } }""");
        var now = Model("code", "", """{ "same": { "v": 2 }, "mine": { "v": 2 }, "new": { "v": 2 } }""");
        var merged = O(DefinitionMembers.Upgrade("model", "access-of-test.a", before, customer, now).PayloadJson);
        Assert.True(JsonNode.DeepEquals(O("""{ "same": { "v": 2 }, "mine": { "v": 7 }, "new": { "v": 2 }, "dropped": { "v": 1 }, "own": { "v": 9 } }"""), merged["shared"]), merged.ToJsonString());
        Assert.Equal("name", (string?)merged["model"]!["titleField"]);
    }

    [Fact]
    public void An_edit_leaves_the_access_to_the_module_until_it_changes_it()
    {
        AccessPieces().Ship();
        var payload = ModelOf("a");
        Assert.Null(DefinitionSections.Edit("model", "access-of-test.a", payload, "model", "access-of-test.a", flat => { flat["titleField"] = "name"; return null; }));
        Assert.False(payload.ContainsKey("access"));
        Assert.Null(DefinitionSections.Edit("model", "access-of-test.a", payload, "model", "access-of-test.a", flat => { flat["derived"] = "none"; return null; }));
        Assert.True(JsonNode.DeepEquals(O("""{ "permissions": { "read": "Shop.View" }, "derived": "none" }"""), payload["access"]), payload.ToJsonString());
    }

    [Theory]
    [InlineData("""{ "view": { "models": [ "other.a" ], "derived": "read" } }""", "/access/view/models")]
    [InlineData("""{ "view": { "models": [ "access-of-test.a" ] } }""", "/access/view")]
    [InlineData("""{ "x": { "models": [ "access-of-test.a" ], "derived": "read" }, "y": { "models": [ "access-of-test.a" ], "derived": "none" } }""", "/access/y/models")]
    public void A_module_gives_an_access_once_and_to_its_own_models_only(string access, string at)
    {
        var module = O(ModuleWithAccess);
        module["access"] = O(access);
        Assert.Equal(at, Assert.Single(DefinitionSections.Expand("module", "access-of-test", module).Problems).Pointer);
        Assert.Empty(DefinitionSections.Unread("module", module));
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
