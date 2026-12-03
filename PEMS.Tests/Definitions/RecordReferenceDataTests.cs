using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1001 (ADR-0017): reference data that goes to a record type, sample lists, and the canonical form of values the applier compares.</summary>
public sealed class RecordReferenceDataTests
{
    private static IReadOnlyList<DefinitionFieldError> Check(string payload) => new ReferenceDataKind().Validate(payload, new DefinitionLimits());

    [Fact]
    public void A_list_of_a_record_type_and_a_sample_list_are_valid()
    {
        Assert.Empty(Check("""{ "list": "tool-loans-tool-category", "recordType": "tool-loans-tool-category", "owner": "platform", "rows": [ { "key": "HAND", "values": { "code": "HAND", "title": "Hand tools", "titleFa": "ابزار دستی" } } ] }"""));
        const string sample = """{ "list": "tool-loans-sample-loans", "recordType": "tool-loans-loan", "owner": "application", "sample": true, "rows": [ { "key": "DEMO-001", "values": { "code": "DEMO-001", "categoryId": "HAND", "quantity": 1 } } ] }""";
        Assert.Empty(Check(sample));
        Assert.Equal(("tool-loans-loan", true), ReferenceDataKind.Target(sample));
        Assert.Equal(((string?)null, false), ReferenceDataKind.Target("""{ "list": "material-uom", "owner": "platform", "rows": [] }"""));
    }

    [Theory]
    [InlineData("""{ "list": "a", "recordType": "Tool_Loans", "owner": "platform", "rows": [ { "key": "A", "values": { "x": "1" } } ] }""", "/recordType", "invalid-key")]
    [InlineData("""{ "list": "a", "recordType": "tool-loans-loan", "sample": "yes", "owner": "platform", "rows": [ { "key": "A", "values": { "x": "1" } } ] }""", "/sample", "wrong-type")]
    [InlineData("""{ "list": "a", "sample": true, "owner": "platform", "rows": [ { "key": "A", "values": { "x": "1" } } ] }""", "/sample", "needs-record-type")]
    public void A_wrong_record_list_is_refused(string payload, string pointer, string code)
        => Assert.Contains(Check(payload), e => e.Pointer == pointer && e.Code == code);

    [Fact]
    public void Values_are_compared_in_one_canonical_form()
    {
        Assert.Equal("1.5", RecordReferenceDataApplier.Canon(1.50m));
        Assert.Equal("true", RecordReferenceDataApplier.Canon(true));
        Assert.Equal("2026-01-10T00:00:00", RecordReferenceDataApplier.Canon(new DateTime(2026, 1, 10)));
        Assert.Null(RecordReferenceDataApplier.Canon(DBNull.Value));
        Assert.Equal("7", RecordReferenceDataApplier.Canon(7));
    }
}
