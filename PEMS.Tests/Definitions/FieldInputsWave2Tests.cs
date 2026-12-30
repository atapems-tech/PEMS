using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2, batch B; P13, P15, P16): the optional inputs of a model's field that change what a write stores: <c>normalize</c>, <c>sanitize</c>, <c>codec</c>,
/// <c>clampInsteadOfRefuse</c> and <c>default: { next }</c>; and a save rule's <c>row</c> root and <c>on</c>. A field without them is written as before.
/// </summary>
public sealed class FieldInputsWave2Tests
{
    private const string Status = """
        { "fields": [
            { "slug": "name", "type": "text", "maxLength": 20, "normalize": ["trim", "emptyNull"], "title": { "fa": "نام", "en": "Name" } },
            { "slug": "key", "type": "text", "maxLength": 5, "normalize": ["trim", "upper", { "cut": 5 }], "title": { "fa": "کلید", "en": "Key" } },
            { "slug": "plain", "type": "text", "maxLength": 5, "title": { "fa": "ساده", "en": "Plain" } },
            { "slug": "content", "type": "text", "multiline": true, "sanitize": "rich-text", "title": { "fa": "متن", "en": "Content" } },
            { "slug": "definition", "type": "text", "multiline": true, "codec": "node-edge-lines", "title": { "fa": "تعریف", "en": "Definition" } },
            { "slug": "work-space", "type": "number", "title": { "fa": "فضا", "en": "Space" } },
            { "slug": "sort-order", "type": "number", "min": 0, "max": 999, "clampInsteadOfRefuse": true, "default": { "next": { "scope": ["work-space"] } }, "title": { "fa": "ترتیب", "en": "Order" } },
            { "slug": "weight", "type": "number", "min": 0, "max": 10, "title": { "fa": "وزن", "en": "Weight" } } ] }
        """;

    private static RecordModel Type() => ModelRecords.Parse("wq", "status", Status);

    private static IReadOnlyList<NormalizeStep> Steps(string json) => FieldNormalize.Parse(JsonNode.Parse(json))!;

    [Theory]
    [InlineData("""["trim"]""", "  a b  ", "a b")]
    [InlineData("""["upper"]""", "abC", "ABC")]
    [InlineData("""["lower"]""", "AbC", "abc")]
    [InlineData("""["collapse"]""", "  ISO   9001 \t 2015 ", "ISO 9001 2015")]
    [InlineData("""["trim", "emptyNull"]""", "   ", null)]
    [InlineData("""["trim", "emptyNull"]""", " x ", "x")]
    [InlineData("""[{ "cut": 3 }]""", "abcdef", "abc")]
    [InlineData("""[{ "cut": 3 }]""", "ab", "ab")]
    [InlineData("""["trim", "upper", { "cut": 2 }]""", "  abc ", "AB")]
    [InlineData("""[{ "cut": 2 }, "trim"]""", "  abc ", "")]
    [InlineData("""["trim"]""", null, null)]
    public void Each_step_runs_in_its_order(string steps, string? text, string? expected)
        => Assert.Equal(expected, FieldNormalize.Apply(Steps(steps), text));

    [Fact]
    public void A_posted_value_is_normalised_before_its_size_is_checked_and_a_field_without_the_input_is_unchanged()
    {
        var type = Type();
        Assert.Equal("ABCDE", RecordValues.Convert(type.Field("key")!, "  abcdefgh ", null));
        Assert.Null(RecordValues.Convert(type.Field("name")!, "   ", null));
        Assert.Equal("x", RecordValues.Convert(type.Field("name")!, " x ", null));
        // no normalize: the text is converted as before (the engine trims a posted text), and one that is too long is refused as before
        Assert.Equal("ab", RecordValues.Convert(type.Field("plain")!, " ab ", null));
        Assert.Equal("aBc", RecordValues.Convert(type.Field("plain")!, "aBc", null));
        Assert.Equal("NotConvertible", RecordValues.Convert(type.Field("plain")!, "abcdefgh", null)!.GetType().Name);
    }

    [Fact]
    public void A_number_outside_its_limits_is_stored_as_the_nearest_limit_only_when_the_field_clamps()
    {
        var type = Type();
        Assert.Equal(999m, Convert.ToDecimal(RecordValues.Convert(type.Field("sort-order")!, "5000", null)));
        Assert.Equal(0m, Convert.ToDecimal(RecordValues.Convert(type.Field("sort-order")!, "-4", null)));
        Assert.Equal(7m, Convert.ToDecimal(RecordValues.Convert(type.Field("sort-order")!, "7", null)));
        Assert.Equal("NotConvertible", RecordValues.Convert(type.Field("weight")!, "50", null)!.GetType().Name);
    }

