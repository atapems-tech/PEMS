using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1501: what a gate keeps of a refusal (<c>refused</c>) and the inputs of record.read beside it, checked when a definition is saved; how a refusal is written is tested with the shipped
/// work order (<see cref="WorkOrderGatesShippedTests"/>).</summary>
public sealed class RecordGateRefusalTests
{
    private static readonly RecordType Order = ModelRecords.Parse("shop", "order", """
        { "fields": [ { "slug": "title", "type": "text", "title": { "fa": "عنوان", "en": "Title" } }, { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } } ] }
        """);

    private static List<DefinitionFieldError> Errors(string gate)
    {
        var errors = new List<DefinitionFieldError>();
        RecordGates.Validate(JsonNode.Parse($$"""{ "lines": {{gate}} }"""), null, Order, errors);
        return errors;
    }

    [Fact]
    public void A_gate_may_say_what_a_refusal_writes()
        => Assert.Empty(Errors("""
            { "permission": "Order.Edit", "where": { "stage": ["open"] },
              "refused": { "model": "shop.order-change", "values": { "part": "posted.part", "code": "step.by == 'row' ? 'Closed' : 'NoRight'", "stage": "step.title", "ip": "user.ip" },
                           "denial": { "when": "step.by == 'permission'", "resource": "'Order'", "action": "'Edit'", "reason": "record.title" } } }
            """));

    [Theory]
    [InlineData("""{ "permission": "Order.Edit", "refused": "yes" }""", "/gates/lines/refused")]
    [InlineData("""{ "permission": "Order.Edit", "refused": { "values": { "part": "posted.part" } } }""", "/gates/lines/refused")]                                       // no model
    [InlineData("""{ "permission": "Order.Edit", "refused": { "model": "shop.order-change", "values": { "part": "nobody.part" } } }""", "/gates/lines/refused")]            // an unknown root
    [InlineData("""{ "permission": "Order.Edit", "refused": { "model": "shop.order-change", "values": { "part": "posted.part" }, "colour": 1 } }""", "/gates/lines/refused")]
    [InlineData("""{ "permission": "Order.Edit", "refused": { "model": "shop.order-change", "values": { "part": "posted.part" }, "denial": { "resource": "'Order'" } } }""", "/gates/lines/refused/denial")]
    [InlineData("""{ "permission": "Order.Create", "values": { "title": "x" }, "refused": { "model": "shop.order-change", "values": { "part": "posted.part" } } }""", "/gates/lines/refused")]   // a create has no row
    public void A_mistake_in_it_is_found_when_the_model_is_saved(string gate, string at)
        => Assert.Contains(Errors(gate), e => e.Pointer.StartsWith(at, StringComparison.Ordinal));

    [Theory]
    [InlineData("""{ "recordType": "shop.order", "gate": "lines", "flowStep": true, "deny": [ { "when": "isEmpty(values.reason)", "message": { "en": "Why?", "fa": "چرا؟" } } ] }""", null)]
    [InlineData("""{ "recordType": "shop.order", "flowStep": "yes" }""", "/flowStep")]
    [InlineData("""{ "recordType": "shop.order", "deny": [ { "when": "isEmpty(values.reason)" } ] }""", "/deny")]
    public void A_read_step_may_refuse_the_row_and_say_where_its_flow_stands(string parameters, string? at)
    {
        var errors = new RecordReadAction(null!).ValidateParameters((JsonObject)JsonNode.Parse(parameters)!);
        if (at is null) Assert.Empty(errors);
        else Assert.Contains(errors, e => e.Pointer.StartsWith(at, StringComparison.Ordinal));
    }
}
