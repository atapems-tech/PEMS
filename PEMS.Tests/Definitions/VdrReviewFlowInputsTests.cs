using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2d, vdr.item): the three engine inputs the review flow needs, on synthetic names: <c>posted</c> as a root of an effect's expressions, <c>first</c> on update-records,
/// <c>lookups</c> on create-record. Pure shape and SQL parts.
/// </summary>
public sealed class VdrReviewFlowInputsTests
{
    private static JsonObject J(string json) => JsonNode.Parse(json)!.AsObject();

    private const string Flow = """
        { "slug": "review", "model": "item",
          "statuses": [ { "slug": "open", "title": { "en": "Open", "fa": "باز" }, "initial": true }, { "slug": "done", "title": { "en": "Done", "fa": "انجام" }, "final": true } ],
          "transitions": [ { "slug": "finish", "title": { "en": "Finish", "fa": "پایان" }, "from": [ "open" ], "to": "done",
            "effects": [
              { "kind": "update-records", "model": "plan.line", "match": { "item": "id" }, "first": { "order": "revision", "desc": true }, "set": { "note": "posted.note" } },
              { "kind": "create-record", "model": "plan.letter", "field": "item", "lookups": [ { "name": "partyName", "field": "party", "label": "Name" } ],
                "values": { "subject": "isEmpty(posted.number) ? record.partyName : posted.number" } } ] } ] }
        """;

    [Fact]
    public void An_effect_may_read_the_posted_values_take_the_first_row_and_name_lookups()
    {
        Assert.Empty(SlugWorkflowShape.Validate(J(Flow)));
    }

    [Fact]
    public void A_first_that_is_not_an_order_and_lookups_that_are_not_names_are_refused()
    {
        Assert.Contains("/transitions/0/effects/0/first", SlugWorkflowShape.Validate(J(Flow.Replace("\"order\": \"revision\"", "\"order\": \"Not A Slug\""))).Select(e => e.Pointer));
        Assert.Contains("/transitions/0/effects/0/first", SlugWorkflowShape.Validate(J(Flow.Replace("\"desc\": true", "\"desc\": \"yes\""))).Select(e => e.Pointer));
        Assert.Contains("/transitions/0/effects/1/lookups", SlugWorkflowShape.Validate(J(Flow.Replace("\"name\": \"partyName\"", "\"name\": \"party name\""))).Select(e => e.Pointer));
        Assert.NotEmpty(SlugWorkflowShape.Validate(J(Flow.Replace("posted.number", "other.number"))));
    }

    [Fact]
    public void A_first_keeps_one_row_in_the_order_it_names()
    {
        var type = ModelRecords.Parse("plan", "line", """{ "fields": [ { "slug": "revision", "type": "number", "title": { "en": "Revision", "fa": "ویرایش" } }, { "slug": "note", "type": "text", "maxLength": 20, "title": { "en": "Note", "fa": "یادداشت" } } ] }""");
        var effect = ModelFlow.Parse("plan.item", Flow)!.Transitions[0].Effects.First();
        var (top, order) = ModelFlows.FirstOrder(type, effect);
        Assert.Equal("TOP (1) ", top);
        Assert.Contains("DESC", order, StringComparison.Ordinal);
        Assert.Equal(RecordSql.Column(type, "id") + " DESC", RecordUpdateWhereAction.OrderOf(type, (JsonObject)JsonNode.Parse("""{ "order": "id", "desc": true }""")!).Order);   // the id stands once: SQL Server refuses it twice
    }
}