    [Fact]
    public void The_next_order_number_is_read_under_a_lock_within_the_scope_values()
    {
        var type = Type();
        var (sql, parameters) = FieldNormalize.NextSql(type, type.Field("sort-order")!, new Dictionary<string, object?> { ["work-space"] = 4 });
        Assert.Equal("SELECT ISNULL(MAX([sort-order]), 0) + 1 FROM [wq].[status] WITH (UPDLOCK, HOLDLOCK) WHERE [work-space] = @p0;", sql);
        Assert.Equal(new object?[] { 4 }, parameters);
        var (noScope, none) = FieldNormalize.NextSql(type, type.Field("sort-order")!, new Dictionary<string, object?>());
        Assert.EndsWith("WHERE [work-space] IS NULL;", noScope);
        Assert.Empty(none);
        Assert.Contains(RecordWrites.Next, RecordWrites.CreateSteps(type, false));
        Assert.DoesNotContain(RecordWrites.Next, RecordWrites.CreateSteps(ModelRecords.Parse("wq", "p", """{ "fields": [ { "slug": "a", "type": "text", "title": { "fa": "ا", "en": "A" } } ] }"""), false));
    }

    [Fact]
    public void Sanitize_cleans_the_text_on_every_write()
    {
        var type = Type();
        var row = new Dictionary<string, object?> { ["content"] = "<p>ok</p><script>x()</script>", ["name"] = "<b>kept</b>" };
        FieldNormalize.Sanitize(new StripScripts(), type, row);
        Assert.Equal("<p>ok</p>", row["content"]);
        Assert.Equal("<b>kept</b>", row["name"]);
        Assert.Contains(RecordWrites.Html, RecordWrites.UpdateSteps(type));
    }

    private sealed class StripScripts : PEMS.Application.Interfaces.IRichTextSanitizerService
    {
        public string Sanitize(string? html) => System.Text.RegularExpressions.Regex.Replace(html ?? "", "<script>.*?</script>", "");
        public string ToPlainText(string? html) => html ?? "";
    }

    [Fact]
    public void The_input_checks_refuse_a_wrong_shape()
    {
        static List<DefinitionFieldError> Check(string field)
        {
            var f = JsonNode.Parse(field)!.AsObject();
            var errors = new List<DefinitionFieldError>();
            FieldNormalize.Validate(f, (string?)f["type"], "/fields/0", new JsonArray(f.DeepClone(), JsonNode.Parse("""{ "slug": "scope", "type": "number" }""")), errors);
            FieldCodecs.Validate(f, (string?)f["type"], "/fields/0", errors);
            return errors;
        }
        Assert.Empty(Check("""{ "slug": "a", "type": "text", "normalize": ["trim", { "cut": 10 }], "sanitize": "rich-text", "codec": "node-edge-lines" }"""));
        Assert.Empty(Check("""{ "slug": "a", "type": "number", "min": 0, "clampInsteadOfRefuse": true, "default": { "next": { "scope": ["scope"] } } }"""));
        Assert.Equal("/fields/0/normalize", Assert.Single(Check("""{ "slug": "a", "type": "text", "normalize": ["shout"] }""")).Pointer);
        Assert.Equal("/fields/0/normalize", Assert.Single(Check("""{ "slug": "a", "type": "number", "normalize": ["trim"] }""")).Pointer);
        Assert.Equal("/fields/0/sanitize", Assert.Single(Check("""{ "slug": "a", "type": "text", "sanitize": "html" }""")).Pointer);
        Assert.Equal("unknown-codec", Assert.Single(Check("""{ "slug": "a", "type": "text", "codec": "zip" }""")).Code);
        Assert.Equal("/fields/0/clampInsteadOfRefuse", Assert.Single(Check("""{ "slug": "a", "type": "number", "clampInsteadOfRefuse": true }""")).Pointer);
        Assert.Empty(Check("""{ "slug": "a", "type": "number", "min": 20, "max": 100, "default": 50, "defaultInsteadOfRefuse": true }"""));   // SCRUM-1385
        Assert.Equal("/fields/0/defaultInsteadOfRefuse", Assert.Single(Check("""{ "slug": "a", "type": "number", "min": 20, "defaultInsteadOfRefuse": true }""")).Pointer);
        Assert.Equal("/fields/0/default/next/scope", Assert.Single(Check("""{ "slug": "a", "type": "number", "default": { "next": { "scope": ["missing"] } } }""")).Pointer);
        Assert.Equal("/fields/0/default", Assert.Single(Check("""{ "slug": "a", "type": "text", "default": { "next": {} } }""")).Pointer);
    }

    // ---------- P15: the codec ----------

