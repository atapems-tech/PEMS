using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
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

    [Theory]   // SCRUM-1039: a list that writes into another module's record type is applied after that module's own lists
    [InlineData("indicators-unit", "indicators-indicator", false)]
    [InlineData("erm-risk-indicators", "indicators-indicator", true)]
    [InlineData("corp-strategy-maturity-criteria", "maturity-criterion", true)]
    [InlineData("corp-strategy-goal-kind", "corp-strategy-goal", false)]
    [InlineData("tool-loans-tool-category", "tool-loans-tool-category", false)]
    public void A_list_into_another_modules_record_type_is_foreign(string listKey, string recordType, bool foreign)
        => Assert.Equal(foreign, RecordReferenceDataApplier.IsForeign(listKey, recordType));

    [Fact]
    public void Foreign_lists_sort_after_the_lists_of_the_module_they_write_into()
    {
        var lists = new[] { ("erm-risk-indicators", "indicators-indicator"), ("indicators-unit", "indicators-unit"), ("indicators-frequency", "indicators-frequency") };
        var order = lists.OrderBy(l => RecordReferenceDataApplier.IsForeign(l.Item1, l.Item2)).ThenBy(l => l.Item1, StringComparer.Ordinal).Select(l => l.Item1).ToArray();
        Assert.Equal(["indicators-frequency", "indicators-unit", "erm-risk-indicators"], order);
    }

    [Fact]
    public void Values_are_compared_in_one_canonical_form()
    {
        Assert.Equal("1.5", RecordReferenceDataApplier.Canon(1.50m));
        Assert.Equal("true", RecordReferenceDataApplier.Canon(true));
        Assert.Equal("2026-01-10T00:00:00", RecordReferenceDataApplier.Canon(new DateTime(2026, 1, 10)));
        Assert.Null(RecordReferenceDataApplier.Canon(DBNull.Value));
        Assert.Equal("7", RecordReferenceDataApplier.Canon(7));
    }

    // SCRUM-1303 (G-RD): a list may write into a model m.x, keyed by the model's unique field. Synthetic slugs only.
    private const string Ticket = """
        { "fields": [
            { "slug": "code", "type": "text", "maxLength": 30, "unique": true, "title": { "fa": "کد", "en": "Code" } },
            { "slug": "number", "type": "number", "unique": true, "title": { "fa": "شماره", "en": "Number" } },
            { "slug": "name", "type": "text", "maxLength": 200, "title": { "fa": "نام", "en": "Name" } } ] }
        """;

    [Fact]
    public void A_list_of_a_model_is_valid_and_names_its_key_field()
    {
        const string list = """{ "list": "desk-ticket-seed", "recordType": "desk.ticket", "keyField": "code", "owner": "application", "rows": [ { "key": "T-1", "values": { "name": "First" } } ] }""";
        Assert.Empty(Check(list));
        Assert.Equal(("desk.ticket", false), ReferenceDataKind.Target(list));
        Assert.Equal("code", ReferenceDataKind.KeyField(list));
        Assert.Null(ReferenceDataKind.KeyField("""{ "list": "a", "owner": "platform", "rows": [] }"""));
    }

    [Theory]
    [InlineData("""{ "list": "a", "recordType": "desk.Ticket", "owner": "platform", "rows": [ { "key": "A", "values": { "x": "1" } } ] }""", "/recordType", "invalid-key")]
    [InlineData("""{ "list": "a", "recordType": "desk.ticket.extra", "owner": "platform", "rows": [ { "key": "A", "values": { "x": "1" } } ] }""", "/recordType", "invalid-key")]
    [InlineData("""{ "list": "a", "recordType": "tool-loans-loan", "keyField": "code", "owner": "platform", "rows": [ { "key": "A", "values": { "x": "1" } } ] }""", "/keyField", "invalid-key")]
    [InlineData("""{ "list": "a", "recordType": "desk.ticket", "keyField": "Code", "owner": "platform", "rows": [ { "key": "A", "values": { "x": "1" } } ] }""", "/keyField", "invalid-key")]
    public void A_wrong_model_list_is_refused(string payload, string pointer, string code)
        => Assert.Contains(Check(payload), e => e.Pointer == pointer && e.Code == code);

    [Theory]
    [InlineData("desk-ticket-seed", "desk.ticket", false)]
    [InlineData("erm-indicators", "indicators.indicator", true)]
    public void A_list_into_another_modules_model_is_foreign(string listKey, string model, bool foreign)
        => Assert.Equal(foreign, RecordReferenceDataApplier.IsForeign(listKey, model));

    [Fact]
    public void A_model_keys_its_rows_by_the_named_or_the_only_unique_field()
    {
        var ticket = ModelRecords.Parse("desk", "ticket", Ticket);
        Assert.Equal("code", RecordReferenceDataApplier.KeyName(ticket, "code"));
        Assert.Equal("number", RecordReferenceDataApplier.KeyName(ticket, "number"));
        Assert.Null(RecordReferenceDataApplier.KeyName(ticket, "name"));   // not unique
        Assert.Null(RecordReferenceDataApplier.KeyName(ticket, null));     // two unique fields: the list names one

        var byRule = ModelRecords.Parse("desk", "kind", """
            { "fields": [ { "slug": "code", "type": "text", "maxLength": 30, "title": { "fa": "کد", "en": "Code" } },
                          { "slug": "name", "type": "text", "maxLength": 200, "title": { "fa": "نام", "en": "Name" } } ],
              "unique": [ { "fields": [ "code" ], "message": { "fa": "این کد هست.", "en": "This code exists." } } ] }
            """);
        Assert.Equal("code", RecordReferenceDataApplier.KeyName(byRule, null));
        Assert.Equal("recordKey", RecordReferenceDataApplier.KeyName(RecordTypeKind.Parse("tool-loans-tool-category", """{ "fields": [] }"""), null));
    }

    [Fact]
    public void A_model_with_no_unique_field_keys_its_rows_by_the_system_record_key()   // SCRUM-1303 (G-RD follow-up)
    {
        const string list = """{ "list": "desk-note-samples", "recordType": "desk.note", "keyField": "record-key", "owner": "application", "sample": true, "rows": [ { "key": "N-1", "values": { "text": "First" } } ] }""";
        Assert.Empty(Check(list));
        var note = ModelRecords.Parse("desk", "note", """{ "fields": [ { "slug": "text", "type": "text", "maxLength": 200, "title": { "fa": "متن", "en": "Text" } } ] }""");
        Assert.Null(RecordReferenceDataApplier.KeyName(note, null));
        Assert.Equal("record-key", RecordReferenceDataApplier.KeyName(note, "record-key"));
        Assert.Equal("record-key", RecordReferenceDataApplier.KeyName(ModelRecords.Parse("desk", "ticket", Ticket), "record-key"));
        Assert.Equal("[record-key]", RecordSql.Sys(note, "recordKey"));
        Assert.True(note.Readable("record-key"));
    }

    [Fact]
    public void New_field_names_are_no_edit_of_a_shipped_row()   // SCRUM-1420
    {
        var before = new Dictionary<string, string?> { ["code"] = "A", ["titleFa"] = "الف" };
        var now = new Dictionary<string, string?> { ["code"] = "A", ["title-fa"] = "الف" };
        var names = new Dictionary<string, string> { ["title-fa"] = "titleFa" };
        Assert.Equal(ReferenceDataSync.Fingerprint(now), ReferenceDataSync.Renamed(now, names, ReferenceDataSync.Fingerprint(before)));
        var edited = new Dictionary<string, string?>(now) { ["code"] = "B" };
        Assert.Equal(ReferenceDataSync.Fingerprint(before), ReferenceDataSync.Renamed(edited, names, ReferenceDataSync.Fingerprint(before)));   // the user changed it: it stays theirs
        Assert.Null(ReferenceDataSync.Renamed(now, names, null));
    }

    [Fact]
    public void Every_shipped_list_of_a_model_has_a_key_for_its_rows()   // SCRUM-1267
    {
        var lists = ShippedDefinitions.All("reference-data").SelectMany(d => ReferenceDataKind.Lists(d.Key, d.PayloadJson))
            .Select(l => (l.Key, l.PayloadJson, Model: ReferenceDataKind.Target(l.PayloadJson).RecordType)).Where(l => l.Model?.Contains('.') == true).ToList();
        Assert.NotEmpty(lists);
        Assert.Empty(lists.Where(l => ReferenceDataKind.Options(l.PayloadJson).AddMissing is null && Key(l.Model!, l.PayloadJson) is null).Select(l => $"{l.Key}: {l.Model} has no key for its rows"));

        static string? Key(string address, string list)
        {
            var parts = address.Split('.');
            return RecordReferenceDataApplier.KeyName(ModelRecords.Parse(parts[0], parts[1], ShippedDefinitions.Payload("model", address)), ReferenceDataKind.KeyField(list));
        }
    }
}
