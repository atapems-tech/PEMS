using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1420: a choice keeps the word of an old table (<c>value</c>), a text field may offer choices, and every page and form takes them from the model (<c>m.x.f.options</c>). Synthetic data only.</summary>
public sealed class FieldChoicesTests
{
    private const string Item = """
        { "workflow": "item", "fields": [
            { "slug": "kind", "type": "choice", "title": { "fa": "نوع", "en": "Kind" }, "choices": [
                { "slug": "finished-good", "value": "FinishedGood", "title": { "fa": "محصول", "en": "Finished good" } }, { "slug": "raw", "title": { "fa": "خام", "en": "Raw" } } ] },
            { "slug": "origin", "type": "text", "maxLength": 30, "title": { "fa": "مبدأ", "en": "Origin" }, "choices": [ { "slug": "own", "value": "Own", "title": { "fa": "خودی", "en": "Own" } } ] },
            { "slug": "state", "type": "status", "title": { "fa": "وضعیت", "en": "State" } },
            { "slug": "note", "type": "text", "title": { "fa": "یادداشت", "en": "Note" } } ] }
        """;

    private const string Flow = """
        { "statuses": [ { "slug": "open", "initial": true, "title": { "fa": "باز", "en": "Open" } }, { "slug": "old", "retired": true, "title": { "fa": "قدیمی", "en": "Old" } },
                        { "slug": "closed", "final": true, "title": { "fa": "بسته", "en": "Closed" } } ],
          "transitions": [ { "slug": "close", "from": "open", "to": "closed", "title": { "fa": "بستن", "en": "Close" } } ] }
        """;

    private static readonly RecordType Type = ModelRecords.Parse("shop", "item", Item);

    private static IReadOnlyList<DefinitionFieldError> Check(string payload) => new ModelDefinitionKind().Validate(payload, new DefinitionLimits());

    private static async Task<List<(string Value, string En)>?> OptionsAsync(string field)
    {
        var store = new DerivedModelStore(new StubDefinitionStore(new PublishedDefinition("model", "shop.item", "core", 1, Item, "h", """{ "fa": "قلم", "en": "Item" }"""), new PublishedDefinition("workflow", "shop.item", "core", 1, Flow, "f")));
        return await store.GetPublishedAsync("data-source", $"shop.item.{field}.options") is { } found
            ? JsonNode.Parse(found.PayloadJson)!["items"]!.AsArray().Select(o => ((string)o!["value"]!, (string)o["label"]!["en"]!)).ToList() : null;
    }

    [Fact]
    public void A_choice_field_holds_the_word_of_its_choice_and_no_other()
    {
        Assert.DoesNotContain(Check(Item), e => e.Pointer.Contains("choices", StringComparison.Ordinal));
        var kind = Type.Field("kind")!;
        Assert.Equal("FinishedGood", RecordValues.Convert(kind, "FinishedGood", null));
        Assert.Equal("raw", RecordValues.Convert(kind, "raw", null));
        Assert.IsType<EntityJson.NotConvertible>(RecordValues.Convert(kind, "finished-good", null));
        Assert.Equal("Bought", RecordValues.Convert(Type.Field("origin")!, "Bought", null));   // the choices of a text field are offered, not enforced
        var text = TranslatableText.Of(("en", "{kind} / {origin}"));
        Assert.Equal("Finished good / Own", RefusalTexts.Fill(text, new Dictionary<string, object?> { ["values"] = new Dictionary<string, object?> { ["kind"] = "FinishedGood", ["origin"] = "Own" } }, "values", type: Type).Texts["en"]);
    }

    [Fact]
    public async Task The_choices_of_a_field_are_one_source_for_forms_and_filters()
    {
        Assert.Equal([("FinishedGood", "Finished good"), ("raw", "Raw")], await OptionsAsync("kind"));
        Assert.Equal([("Own", "Own")], await OptionsAsync("origin"));
        Assert.Equal([("open", "Open"), ("closed", "Closed")], await OptionsAsync("state"));   // the live statuses of its flow
        Assert.Null(await OptionsAsync("note"));
        Assert.Null(await OptionsAsync("gone"));
    }