    private const string Lines = "NODE|start|Start|شروع|bi-play\n\n  node|end|End|پایان  \nEDGE|start|end|Go|برو|flow\nEDGE|end||Out|خروج|exit";

    [Fact]
    public void The_graph_codec_stores_json_and_gives_the_lines_back()
    {
        var codec = new NodeEdgeLinesCodec();
        var (stored, refusal) = codec.Encode(Lines);
        Assert.Null(refusal);
        var root = JsonNode.Parse(stored!)!.AsObject();
        Assert.Equal(2, root["Nodes"]!.AsArray().Count);
        Assert.Equal("bi-play", (string?)root["Nodes"]![0]!["IconCssClass"]);
        Assert.Null(root["Nodes"]![1]!["IconCssClass"]);
        Assert.Null(root["Edges"]![1]!["ToNodeId"]);
        Assert.Equal("NODE|start|Start|شروع|bi-play\nNODE|end|End|پایان|\nEDGE|start|end|Go|برو|flow\nEDGE|end||Out|خروج|exit", codec.Decode(stored));
        Assert.Equal("", codec.Decode(null));
        Assert.Equal("", codec.Decode("not json"));
    }

    [Fact]
    public void The_graph_codec_refuses_no_node_and_an_edge_to_a_missing_node()
    {
        var codec = new NodeEdgeLinesCodec();
        var none = codec.Encode("EDGE|a|b|x|y|k\nhello");
        Assert.Null(none.Stored);
        Assert.Contains("NODE", none.Refusal!.Texts["en"]);
        Assert.Contains("NODE", none.Refusal!.Texts["fa"]);
        var dangling = codec.Encode("NODE|a|A|ا\nEDGE|a|zz|x|y|k");
        Assert.Null(dangling.Stored);
        Assert.Contains("a -> zz", dangling.Refusal!.Texts["en"]);
    }

    [Theory]
    [InlineData("NODE|b|B")]
    [InlineData("EDGE|a|a|x|y")]
    [InlineData("NOTE|a|A|ا")]
    public void The_graph_codec_names_a_line_it_cannot_read_and_loses_none(string line)
    {
        var (stored, refusal) = new NodeEdgeLinesCodec().Encode("NODE|a|A|ا\n" + line);
        Assert.Null(stored);
        Assert.All(new[] { "en", "fa" }, language => Assert.Contains(line, refusal!.Texts[language]));
    }

    [Fact]
    public void A_field_with_a_codec_adds_the_codec_step_and_one_without_does_not()
    {
        Assert.Contains(RecordWrites.Codec, RecordWrites.CreateSteps(Type(), false));
        Assert.Contains(RecordWrites.Codec, RecordWrites.UpdateSteps(Type()));
        var plain = ModelRecords.Parse("wq", "p", """{ "fields": [ { "slug": "a", "type": "text", "codec": "zip", "title": { "fa": "ا", "en": "A" } } ] }""");
        Assert.Null(plain.Field("a")!.Codec);
        Assert.DoesNotContain(RecordWrites.Codec, RecordWrites.CreateSteps(plain, false));
    }

    // ---------- P13: rules over the stored row ----------

    [Fact]
    public void A_rule_reads_the_stored_row_and_may_be_for_one_kind_of_save()
    {
        var rules = RecordRules.Parse(JsonNode.Parse("""
            [ { "when": "row.category != null && values.category != row.category", "message": { "fa": "در حال استفاده", "en": "In use" }, "on": "update" },
              { "when": "values.name == 'x'", "message": { "fa": "نام", "en": "Name" }, "on": "create" } ]
            """))!;
        var none = new Dictionary<string, IReadOnlyDictionary<string, object?>>();
        var counts = new Dictionary<RecordRule, IReadOnlyDictionary<string, object?>>();
        var values = new Dictionary<string, object?> { ["category"] = "Done", ["name"] = "x" };
        // an update whose category changes breaks the first rule; the create rule is not asked
        Assert.Same(rules[0], RecordRules.Broken(rules, values, none, counts, DateTime.Today, null, new Dictionary<string, object?> { ["category"] = "ToDo" }));
        Assert.Null(RecordRules.Broken(rules, values, none, counts, DateTime.Today, null, new Dictionary<string, object?> { ["category"] = "Done" }));
        // a create has no stored row: only the create rule is asked
        Assert.Same(rules[1], RecordRules.Broken(rules, values, none, counts, DateTime.Today));
        var errors = new List<DefinitionFieldError>();
        RecordRules.Validate(JsonNode.Parse("""[ { "when": "row.a == 1", "message": { "fa": "ا", "en": "A" }, "on": "sometimes" } ]"""), Type(), errors);
        Assert.Equal("/rules/0/on", Assert.Single(errors).Pointer);
    }
}
