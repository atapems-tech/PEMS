using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Interfaces;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1350 (ERP round 1): the tender e-mail invitations on definitions, in place of the deleted invitation code and its tests: the outbox model, the action as steps, the texts and
/// tokens of the message as the shipped steps work them out (run through the real step handlers), the row of a vendor with and without a valid address, and the generic parts behind them
/// (the mail steps and their job's rules, the note step, the work kept for the commit, the texts and the site root of values.compute). No database: the reads and writes of the steps
/// run on a main with SQL Server.
/// </summary>
public sealed class TenderInvitationOutboxTests
{
    private const string Action = "tender-send-invitations", Model = "core.tender-invitation-dispatch";

    private static JsonArray Steps() => ShippedDefinitions.Payload("action", Action)["parameters"]!["steps"]!.AsArray();
    private static JsonObject Step(string name) => Steps().Single(s => s!["as"]?.GetValue<string>() == name)!.AsObject();
    /// <summary>The model file as it is shipped (its sections: storage, fields, access, actions, sources).</summary>
    private static JsonNode Container() => JsonNode.Parse(ShippedDefinitions.ContainerText("model", Model))!["payload"]!;
    private static RecordType Outbox() => ModelRecords.Parse("core", "tender-invitation-dispatch", ShippedDefinitions.Payload("model", Model).ToJsonString());

    private sealed class Sender(bool enabled) : IEmailSender
    {
        public bool IsEnabled => enabled;
        public Task SendAsync(EmailMessage message, CancellationToken ct = default) => Task.CompletedTask;
    }

    private static IServiceScopeFactory Scopes(bool mail)
        => new ServiceCollection().AddSingleton<IEmailSender>(new Sender(mail)).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();

