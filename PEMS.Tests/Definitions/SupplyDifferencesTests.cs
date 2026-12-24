using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Application.Interfaces;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1364: the tender page says again what it said before the conversion (the vendor of the winning bid, the date and the name of an answer, the e-mail notice, the send buttons), and a vendor
/// without a usable address gets one skipped row. Spec tests of the generic parts this needed and of the shipped definitions that use them. No database.
/// </summary>
public sealed class SupplyDifferencesTests
{
    private static JsonObject Source(string key) => (JsonObject)ShippedDefinitions.Payload("data-source", key)["parameters"]!;

    private sealed class Mail(bool on) : IEmailSender
    {
        public bool IsEnabled => on;
        public Task SendAsync(EmailMessage message, CancellationToken ct = default) => Task.CompletedTask;
    }

    private static Dictionary<string, object?> Computed(string source, Dictionary<string, object?> row, bool mayEdit, bool mail)
    {
        RecordReadColumns.FillComputed([row], (JsonArray)Source(source)["computed"]!.DeepClone(), new Dictionary<string, object?>(), mayEdit ? ["Tender.Edit"] : [], DateTime.Now, "en",
            ValuesComputeStep.Site(null, new Mail(mail)));
        return row;
    }

    private static RecordType Answer() => ModelRecords.Parse("wq", "answer", """
        { "model": { "module": "wq", "slug": "answer" }, "fields": [ { "slug": "question", "type": "lookup", "target": "wq.question" }, { "slug": "text", "type": "text" },
          { "slug": "answered-by", "type": "text" }, { "slug": "answered-at", "type": "datetime" } ] }
        """);

    private static JsonObject Count(string json) => JsonNode.Parse(json)!.AsObject();

    private static List<DefinitionFieldError> Errors(JsonObject count)
    {
        var errors = new List<DefinitionFieldError>();
        RecordReadColumns.Check(new JsonObject { ["counts"] = new JsonArray(count.DeepClone()) }, [], errors);
        return errors;
    }

    [Fact]
    public void A_list_with_a_template_joins_whole_texts_in_the_order_asked()
    {
        var count = Count("""{ "name": "answers", "recordType": "wq.answer", "parent": "question", "measure": "list", "template": "{answered-at} {answered-by}: {text}", "order": "answered-at", "separator": "\n", "everyRow": true }""");
        Assert.Empty(Errors(count));
        var parameters = new List<object?>();
        var sql = RecordReadColumns.CountSql(Answer(), count, [3], [], null, parameters);
        Assert.Contains("STRING_AGG(CONCAT(CONVERT(nvarchar(max), N''), CONVERT(nvarchar(10), [answered-at], 23), ", sql);
        Assert.Contains("CONVERT(nvarchar(max), [text])", sql);
        Assert.Contains("WITHIN GROUP (ORDER BY [answered-at], [id])", sql);
        Assert.DoesNotContain("nvarchar(60)", sql);
        Assert.Equal(new object?[] { 3, " ", ": ", "\n" }, parameters);

        // a field with an order is a text to read too; a list with neither keeps the short form its users read (ids with commas)
        Assert.Contains("CONVERT(nvarchar(max), [text])", RecordReadColumns.CountSql(Answer(), Count("""{ "name": "a", "recordType": "wq.answer", "parent": "question", "measure": "list", "field": "text", "order": "answered-at", "everyRow": true }"""), [3], [], null, []));
        Assert.Contains("STRING_AGG(CONVERT(nvarchar(60), [text]), ',')", RecordReadColumns.CountSql(Answer(), Count("""{ "name": "a", "recordType": "wq.answer", "parent": "question", "measure": "list", "field": "text", "everyRow": true }"""), [3], [], null, []));
    }

    [Fact]
    public void A_template_is_for_a_list_without_a_field_and_names_fields_of_the_child()
    {
        Assert.Contains(Errors(Count("""{ "name": "a", "recordType": "wq.answer", "parent": "question", "measure": "latest", "field": "text", "template": "{text}" }""")), e => e.Pointer == "/counts/0/template");
        Assert.Contains(Errors(Count("""{ "name": "a", "recordType": "wq.answer", "parent": "question", "measure": "list", "field": "text", "template": "{text}" }""")), e => e.Pointer == "/counts/0/field");
        Assert.Contains(Errors(Count("""{ "name": "a", "recordType": "wq.answer", "parent": "question", "measure": "list", "field": "text", "separator": "" }""")), e => e.Pointer == "/counts/0/separator");
        var question = ModelRecords.Parse("wq", "question", """{ "model": { "module": "wq", "slug": "question" }, "fields": [ { "slug": "title", "type": "text" } ] }""");
        var unknown = new JsonObject { ["counts"] = new JsonArray(Count("""{ "name": "a", "recordType": "wq.answer", "parent": "question", "measure": "list", "template": "{text} {nothing}" }""")) };
        Assert.Contains(RecordReadColumns.Problems("s", unknown, question, new Dictionary<string, RecordType> { ["wq.answer"] = Answer(), ["wq.question"] = question }), p => p.Contains("'nothing' of template", StringComparison.Ordinal));
    }

    [Fact]
    public void The_answers_of_a_clarification_show_the_date_and_who_answered()
    {
        var count = Source("tender-clarifications")["counts"]![0]!.AsObject();
        Assert.Equal(("list", "{response-date} {responded-by-name}: {response-text}", "response-date", "\n"),
            ((string)count["measure"]!, (string)count["template"]!, (string)count["order"]!, (string)count["separator"]!));
        var type = ModelRecords.Parse("core", "procurement-communication-response", ShippedDefinitions.Payload("model", "core.procurement-communication-response").ToJsonString());
        Assert.All(RecordListColumn.Names(count), n => Assert.NotNull(type.Field(n)));
    }

