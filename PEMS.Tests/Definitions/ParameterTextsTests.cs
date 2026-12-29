using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1426: the names of choices and statuses in the rows of a source stand once, in the model or its flow, and a text an effect stores stands in both languages.</summary>
public sealed partial class ParameterTextsTests
{
    [GeneratedRegex(@"""texts"":\s*""(?<field>[^""]*)""|choices\[(?:'|\\u0027)(?<field>[^'\\]*)")]
    private static partial Regex Named();

    private static readonly RecordModel Order = ModelRecords.Parse("shop", "order", """
        { "fields": [
            { "slug": "kind", "type": "text", "maxLength": 20, "title": { "fa": "نوع", "en": "Kind" }, "choices": [ { "slug": "cold-work", "value": "Cold Work", "title": { "fa": "کار سرد", "en": "Cold work" } } ] },
            { "slug": "state", "type": "status", "title": { "fa": "وضعیت", "en": "State" } } ],
          "adopt": { "entity": "Order", "table": { "name": "Orders", "key": "OrderId" }, "columns": { "kind": "Kind", "state": { "column": "Status", "values": { "open": "IsOpen" } } } } }
        """);

    [Fact]
    public void A_choice_is_named_by_the_word_it_is_kept_as_and_a_status_by_its_slug()
    {
        Assert.Equal("کار سرد", (string?)ParameterSettings.TextsOf(Order, Order.Field("kind")!, null)!["Cold Work"]!["fa"]);
        const string Flow = """{ "statuses": [ { "slug": "open", "title": { "fa": "باز", "en": "Open" } }, { "slug": "old", "retired": true, "title": { "fa": "قدیمی", "en": "Old" } } ] }""";
        var states = ParameterSettings.TextsOf(Order, Order.Field("state")!, Flow)!;
        Assert.Equal(["open Open", "old Old", "IsOpen Open"], states.Select(s => $"{s.Key} {s.Value!["en"]}"));   // a row may still hold a retired one, a history the stored word
        Assert.Equal(["IsOpen", "old"], ParameterSettings.TextsOf(Order, Order.Field("state")!, Flow, stored: true)!.Select(s => (string?)s.Value!["fa"]));
        Assert.Null(ParameterSettings.TextsOf(Order, Order.Field("state")!, null));
    }

    [Fact]
    public void A_named_list_becomes_the_map_and_other_texts_stay()
    {
        var given = JsonNode.Parse("""{ "computed": [ { "name": "a", "texts": "shop.order.kind" }, { "name": "b", "texts": { "x": { "fa": "ب", "en": "B" } } }, { "name": "c", "texts": "shop.order.gone" } ] }""")!;
        var filled = ParameterSettings.WithTexts(given, f => f == "shop.order.kind" ? ParameterSettings.TextsOf(Order, Order.Field("kind")!, null) : null)["computed"]!.AsArray();
        Assert.Equal("Cold work", (string?)filled[0]!["texts"]!["Cold Work"]!["en"]);
        Assert.Equal("ب", (string?)filled[1]!["texts"]!["x"]!["fa"]);
        Assert.Null(filled[2]!["texts"]);
        Assert.Equal("shop.order.kind", (string?)given["computed"]![0]!["texts"]);   // the definition itself stays
    }

    private const string OrderFlow = """
        { "statuses": [ { "slug": "open", "title": { "fa": "باز", "en": "Open" } }, { "slug": "old", "retired": true }, { "slug": "shut", "title": { "fa": "بسته", "en": "Shut" } } ] }
        """;

    [Theory]
    [InlineData("""{ "of": "shop.order.state", "only": ["shut", "open"], "any": { "fa": "همه", "en": "All" } }""", ": All|shut: Shut|IsOpen: Open")]   // in the order asked
    [InlineData("""{ "of": "shop.order.state" }""", "IsOpen: Open|shut: Shut")]   // all of them but the retired one
    [InlineData("""{ "of": "shop.order.state", "only": ["IsOpen", "gone"] }""", "IsOpen: Open")]
    [InlineData("""{ "of": "shop.order.state", "only": ["shut"], "also": [ { "value": "late", "label": { "fa": "دیر", "en": "Late" } } ] }""", "shut: Shut|late: Late")]
    [InlineData("""{ "of": "shop.order.state", "by": "slug" }""", "open: Open|shut: Shut")]   // the slug is posted, for example the step of a flow it names
    public void The_options_of_a_filter_or_a_field_are_the_choices_of_a_field(string options, string expected)
    {
        var page = JsonNode.Parse($$"""{ "fields": [ { "name": "a", "options": {{options}} }, { "name": "b", "options": [ { "value": "x" } ] } ] }""")!;
        var fields = ParameterSettings.WithOptions(page, _ => ParameterSettings.ChoicesOf(Order, Order.Field("state")!, OrderFlow, live: true))["fields"]!;
        Assert.Equal(expected, string.Join('|', fields[0]!["options"]!.AsArray().Select(o => $"{o!["value"]}: {o["label"]!["en"]}")));
        Assert.Equal("x", (string?)fields[1]!["options"]![0]!["value"]);
    }

    [Fact]
    public void The_labels_of_a_column_and_the_options_of_a_form_may_name_a_field()
    {
        var column = ParameterSettings.WithTexts(JsonNode.Parse("""{ "key": "kind", "labels": "shop.order.kind" }""")!, _ => ParameterSettings.TextsOf(Order, Order.Field("kind")!, null));
        Assert.Equal("Cold work", (string?)column["labels"]!["Cold Work"]!["en"]);
        const string Form = """
            { "id": "a", "title": { "fa": "ا", "en": "A" }, "actionKey": "a",
              "fields": [ { "name": "state", "kind": "select", "label": { "fa": "وضعیت", "en": "State" }, "options": { "of": "shop.order.state", "only": ["open"] } } ] }
            """;
        Assert.Empty(new FormDefinitionPart().Validate(Form, new DefinitionLimits()));
        Assert.Contains(new FormDefinitionPart().References(Form), r => r.ToKey == "a");
    }

    [Fact]
    public void An_expression_asks_whether_a_value_is_one_of_the_choices()
    {
        var filled = ParameterSettings.WithTexts(JsonNode.Parse("""{ "when": "!(values.kind in choices['shop.order.kind'])", "none": "values.kind in choices['shop.order.gone']" }""")!,
            f => f == "shop.order.kind" ? ParameterSettings.TextsOf(Order, Order.Field("kind")!, null) : null);
        Assert.Equal(["!(values.kind in ['Cold Work'])", "values.kind in []"], filled.AsObject().Select(p => (string?)p.Value));
    }

    [Fact]
    public void A_rule_of_a_model_asks_whether_a_value_is_one_of_its_choices()
    {
        const string Model = """
            { "fields": [ { "slug": "kind", "type": "text", "maxLength": 20, "title": { "fa": "نوع", "en": "Kind" }, "choices": [ { "slug": "cold-work", "value": "Cold Work", "title": { "fa": "کار سرد", "en": "Cold work" } } ] },
                          { "slug": "note", "type": "text", "maxLength": 20, "title": { "fa": "یادداشت", "en": "Note" } } ],
              "rules": [ { "when": "not isEmpty(values.kind) and not (values.kind in choices['shop.order.kind'])", "field": "kind", "message": { "fa": "نوع نامعتبر است.", "en": "Invalid kind." } } ] }
            """;
        var rules = ModelRecords.Parse("shop", "order", (JsonObject)JsonNode.Parse(Model)!).Rules!;
        RecordRule? Broken(string? kind) => RecordRules.Broken(rules, new Dictionary<string, object?> { ["kind"] = kind }, new Dictionary<string, IReadOnlyDictionary<string, object?>>(),
            new Dictionary<RecordRule, IReadOnlyDictionary<string, object?>>(), new DateTime(2027, 1, 1));
        Assert.NotNull(Broken("Hot Work"));
        Assert.Null(Broken("Cold Work"));
        Assert.Null(Broken(null));
        Assert.Empty(new ModelDefinitionKind().Validate(Model, new DefinitionLimits()));
        Assert.Contains(new ModelDefinitionKind().Validate(Model.Replace("order.kind", "order.note"), new DefinitionLimits()), e => e.Pointer == "/rules/0/when");   // a field without choices
    }

    [Fact]
    public void Every_list_a_shipped_rule_names_is_one_of_its_own_model()
        => Assert.Empty(ShippedDefinitions.All("model").Where(d => (d.Envelope["payload"]!["rules"]?.ToJsonString() ?? "").Contains("choices["))
            .Where(d => ModelRecords.Parse(d.Key.Split('.')[0], d.Key.Split('.')[1], (JsonObject)JsonNode.Parse(d.PayloadJson)!).Rules!.Any(r => r.When.Contains("choices["))).Select(d => d.Key));

    [Fact]
    public void Every_list_a_shipped_source_or_action_names_has_texts_in_both_languages()
    {
        var asked = ShippedDefinitions.All("data-source").Concat(ShippedDefinitions.All("action"))
            .SelectMany(d => Named().Matches(d.PayloadJson).Select(m => (Place: $"{d.Kind} {d.Key}", Field: m.Groups["field"].Value))).ToList();
        Assert.NotEmpty(asked);
        Assert.Empty(asked.Where(a => ShippedSettings.TextsOf(a.Field) is not { Count: > 0 }).Select(a => $"{a.Place}: {a.Field}"));
    }

    /// <summary>SCRUM-1459: a new title of a status reaches every list, so no source or action writes the names of the statuses of a flow again: it names the field.</summary>
    [Fact]
    public void No_shipped_source_or_action_repeats_the_names_of_the_statuses_of_a_flow()
    {
        var fields = ShippedDefinitions.All("model").Select(d => ModelRecords.Parse(d.Key.Split('.')[0], d.Key.Split('.')[1], (JsonObject)JsonNode.Parse(d.PayloadJson)!))
            .SelectMany(t => t.Fields.Where(f => f.Type == "status" && ShippedDefinitions.Exists("workflow", t.FlowKey)).Select(f => (Field: $"{t.Key}.{f.Name}", Flow: t.FlowKey)))
            .Select(f => (f.Field, Slugs: ShippedDefinitions.Payload("workflow", f.Flow)["statuses"]!.AsArray().Select(s => (string)s!["slug"]!).ToHashSet()))
            .Where(f => f.Slugs.Count > 3).ToList();   // three names may be the same by chance
        static IEnumerable<HashSet<string>> Written(JsonNode? node) => node switch
        {
            JsonObject o => o.SelectMany(p => Written(p.Value)).Concat(o["texts"] is JsonObject texts ? [texts.Select(t => t.Key).ToHashSet()] : []),
            JsonArray a => a.SelectMany(Written),
            _ => [],
        };
        Assert.NotEmpty(fields);
        Assert.Empty(ShippedDefinitions.All("data-source").Concat(ShippedDefinitions.All("action"))
            .SelectMany(d => Written(d.Envelope["payload"]).SelectMany(w => fields.Where(f => f.Slugs.SetEquals(w)).Select(f => $"{d.Kind} {d.Key}: \"texts\": \"{f.Field}\"")).Take(1)));
    }

    [Theory]
    [InlineData("fa", "رد D-1")]
    [InlineData("en", "Rejected D-1")]
    public void An_effect_reads_its_texts_in_the_language_of_the_user(string culture, string expected)
    {
        var texts = EffectTexts.Of((JsonObject)JsonNode.Parse("""{ "subject": { "fa": "رد {{number}}", "en": "Rejected {{number}}" } }""")!, culture);
        Assert.Equal(expected, ExpressionCompiler.Compile("fillTokens(step.texts.subject, 'number', record['document-no'])", ["step", "record"]).Evaluate(new ExpressionContext(new Dictionary<string, object?>
        {
            ["step"] = new Dictionary<string, object?> { ["texts"] = texts }, ["record"] = new Dictionary<string, object?> { ["document-no"] = "D-1" },
        }, new DateTime(2027, 1, 1))));
        Assert.Empty(EffectTexts.Of(null, culture));
    }

    [Theory]
    [InlineData("fa", "کار سرد")]
    [InlineData("en", "Cold work")]
    public void An_effect_reads_the_title_of_a_choice_from_the_model(string culture, string expected)
    {
        var filled = (JsonObject)ParameterSettings.WithTexts(JsonNode.Parse("""{ "kind": { "texts": "shop.order.kind" }, "gone": { "texts": "shop.order.gone" } }""")!,
            f => f == "shop.order.kind" ? new JsonObject { ["Cold Work"] = new JsonObject { ["fa"] = "کار سرد", ["en"] = "Cold work" } } : null);
        var step = new Dictionary<string, object?> { ["texts"] = EffectTexts.Of(filled, culture) };
        object? Read(string expression, string kind) => ExpressionCompiler.Compile(expression, ["step", "record"]).Evaluate(new ExpressionContext(new Dictionary<string, object?>
        {
            ["step"] = step, ["record"] = new Dictionary<string, object?> { ["kind"] = kind },
        }, new DateTime(2027, 1, 1)));
        Assert.Equal(expected, Read("step.texts.kind[record.kind]", "Cold Work"));
        Assert.Equal("Else", Read("coalesce(step.texts.kind[record.kind], step.texts.gone[record.kind], 'Else')", "Other"));
    }

    [Fact]
    public void An_expression_reads_the_texts_that_stand_beside_it()   // SCRUM-1499
    {
        var given = JsonNode.Parse("""
            { "texts": { "why": { "fa": "درخواست {{number}}", "en": "Ali's request {{number}}" }, "spare": { "fa": "دیگر", "en": "Other" } },
              "legs": [ { "reason": "fillTokens(step.texts.why, 'number', row.number)" },
                { "texts": { "why": { "fa": "نزدیک", "en": "Near" } }, "reason": "step.texts.why" } ] }
            """)!;
        var filled = ParameterSettings.WithOwnTexts(given, "en")!;
        Assert.Equal("""fillTokens('Ali\'s request {{number}}', 'number', row.number)""", (string?)filled["legs"]![0]!["reason"]);
        Assert.Equal("""{"reason":"'Near'"}""", filled["legs"]![1]!.ToJsonString(PEMS.UI.Abstractions.PemsJson.Options));
        Assert.Equal(["spare"], filled["texts"]!.AsObject().Select(t => t.Key));   // one that nothing reads is told by the check of the handler
        Assert.Equal("fillTokens('درخواست {{number}}', 'number', row.number)", (string?)ParameterSettings.WithOwnTexts(given, "fa-IR")!["legs"]![0]!["reason"]);
        Assert.Same(filled, ParameterSettings.WithOwnTexts(filled, "en"));
    }

    [Theory]
    [InlineData("""{ "note": { "fa": "یادداشت", "en": "Note" } }""", 0)]
    [InlineData("""{ "kind": { "texts": "shop.order.kind" } }""", 0)]
    [InlineData("""{ "kind": { "texts": "kind" } }""", 1)]
    [InlineData("""{ "note": { "en": "Note" } }""", 1)]
    [InlineData("""{ }""", 1)]
    [InlineData("\"note\"", 1)]
    public void The_texts_of_an_effect_are_in_both_languages(string texts, int errors)
    {
        var found = new List<DefinitionFieldError>();
        EffectTexts.Check(new JsonObject { ["kind"] = "create-record", ["texts"] = JsonNode.Parse(texts) }, "/effects/0", found);
        Assert.Equal(errors, found.Count);
    }
}