    [Theory]
    [InlineData("\"value\": \"FinishedGood\"", "\"value\": \"raw\"", "/fields/0/choices/1/value")]      // two choices hold one word
    [InlineData("\"value\": \"FinishedGood\"", "\"value\": 5", "/fields/0/choices/0/value")]
    [InlineData("\"slug\": \"origin\", \"type\": \"text\", \"maxLength\": 30", "\"slug\": \"origin\", \"type\": \"bool\"", "/fields/1/choices")]
    [InlineData("\"slug\": \"origin\", \"type\": \"text\", \"maxLength\": 30", "\"slug\": \"origin\", \"type\": \"number\"", "/fields/1/choices/0/value")]   // SCRUM-1425: a choice of a number is a number
    public void Wrong_choices_are_refused_at_their_place(string from, string to, string pointer)
        => Assert.Contains(Check(Item.Replace(from, to, StringComparison.Ordinal)), e => e.Pointer == pointer);

    // SCRUM-1425: levels of a number, a formula that writes the title of a choice, and a value list an administrator edits
    private const string Lesson = """
        { "fields": [
            { "slug": "share", "type": "decimal", "precision": 9, "scale": 2, "title": { "fa": "سهم", "en": "Share" }, "choices": [
                { "slug": "sure", "value": "1", "title": { "fa": "قطعی", "en": "Sure" } }, { "slug": "likely", "value": "0.8", "title": { "fa": "محتمل", "en": "Likely" } } ] },
            { "slug": "source-kind", "type": "text", "maxLength": 30, "title": { "fa": "منبع", "en": "Source" }, "choices": [ { "slug": "own", "value": "Own", "title": { "fa": "خودی", "en": "Own" } } ] },
            { "slug": "share-fa", "type": "text", "maxLength": 60, "title": { "fa": "سهم (فارسی)", "en": "Share (Persian)" }, "formula": "choices.share.fa" },
            { "slug": "source-fa", "type": "text", "maxLength": 60, "title": { "fa": "منبع (فارسی)", "en": "Source (Persian)" }, "formula": "choices['source-kind'].fa" },
            { "slug": "state", "type": "choice", "list": "shop-state", "title": { "fa": "وضعیت", "en": "State" } } ] }
        """;

    [Theory]
    [InlineData("0.80", "Own", "محتمل", "خودی")]   // a decimal is compared as a number
    [InlineData("0.5", "Bought", null, null)]      // no choice of the field: no title
    [InlineData(null, null, null, null)]
    public void A_formula_reads_the_title_of_the_choice_a_field_holds(string? share, string? source, string? shareFa, string? sourceFa)
    {
        Assert.Empty(Check(Lesson));
        var type = ModelRecords.Parse("shop", "lesson", Lesson);
        var row = new Dictionary<string, object?>(StringComparer.Ordinal) { ["share"] = RecordValues.Convert(type.Field("share")!, share, null), ["source-kind"] = source };
        Assert.Null(RecordComputed.Apply(type, row, "u", new DateTime(2026, 12, 26)));
        Assert.Equal((shareFa, sourceFa), ((string?)row["share-fa"], (string?)row["source-fa"]));
    }

    [Fact]
    public void A_choice_field_takes_its_choices_from_a_value_list_or_from_itself()
    {
        Assert.Equal("shop-state", ModelRecords.Parse("shop", "lesson", Lesson).Field("state")!.List);
        Assert.Contains(new ModelDefinitionKind().References(Lesson), r => r.ToKind == "reference-data" && r.ToKey == "shop-state");
        Assert.Contains(Check(Lesson.Replace("\"type\": \"choice\", \"list\"", "\"type\": \"text\", \"list\"", StringComparison.Ordinal)), e => e.Pointer == "/fields/4/list");
        Assert.Contains(Check(Lesson.Replace("\"list\": \"shop-state\"", "\"list\": \"shop-state\", \"choices\": [ { \"slug\": \"a\", \"title\": { \"fa\": \"ا\", \"en\": \"A\" } } ]", StringComparison.Ordinal)), e => e.Pointer == "/fields/4/list");
    }
}