    /// <summary>Runs the named values.compute steps of the shipped action in order, as action.steps hands them their values (posted, literal and the results of the steps before).</summary>
    private static async Task<Dictionary<string, string?>> RunAsync(string culture, Dictionary<string, string?> posted, Dictionary<string, string?> returned, params string[] names)
    {
        var compute = new ValuesComputeStep(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Letterhead:CompanyName"] = "Acme Oil" }).Build());
        foreach (var name in names)
        {
            var step = Step(name);
            Assert.Equal("values.compute", step["handler"]!.GetValue<string>());
            var values = new Dictionary<string, string?>(posted, StringComparer.Ordinal);
            foreach (var (target, source) in step["values"] as JsonObject ?? [])
            {
                var text = source!.GetValue<string>();
                values[target] = text.StartsWith("step:", StringComparison.Ordinal) ? returned.GetValueOrDefault(text[5..]) : text.StartsWith("literal:", StringComparison.Ordinal) ? text[8..] : posted.GetValueOrDefault(text[6..]);
            }
            var outcome = await compute.ExecuteAsync(new ActionInvocation(values, culture, [], "buyer1") { Parameters = step["parameters"] as JsonObject }, default);
            if (!outcome.Ok) { returned["refused"] = outcome.FormError?.Resolve(CultureInfo.GetCultureInfo("en")); return returned; }
            foreach (var (key, value) in outcome.Returned!) returned[name + "." + key] = value;
        }
        return returned;
    }

    private static Dictionary<string, string?> Tender(string status = "Open") => new(StringComparer.Ordinal)
    {
        ["tender.tender-status"] = status, ["tender.tender-number"] = "TND-2026-0007", ["tender.title"] = "Pumps", ["tender.issue-date"] = "2026-03-21T00:00:00", ["tender.response-deadline"] = "",
        ["tender.technical-requirements"] = " API 610 ", ["tender.commercial-requirements"] = "", ["tender.inspection-requirements"] = null, ["tender.contractual-requirements"] = "FOB",
        ["package.package-number"] = "PKG-12",
    };

    [Fact]
    public void The_outbox_model_is_writable_and_holds_the_message_as_sent()
    {
        var adopt = Container()["storage"]!["adopt"]!;
        Assert.True(adopt["write"]!.GetValue<bool>());
        foreach (var (slug, column) in new[] { ("to-name", "ToName"), ("subject", "Subject"), ("body", "Body"), ("to-address", "ToAddress"), ("dispatch-status", "Status"), ("attempts", "Attempts"), ("last-error", "LastError"), ("sent-at", "SentAt") })
            Assert.Equal(column, adopt["columns"]![slug]!.GetValue<string>());
        Assert.Equal(new[] { "is-active", "created-at", "created-by", "updated-at", "updated-by" }, adopt["system"]!.AsObject().Select(s => s.Key).ToArray());   // a writable adoption names every system column
        Assert.Null(adopt["system"]!["is-active"]);
        var type = Outbox();
        Assert.True(type.Adopt!.Write);
        Assert.Equal("Queued", type.Field("dispatch-status")!.Default?.ToString());
        Assert.NotNull(type.Field("body"));
    }

    [Fact]
    public void The_action_is_a_model_action_of_steps_under_the_edit_right_and_the_engine_accepts_it()
    {
        var payload = ShippedDefinitions.Payload("action", Action);
        Assert.Equal("action.steps", payload["handler"]!.GetValue<string>());
        Assert.Equal("Tender.Edit", payload["permission"]!.GetValue<string>());
        Assert.Equal("/p/tender-details?id={tenderId}", payload["redirect"]!.GetValue<string>());
        Assert.Empty(ShippedKinds.StepsHandler().ValidateParameters(payload["parameters"]!.AsObject()));
        Assert.Equal(new[] { "mail.check", "record.read", "record.read", "values.compute", "values.compute", "values.compute", "record.createFrom", "values.compute", "record.measure", "record.mail", "record.note", "record.note" },
            Steps().Select(s => s!["handler"]!.GetValue<string>()).ToArray());
        // the action lives in the model, the screen keeps the form at its old address
        Assert.NotNull(Container()["actions"]![Action]);
        var screen = File.ReadAllText(Path.Combine(ShippedDefinitions.Folder, "screen", "core", "core.tender-details.json"));
        Assert.Contains("/f/tender-send-invitations?tenderId={{id}}", screen);
        Assert.Contains("/f/tender-send-invitations?tenderId={{params.id}}&vendorIds={vendorId}", screen);
        Assert.DoesNotContain("function.call", screen);
    }

    [Fact]
    public void The_tender_must_be_active_and_draft_or_open()
    {
        var read = Step("tender")["parameters"]!;
        Assert.True(read["where"]!["is-active"]!.GetValue<bool>());
        Assert.Equal("Tender not found.", read["missing"]!["en"]!.GetValue<string>());
        Assert.Equal("values.status != 'Draft' and values.status != 'Open'", Step("t")["parameters"]!["refuse"]![0]!["when"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("Closed", true)]
    [InlineData("Awarded", true)]
    [InlineData("Draft", false)]
    [InlineData("Open", false)]
    public async Task Only_a_draft_or_open_tender_sends(string status, bool refused)
    {
        var result = await RunAsync("en", new() { ["tenderId"] = "5" }, Tender(status), "x", "t");
        Assert.Equal(refused, result.ContainsKey("refused"));
        if (refused) Assert.Equal("Invitations can be sent only while the tender is Draft or Open.", result["refused"]);
    }

    [Fact]
    public async Task The_message_is_filled_from_the_tokens_in_the_language_of_the_sender()
    {
        var en = await RunAsync("en", new() { ["tenderId"] = "5" }, Tender(), "x", "t", "m");
        Assert.Equal("Invitation to tender TND-2026-0007: Pumps", en["m.subject"]);
        Assert.Contains("Dear {Vendor},", en["m.body"]);   // the vendor is filled per row
        Assert.Contains("Acme Oil invites you", en["m.body"]);
        Assert.Contains("Procurement package: PKG-12", en["m.body"]);
        Assert.Contains("Issue date: 2026-03-21", en["m.body"]);
        Assert.Contains("Bid deadline: -", en["m.body"]);
        Assert.Contains("Requirements:\nAPI 610\n\nFOB\n", en["m.body"]);
        Assert.Contains("Acme Oil procurement", en["m.body"]);
        Assert.DoesNotContain("{TenderNumber}", en["m.body"]);
        Assert.Equal(("true", ""), (en["t.all"], en["t.one"]));

        var fa = await RunAsync("fa-IR", new() { ["tenderId"] = "5", ["vendorIds"] = "9" }, Tender(), "x", "t", "m");
        Assert.StartsWith("دعوت به مناقصه‌ی TND-2026-0007", fa["m.subject"]);
        Assert.Contains("تاریخ انتشار: 1405/01/01", fa["m.body"]);   // Jalali with Latin digits on a Persian page
        Assert.Equal(("", "true"), (fa["t.all"], fa["t.one"]));

        var none = Tender();
        none["tender.technical-requirements"] = null;
        none["tender.contractual-requirements"] = "  ";
        Assert.Contains("Requirements:\n-\n", (await RunAsync("en", new() { ["tenderId"] = "5" }, none, "x", "t", "m"))["m.body"]);
    }

    [Fact]
    public void A_vendor_with_a_valid_address_is_queued_and_one_without_is_skipped_with_the_reason()
    {
        var p = Step("rows")["parameters"]!.AsObject();
        Assert.Empty(new RecordCreateFromAction(null!).ValidateParameters(p));
        var values = new Dictionary<string, string?> { ["tenderId"] = "5", ["subject"] = "Invitation {Vendor}", ["body"] = "Dear {Vendor},", ["stamp"] = "2026-12-23T10:00:00", ["noAddress"] = "no address" };
        Dictionary<string, object?> Row(string name, string? contact, string? email)
        {
            var row = new Dictionary<string, object?>(StringComparer.Ordinal);
            var source = new Dictionary<string, object?> { ["id"] = 9, ["name"] = name, ["contact-name"] = contact, ["contact-email"] = email };
            Assert.Null(RecordCreateFromValues.Work(Outbox(), p, source, values, "buyer1", row, DateTime.Now));
            return row;
        }

        var queued = Row("Pump Co", "Ms. Sales", " sales@pumpco.example ");
        Assert.Equal(("sales@pumpco.example", "Ms. Sales", "Invitation Ms. Sales", "Dear Ms. Sales,", "Queued"),
            (queued["to-address"], queued["to-name"], queued["subject"], queued["body"], queued["dispatch-status"]));
        Assert.Null(queued["last-error"]);
        Assert.Equal((5, 9), (Convert.ToInt32(queued["tender"], CultureInfo.InvariantCulture), Convert.ToInt32(queued["vendor"], CultureInfo.InvariantCulture)));
        Assert.Equal(new DateTime(2026, 12, 23, 10, 0, 0), queued["queued-at"]);

        var skipped = Row("Valve Ltd", null, null);
        Assert.Equal(("-", "Valve Ltd", "Dear Valve Ltd,", "Skipped", "no address"), (skipped["to-address"], skipped["to-name"], skipped["body"], skipped["dispatch-status"], skipped["last-error"]));
        foreach (var bad in new[] { "a@b", "@b.c", "a@.c", "a b@c.d", "a@b@c.d", "plain" })
            Assert.Equal("Skipped", Row("X", null, bad)["dispatch-status"]);
        foreach (var good in new[] { "a@b.c", "first.last@sub.example.org" })
            Assert.Equal("Queued", Row("X", null, good)["dispatch-status"]);
    }

    [Fact]
    public void Send_all_leaves_out_the_vendors_already_in_the_log_and_a_resend_names_one_vendor()
    {
        var source = Step("rows")["parameters"]!["source"]!;
        Assert.Equal("core.vendor", source["recordType"]!.GetValue<string>());
        var invited = source["where"]!["exists"]!;
        Assert.Equal(("core.tender-invited-vendor", "id", "param:tenderId", true),
            (invited["model"]!.GetValue<string>(), invited["match"]!["vendor"]!.GetValue<string>(), invited["where"]!["tender"]!.GetValue<string>(), invited["where"]!["is-active"]!.GetValue<bool>()));
        var when = source["where"]!["$when"]!.AsArray();
        Assert.Equal("param:vendorIds", when.Single(w => w!["param"]!.GetValue<string>() == "one")!["where"]!["id"]!.GetValue<string>());
        var all = when.Single(w => w!["param"]!.GetValue<string>() == "all")!["where"]!;
        Assert.Equal(Model, all["notExists"]!["model"]!.GetValue<string>());
        Assert.Equal("row['dispatch-status'] == 'Sent' or row['dispatch-status'] == 'Queued'", all["notExists"]!["expr"]!.GetValue<string>());
        // a vendor skipped before comes back only when it has an address now
        Assert.Equal("Skipped", all["$or"]![0]!["notExists"]!["where"]!["dispatch-status"]!.GetValue<string>());
        Assert.Contains("contains(after(trim(row['contact-email']), '@'), '.')", all["$or"]![1]!["$expr"]!.GetValue<string>());   // SCRUM-1364: the whole rule in SupplyDifferencesTests
        // nothing left is a refusal, and the resend button shows for failed and skipped rows
        Assert.Equal("values.count == '0'", Step("n")["parameters"]!["refuse"]![0]!["when"]!.GetValue<string>());
        Assert.Contains("row['dispatch-status'] == 'Failed' or row['dispatch-status'] == 'Skipped'", ShippedDefinitions.Payload("data-source", "tender-invitation-log")["parameters"]!["computed"]![0]!["expression"]!.GetValue<string>());
    }

    [Fact]
    public void The_mail_step_names_the_outbox_fields_and_the_job_follows_the_old_rules()
    {
        var p = Step("mail")["parameters"]!.AsObject();
        Assert.Empty(new RecordMailStep(null!).ValidateParameters(p));
        var spec = RecordMailSpec.Parse(JsonNode.Parse(RecordMailSpec.Carried(p)) as JsonObject)!;   // what the job carries reads back as the step's spec
        Assert.Equal(RecordMailSpec.Parse(p), spec);
        Assert.Empty(spec.Misfits(Outbox()));
        Assert.Equal(3, spec.MaxAttempts);

        Dictionary<string, object?> Row(string status, int attempts) => new()
        {
            ["to-address"] = "sales@pumpco.example", ["to-name"] = "Ms. Sales", ["subject"] = "S", ["body"] = "B", ["dispatch-status"] = status, ["attempts"] = attempts,
        };
        Assert.True(spec.Sendable(Row("Queued", 0)));
        Assert.True(spec.Sendable(Row("Failed", 2)));
        Assert.False(spec.Sendable(Row("Sent", 1)));       // never sent twice
        Assert.False(spec.Sendable(Row("Skipped", 0)));    // no address: never sent
        Assert.Equal(new EmailMessage("sales@pumpco.example", "Ms. Sales", "S", "B"), spec.Message(Row("Queued", 0)));
        Assert.Equal(3, spec.NextAttempt(Row("Failed", 2)));

        var sent = spec.SentTexts(1, new DateTime(2026, 12, 23, 10, 0, 0));
        Assert.Equal(("Sent", "1", null, "2026-12-23T10:00:00"), (sent["dispatch-status"], sent["attempts"], sent["last-error"], sent["sent-at"]));
        var failed = spec.FailedTexts(3, new string('x', 1500));
        Assert.Equal(("Failed", "3", 1000), (failed["dispatch-status"], failed["attempts"], failed["last-error"]!.Length));
        Assert.True(spec.Retries(1));
        Assert.True(spec.Retries(2));
        Assert.False(spec.Retries(3));   // after the third attempt the row stays failed
    }

    [Fact]
    public void The_mail_step_checks_its_parameters()
    {
        var step = new RecordMailStep(null!);
        Assert.Equal("record.mail", step.Key);
        var p = Step("mail")["parameters"]!.AsObject();
        JsonObject Without(string path, string key) { var c = (JsonObject)p.DeepClone(); (path.Length == 0 ? c : (JsonObject)c[path]!).Remove(key); return c; }
        Assert.Contains(step.ValidateParameters(Without("", "where")), e => e.Pointer == "/where");
        Assert.Contains(step.ValidateParameters(Without("fields", "to")), e => e.Pointer == "/fields/to");
        Assert.Empty(step.ValidateParameters(Without("fields", "toName")));
        Assert.Contains(step.ValidateParameters(Without("states", "failed")), e => e.Pointer == "/states/failed");
        var same = (JsonObject)p.DeepClone(); same["states"]!["failed"] = "Sent";
        Assert.Contains(step.ValidateParameters(same), e => e.Pointer == "/states");
        var many = (JsonObject)p.DeepClone(); many["maxAttempts"] = 11;
        Assert.Contains(step.ValidateParameters(many), e => e.Pointer == "/maxAttempts");
        var extra = (JsonObject)p.DeepClone(); extra["sql"] = "x";
        Assert.Contains(step.ValidateParameters(extra), e => e.Pointer == "/sql");
        var wrong = (JsonObject)p.DeepClone(); wrong["fields"]!["attempts"] = "subject";
        Assert.Contains("subject", RecordMailSpec.Parse(wrong)!.Misfits(Outbox()));   // the attempts are a whole number
    }

    [Fact]
    public async Task The_check_step_refuses_while_the_mail_sender_is_off()
    {
        Assert.Equal("mail.check", Steps()[0]!["handler"]!.GetValue<string>());   // first: nothing is read or written for a message that cannot leave
        var invocation = new ActionInvocation(new Dictionary<string, string?>(), "en", [], "buyer1");
        var off = await new MailCheckStep(Scopes(false)).ExecuteAsync(invocation, default);
        Assert.False(off.Ok);
        Assert.Equal("Email is switched off on this server.", off.FormError!.Resolve(CultureInfo.GetCultureInfo("en")));
        Assert.True((await new MailCheckStep(Scopes(true)).ExecuteAsync(invocation, default)).Ok);
        Assert.NotEmpty(new MailCheckStep(null!).ValidateParameters(new JsonObject { ["x"] = 1 }));
        // the send step asks again, so an action without the check never queues with the sender off
        var mail = await new RecordMailStep(Scopes(false)).ExecuteAsync(invocation with { Parameters = new JsonObject() }, default);
        Assert.False(mail.Ok);
    }

    [Fact]
    public void Work_for_the_commit_runs_at_once_without_a_transaction_and_is_kept_or_dropped_with_one()
    {
        using var db = PemsDbContextFactory.CreateInMemory(nameof(Work_for_the_commit_runs_at_once_without_a_transaction_and_is_kept_or_dropped_with_one));
        var ran = new List<string>();
        ActionAfterCommit.Run(db, () => ran.Add("now"));
        Assert.Equal(new[] { "now" }, ran);

        ActionAfterCommit.Hold(db, () => ran.Add("a"));
        ActionAfterCommit.Hold(db, () => throw new InvalidOperationException("a failing piece does not stop the next"));
        ActionAfterCommit.Hold(db, () => ran.Add("b"));
        Assert.Equal(3, ActionAfterCommit.Waiting(db));
        ActionAfterCommit.Release(db);
        Assert.Equal(new[] { "now", "a", "b" }, ran);
        Assert.Equal(0, ActionAfterCommit.Waiting(db));

        ActionAfterCommit.Hold(db, () => ran.Add("rolled back"));
        ActionAfterCommit.Discard(db);
        ActionAfterCommit.Release(db);
        Assert.DoesNotContain("rolled back", ran);
    }

    [Fact]
    public void One_audit_line_on_the_tender_says_what_was_queued()
    {
        var notes = Steps().Where(s => s!["handler"]!.GetValue<string>() == "record.note").Select(s => s!.AsObject()).ToList();
        Assert.Equal(new[] { "SendInvitations", "ResendInvitations" }, notes.Select(n => n["parameters"]!["action"]!.GetValue<string>()).ToArray());
        Assert.Equal(new[] { "isEmpty(values.vendorIds)", "!isEmpty(values.vendorIds)" }, notes.Select(n => n["when"]!.GetValue<string>()).ToArray());
        Assert.All(notes, n => Assert.Equal(("core.tender", "field:tenderId"), (n["parameters"]!["recordType"]!.GetValue<string>(), n["values"]!["id"]!.GetValue<string>())));
        var step = new RecordNoteStep(null!);
        Assert.All(notes, n => Assert.Empty(step.ValidateParameters(n["parameters"]!.AsObject())));
        Assert.Contains(step.ValidateParameters(new JsonObject { ["recordType"] = "core.tender", ["text"] = "x" }), e => e.Pointer == "/action");
        Assert.Contains(step.ValidateParameters(new JsonObject { ["recordType"] = "core.tender", ["action"] = "A", ["text"] = "x", ["max"] = 0 }), e => e.Pointer == "/max");
        Assert.Equal("Queued: 2\nSkipped (no email): 1", RecordAuditNote.Text(notes[0]["parameters"]!["text"]!.GetValue<string>(), new Dictionary<string, string?> { ["queued"] = "2", ["skipped"] = "1" }, 1000));
    }

    [Fact]
    public async Task Values_compute_gives_texts_in_the_language_of_the_user_and_reads_the_site()
    {
        var step = new ValuesComputeStep(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Letterhead:CompanyName"] = "Acme Oil" }).Build());
        var p = (JsonObject)JsonNode.Parse("""{ "texts": { "hello": { "fa": "سلام", "en": "Hello" }, "only": { "fa": "فقط", "en": "Only" } }, "values": { "company": "site.name", "phone": "site.phone" } }""")!;
        Assert.Empty(step.ValidateParameters(p));
        Assert.Equal(new[] { "company", "phone", "hello", "only" }, step.ReturnedKeys(p));
        async Task<IReadOnlyDictionary<string, string?>> In(string culture, ValuesComputeStep with)
            => (await with.ExecuteAsync(new ActionInvocation(new Dictionary<string, string?>(), culture, [], "u") { Parameters = p }, default)).Returned!;
        var fa = await In("fa-IR", step);
        Assert.Equal(("سلام", "فقط", "Acme Oil", ""), (fa["hello"], fa["only"], fa["company"], fa["phone"]));
        Assert.Contains(step.ValidateParameters((JsonObject)JsonNode.Parse("""{ "texts": { "a": { "en": "English only" } } }""")!), e => e.Pointer == "/texts/a");   // both languages, as every text
        Assert.Equal("Hello", (await In("en", step))["hello"]);
        Assert.Equal("", (await In("en", new ValuesComputeStep()))["company"]);   // no setting: an empty text, never a made-up name

        Assert.Empty(step.ValidateParameters((JsonObject)JsonNode.Parse("""{ "texts": { "a": { "fa": "الف", "en": "A" } } }""")!));   // texts alone are enough
        Assert.Contains(step.ValidateParameters((JsonObject)JsonNode.Parse("""{ "texts": { "a": "plain" } }""")!), e => e.Pointer == "/texts/a");
        Assert.Contains(step.ValidateParameters((JsonObject)JsonNode.Parse("""{ "texts": { "a": { "fa": "الف", "en": "A" } }, "values": { "a": "1" } }""")!), e => e.Pointer == "/texts/a");
        Assert.Contains(step.ValidateParameters(new JsonObject()), e => e.Pointer == "/values");
    }

    [Fact]
    public async Task The_vendor_of_an_import_is_found_by_its_name_or_made_through_the_creator()
    {
        var rows = new FakeRecordRows();
        rows.Add("core.vendor", 4, ("name", "Pump Co"));
        Assert.Equal("core.vendor", await rows.RecordTypeOfAsync("vendor"));
        Assert.Equal("core.vendor", ShippedDefinitions.Load("module", "core")["payload"]!["settings"]!["roles"]!["vendor"]!.GetValue<string>());
        Assert.Equal("name", ShippedDefinitions.Payload("model", "core.vendor")["titleField"]!.GetValue<string>());
        Assert.Equal(4, (await rows.FindOrCreateByTitleAsync("core.vendor", " pump co ")).Id);
        Assert.Equal(5, (await rows.FindOrCreateByTitleAsync("core.vendor", "Valve Ltd")).Id);
        Assert.Equal(5, await rows.IdByTitleAsync("vendor", "valve ltd"));   // what the import calls: the role, not a module's model
        Assert.Equal("Unknown", ShippedDefinitions.Payload("model", "core.vendor")["fields"]!.AsArray().Single(f => f!["slug"]!.GetValue<string>() == "risk-level")!["default"]!.GetValue<string>());
        var web = typeof(EngineRegistrations).Assembly;
        Assert.Null(web.GetType("PEMS.Web.Functions.Supply.VendorService"));
    }
}