    [Theory]
    [InlineData("1234567.5000", "USD", "Pump Co — 1,234,568 USD")]
    [InlineData(null, "USD", "Pump Co —  USD")]
    [InlineData("950", null, "Pump Co — 950")]
    public void Awarded_to_is_the_vendor_with_the_value(string? value, string? currency, string shown)
    {
        var lookup = Source("tender-head")["lookups"]!.AsArray().Single(l => (string)l!["field"]! == "awarded-bid")!;
        Assert.Equal(("VendorId.Name", "FinalValue", "Currency"), ((string)lookup["columns"]!["awardedVendor"]!, (string)lookup["columns"]!["awardedValue"]!, (string)lookup["columns"]!["awardedCurrency"]!));
        var row = new Dictionary<string, object?> { ["tender-status"] = "Awarded", ["awarded-bid"] = 4, ["awardedVendor"] = "Pump Co", ["awardedValue"] = value, ["awardedCurrency"] = currency };
        Assert.Equal(shown, Computed("tender-head", row, true, true)["awardedTo"]);
    }

    [Theory]
    [InlineData("Open", true, true, true, false, false)]
    [InlineData("Open", true, false, false, true, false)]    // the mail sender is off: a notice, no button
    [InlineData("Open", false, true, false, false, false)]   // without the edit right: no button and no hint
    [InlineData("Closed", true, true, false, false, true)]
    [InlineData("Closed", false, true, false, false, false)]
    public void The_send_button_and_the_notices_follow_the_right_the_mail_sender_and_the_status(string status, bool mayEdit, bool mail, bool send, bool off, bool closed)
    {
        var head = Computed("tender-head", new() { ["tender-status"] = status, ["awarded-bid"] = null, ["contract"] = null }, mayEdit, mail);
        Assert.Equal((object)send, head["canSendInvitations"]);
        Assert.Equal((object)off, head["emailOff"]);
        Assert.Equal((object)closed, head["inviteClosedHint"]);
        Assert.Equal((object)send, Computed("tender-invitation-log", new() { ["tenderStatus"] = status, ["dispatch-status"] = "Failed" }, mayEdit, mail)["canResend"]);
        Assert.Contains("\"emailOff\"", ShippedDefinitions.Payload("page", "tender-details").ToJsonString());
    }

    [Theory]
    [InlineData("a@b.co", true)]
    [InlineData(" sales@pump.example ", true)]
    [InlineData("a@b", false)]
    [InlineData("a@.b", false)]
    [InlineData("@b.co", false)]
    [InlineData("a@b@c.d", false)]
    [InlineData("a b@c.de", false)]
    [InlineData("no address", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void A_vendor_skipped_before_comes_back_only_with_a_usable_address(string? address, bool usable)
    {
        var rows = ShippedDefinitions.Payload("action", "tender-send-invitations")["parameters"]!["steps"]!.AsArray().Single(s => (string?)s!["as"] == "rows")!["parameters"]!;
        var all = rows["source"]!["where"]!["$when"]!.AsArray().Single(w => (string)w!["param"]! == "all")!["where"]!;
        var rule = (string)all["$or"]![1]!["$expr"]!;
        Assert.NotNull(RecordWhere.ExprNames(rule));   // it runs in the database
        var context = new ExpressionContext(new Dictionary<string, object?> { ["row"] = new Dictionary<string, object?> { ["contact-email"] = address } }, DateTime.Now);
        Assert.Equal(usable, ExpressionCompiler.Compile(rule, ["row"]).EvaluateCondition(context));
        // and it is the question the state of the new row asks, so a skipped row is written once
        var state = new ExpressionContext(new Dictionary<string, object?> { ["source"] = new Dictionary<string, object?> { ["contact-email"] = address }, ["values"] = new Dictionary<string, object?>() }, DateTime.Now);
        Assert.Equal(usable ? "Queued" : "Skipped", ExpressionCompiler.Compile((string)rows["values"]!["dispatch-status"]!, ["source", "values"]).Evaluate(state));
    }

    [Fact]
    public void The_text_functions_have_a_database_form_with_a_fixed_text()
    {
        static string Sql(string expression) => ExpressionCompiler.Compile(expression, ["row"]).ToSql(n => ("[" + n + "]", false), DateTime.Now).Sql;
        Assert.Equal("ISNULL(CHARINDEX(N'@' COLLATE Latin1_General_BIN2, [a]), 0) > 0", Sql("contains(row.a, '@')"));
        Assert.Equal("ISNULL(CHARINDEX(N'it''s' COLLATE Latin1_General_BIN2, [a]), 0) = 1", Sql("startsWith(row.a, 'it\\'s')"));
        Assert.Equal("(CASE WHEN CHARINDEX(N'@' COLLATE Latin1_General_BIN2, [a]) > 0 THEN LEFT([a], CHARINDEX(N'@' COLLATE Latin1_General_BIN2, [a]) - 1) ELSE [a] END)", Sql("before(row.a, '@')"));
        Assert.Contains("SUBSTRING([a], ", Sql("after(row.a, '@')"));
        Assert.Throws<ExpressionException>(() => Sql("contains(row.a, row.b)"));
        Assert.Throws<ExpressionException>(() => Sql("contains(row.a, '')"));
    }
}
