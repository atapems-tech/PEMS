using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1080, SCRUM-1130: writing a letter, registering an incoming one, the reminders and the automatic archive as definitions. The cases are those of the deleted services
/// (LetterComposeRules, IncomingCorrespondenceRules, LetterReminderService), run on the shipped steps themselves.
/// </summary>
public sealed class CorrespondenceActionsShippedTests
{
    private static JsonArray Steps(string action) => ShippedDefinitions.Payload("action", action)["parameters"]!["steps"]!.AsArray();
    private static JsonObject Step(string action, string name) => Steps(action).Single(s => (string?)s!["as"] == name)!.AsObject();
    private static JsonObject Section(string kind, string key, string name) => ShippedDefinitions.ContainerPayload(kind, key)[name]!.AsObject();
    private static string Day(int fromToday) => DateTime.Today.AddDays(fromToday).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>One values.compute step of a shipped action over posted values: its answer, or the English text of its refusal.</summary>
    private static async Task<(string? Refusal, IReadOnlyDictionary<string, string?> Values)> Compute(string action, string step, Dictionary<string, string?> values)
    {
        var outcome = await new ValuesComputeStep().ExecuteAsync(new ActionInvocation(values, "en", [], "ana", Step(action, step)["parameters"]!.DeepClone().AsObject()), default);
        return (outcome.Ok ? null : outcome.FormError!.Resolve(CultureInfo.GetCultureInfo("en")),
            outcome.Returned ?? new Dictionary<string, string?>());
    }

    private static Dictionary<string, string?> With(Dictionary<string, string?> values, params (string Key, string? Value)[] changes)
    {
        foreach (var (key, value) in changes) values[key] = value;
        return values;
    }

    // ---------------------------------------------------------------- the incoming register
    private static Dictionary<string, string?> Incoming(params (string Key, string? Value)[] changes) => With(new(StringComparer.Ordinal)
    {
        ["projectId"] = "1", ["correspondentPartyId"] = "4", ["subject"] = "Pump data", ["senderReference"] = "ACME-7", ["documentDate"] = Day(-5), ["receivedDate"] = Day(-1),
    }, changes);

    [Fact]
    public async Task An_ordinary_incoming_letter_is_accepted()
    {
        var (refusal, values) = await Compute("dcc-register-incoming", "first", Incoming());
        Assert.Null(refusal);
        Assert.Equal("ACME-7", values["reference"]);
        Assert.Equal(Day(-1), values["received"]);
        Assert.Null((await Compute("dcc-register-incoming", "first", Incoming(("receivedDate", null), ("documentDate", Day(0))))).Refusal);   // written today, received today
        Assert.Null((await Compute("dcc-register-incoming", "first", Incoming(("senderReference", ""), ("receiptChannel", "Email")))).Refusal);   // an e-mail needs no number of the sender
        Assert.Null((await Compute("dcc-register-incoming", "first", Incoming(("responseRequired", "true"), ("responseDueDate", Day(-1)), ("ownerEmployeeId", "3")))).Refusal);   // due on the day it came
    }

    [Theory]
    [InlineData("projectId", "", "Choose the project.")]
    [InlineData("subject", " ", "Enter the subject.")]
    [InlineData("senderReference", "", "Enter the sender's letter number.")]
    [InlineData("receiptChannel", "Pigeon", "The receiving method is not valid.")]
    [InlineData("documentDate", "", "Enter the date on the letter.")]
    [InlineData("documentDate", "+1", "The date on the letter cannot be in the future.")]
    [InlineData("receivedDate", "+1", "The received date cannot be in the future.")]
    [InlineData("receivedDate", "-6", "The received date cannot be before the date on the letter.")]
    [InlineData("priority", "Now", "The priority is not valid.")]
    [InlineData("confidentialityLevel", "Secret", "The confidentiality level is not valid.")]
    public async Task A_wrong_incoming_letter_is_refused_with_the_reason(string field, string value, string reason)
    {
        var posted = value.Length == 2 && value[0] is '+' or '-' ? Day(int.Parse(value, CultureInfo.InvariantCulture)) : value;
        Assert.Equal(reason, (await Compute("dcc-register-incoming", "first", Incoming((field, posted)))).Refusal);
    }

    [Fact]
    public async Task A_letter_that_needs_an_answer_has_a_deadline_on_or_after_its_receipt_and_someone_to_follow_it()
    {
        Assert.Equal("Enter the response deadline.", (await Compute("dcc-register-incoming", "first", Incoming(("responseRequired", "true"), ("ownerEmployeeId", "3")))).Refusal);
        Assert.Equal("The deadline cannot be before the received date.", (await Compute("dcc-register-incoming", "first", Incoming(("responseRequired", "true"), ("responseDueDate", Day(-2)), ("ownerEmployeeId", "3")))).Refusal);
        Assert.Equal("Choose who will follow up on this letter.", (await Compute("dcc-register-incoming", "first", Incoming(("responseRequired", "true"), ("responseDueDate", Day(9))))).Refusal);
    }

    [Fact]
    public async Task The_new_letter_starts_referred_with_an_owner_and_registered_without_and_its_summary_becomes_paragraphs()
    {
        var alone = (await Compute("dcc-register-incoming", "v", Incoming(("partyId", "4"), ("received", Day(-1)), ("summary", "One\r\n\r\nTwo <b>")))).Values;
        Assert.Equal("registered", alone["state"]);
        Assert.Equal(Day(-1), alone["letterDate"]);
        Assert.Equal("<p>One</p><p>Two &lt;b&gt;</p>", alone["body"]);
        Assert.Equal(("Normal", "Internal", "OfficialLetter", "false", ""), (alone["priority"], alone["confidentialityLevel"], alone["receiptChannel"], alone["responseRequired"], alone["responseDueDate"]));
        Assert.Equal("referred", (await Compute("dcc-register-incoming", "v", Incoming(("partyId", "4"), ("received", Day(-1)), ("ownerId", "3")))).Values["state"]);
        Assert.Contains("different organisation", (await Compute("dcc-register-incoming", "v", Incoming(("partyId", "4"), ("parentParty", "5"), ("received", Day(-1))))).Refusal);
        Assert.Contains("(L-1:", (await Compute("dcc-register-incoming", "v", Incoming(("partyId", "4"), ("sameFound", "true"), ("sameNumber", "L-1"), ("sameId", "9"), ("received", Day(-1))))).Refusal);
    }

    [Fact]
    public void The_scan_is_a_required_file_of_its_own_and_is_kept_as_the_official_original()
    {
        var fields = ShippedDefinitions.Payload("form", "dcc-register-incoming")["fields"]!.AsArray().Select(f => f!.AsObject()).ToDictionary(f => (string)f["name"]!);
        Assert.True((bool?)fields["original"]["required"]);
        Assert.NotEqual(true, (bool?)fields["files"]["required"]);
        var scan = Step("dcc-register-incoming", "scan")["parameters"]!;
        Assert.Equal(("original", "Original", true, true), ((string?)scan["file"], (string?)scan["role"], (bool)scan["official"]!, (bool)scan["hash"]!));
        Assert.Equal(("files", "Attachment", 9), ((string?)Step("dcc-register-incoming", "files")["parameters"]!["file"], (string?)Step("dcc-register-incoming", "files")["parameters"]!["role"], (int)Step("dcc-register-incoming", "files")["parameters"]!["maxFiles"]!));
        Assert.True(Steps("dcc-register-incoming").Count <= StepsAction.MaxSteps);
    }

    // ---------------------------------------------------------------- writing a letter
    private static Dictionary<string, string?> Draft(params (string Key, string? Value)[] changes) => With(new(StringComparer.Ordinal)
    {
        ["letterType"] = "Internal", ["subject"] = "Shift plan", ["toCount"] = "1", ["ccCount"] = "0", ["bccCount"] = "0", ["toNames"] = "Bo Ray", ["toFirst"] = "2", ["approverIds"] = "8",
    }, changes);

    [Fact]
    public async Task A_draft_takes_the_defaults_and_only_an_outgoing_letter_always_needs_approval()
    {
        var (refusal, inside) = await Compute("letter-compose-check", "v", Draft());
        Assert.Null(refusal);
        Assert.Equal(("Internal", "Normal", "Internal", "false", "", "Bo Ray", "2"), (inside["letterType"], inside["priority"], inside["confidentialityLevel"], inside["approvalRequired"], inside["approverUserIds"], inside["receiver"], inside["receiverEmployeeId"]));
        var outside = (await Compute("letter-compose-check", "v", Draft(("letterType", "Outgoing"), ("externalReceiver", " Acme "), ("correspondentPartyId", "4")))).Values;
        Assert.Equal(("true", "8", "Acme", "", "4"), (outside["approvalRequired"], outside["approverUserIds"], outside["receiver"], outside["receiverEmployeeId"], outside["correspondentPartyId"]));
    }

    [Theory]
    [InlineData("letterType", "Incoming", "Only internal and outgoing letters use this form.")]
    [InlineData("toCount", "501", "A letter can have at most 500 recipients.")]
    [InlineData("isReferral", "true", "A referral must be made from an existing letter.")]
    public async Task A_wrong_draft_is_refused_with_the_reason(string field, string value, string reason)
        => Assert.Equal(reason, (await Compute("letter-compose-check", "v", Draft((field, value)))).Refusal);

    [Theory]
    [InlineData("Public", "Public", true)]
    [InlineData("Internal", "Public", false)]
    [InlineData("Internal", null, true)]   // no level is Internal
    [InlineData("Confidential", "Internal", false)]
    [InlineData("Restricted", "HighlyConfidential", true)]
    [InlineData("HighlyConfidential", "Restricted", false)]
    public async Task A_reply_is_never_less_restricted_than_the_letter_it_answers(string parent, string? own, bool allowed)
    {
        var refusal = (await Compute("letter-compose-check", "v", Draft(("parentId", "5"), ("parentConfidentiality", parent), ("confidentialityLevel", own)))).Refusal;
        var level = parent == "HighlyConfidential" ? "Highly confidential" : parent;
        Assert.Equal(allowed ? null : $"A reply cannot be less restricted than the original letter ({level}).", refusal);
    }

    [Fact]
    public async Task A_referral_takes_the_subject_of_its_letter_and_needs_no_approval()
    {
        var values = (await Compute("letter-compose-check", "v", Draft(("isReferral", "true"), ("approvalRequired", "true"), ("parentId", "5"), ("parentSubject", "Pump data"), ("parentConfidentiality", "Internal")))).Values;
        Assert.Equal(("true", "Pump data", "Instruction", "false"), (values["isReferral"], values["subject"], values["category"], values["approvalRequired"]));
    }

    [Fact]
    public void Submitting_checks_before_it_stores_and_everything_is_one_transaction()
    {
        Assert.Equal(["check", "ready", "store", "submitted", "sent"], Steps("letter-compose-submit").Select(s => (string?)s!["as"]));
        foreach (var action in new[] { "letter-compose-save", "letter-compose-submit", "dcc-register-incoming" })
            Assert.NotEqual(false, (bool?)ShippedDefinitions.Payload("action", action)["parameters"]!["transaction"]);
    }

    // ---------------------------------------------------------------- numbers, reminders, archive
    [Fact]
    public void An_incoming_letter_with_a_way_of_receipt_has_the_number_of_the_register()
    {
        var number = ModelRecords.Parse("correspondence", "letter", ShippedDefinitions.Payload("model", "correspondence.letter").ToJsonString()).Field("letter-number")!;
        Assert.Contains("-IN-{jyyyy:received-date}-", number.NumberingOf(new Dictionary<string, object?> { ["letter-type"] = "Incoming", ["receipt-channel"] = "Hand" }));
        Assert.Equal(number.Numbering, number.NumberingOf(new Dictionary<string, object?> { ["letter-type"] = "Incoming", ["receipt-channel"] = null }));
        Assert.Equal(number.Numbering, number.NumberingOf(new Dictionary<string, object?> { ["letter-type"] = "Outgoing" }));
    }

    [Theory]
    [InlineData("correspondence.letter", "response-overdue")]
    [InlineData("correspondence.letter-referral", "referral-overdue")]
    public void The_reminders_run_daily_only_when_the_setting_is_on(string model, string name)
    {
        var parts = model.Split('.');
        var reminder = Assert.Single(ModelRecords.Parse(parts[0], parts[1], ShippedDefinitions.Payload("model", model).ToJsonString()).Reminders!);
        Assert.Equal((name, "LetterReminders:Enabled"), (reminder.Name, reminder.DailySetting));
        var settings = File.ReadAllText(Path.Combine(SupportedReleases.RepoRoot(), "PEMS.Web", "appsettings.json"));
        Assert.DoesNotContain("LetterReminders", settings);   // off unless an installation turns it on
    }

    [Fact]
    public void A_reminder_says_how_many_days_the_answer_is_late()
    {
        var reminder = Assert.Single(ModelRecords.Parse("correspondence", "letter", ShippedDefinitions.Payload("model", "correspondence.letter").ToJsonString()).Reminders!);
        var row = new Dictionary<string, object?> { ["id"] = 3, ["letter-number"] = "L-1", ["subject"] = "Pump", ["response-due-date"] = new DateTime(2026, 12, 20) };
        var english = CultureInfo.GetCultureInfo("en");
        Assert.Equal("L-1 - Pump: 4 day(s) overdue since 2026-12-20", RecordReminders.Fill(reminder.Message.Resolve(english), RecordReminders.WithShown(reminder, row, new DateTime(2026, 12, 24, 7, 0, 0)), english));
    }

    [Theory]
    [InlineData("correspondence.tag", "cartable-tag-row")]
    [InlineData("correspondence.contact-group", "cartable-group-row")]
    public void An_edit_form_opens_only_for_a_row_the_user_may_change(string model, string source)
    {
        Assert.Equal("edit", (string?)ShippedDefinitions.Payload("data-source", source)["parameters"]!["gate"]);
        Assert.NotNull(Section("model", model, "access")["gates"]!["edit"]);
    }

    [Fact]
    public void A_personal_reminder_is_hidden_when_its_letter_is()
        => Assert.All(Section("model", "correspondence.letter-reminder", "access")["rowAccess"]!["rules"]!.AsArray(), r => Assert.Equal("letter", (string?)r!["from"]));

    [Fact]
    public void Sending_the_reminders_by_hand_runs_the_same_reminders_for_an_administrator()
    {
        var action = ShippedDefinitions.Payload("action", "letter-send-reminders");
        Assert.Equal(RemindersRunAction.HandlerKey, (string?)action["handler"]);
        Assert.Equal(["SystemAdmin"], action["roles"]!.AsArray().Select(r => (string?)r));
        // SCRUM-1385: the message tells the two kinds apart, and both run at the old time of day
        Assert.Contains("{referrals} referral, {responses} response", (string?)action["success"]!["en"]);
        var run = new RemindersRunAction(null!);
        Assert.Empty(run.ValidateParameters(action["parameters"]!.AsObject()));
        Assert.Equal(["sent", "referrals", "responses"], run.ReturnedKeys(action["parameters"]!.AsObject())!);
        foreach (var model in action["parameters"]!["recordTypes"]!.AsObject().Select(p => (string)p.Value!))
            Assert.All(RecordReminders.Parse(ShippedDefinitions.ContainerPayload("model", model)["reminders"], "/")!, r => Assert.Equal(new TimeSpan(7, 30, 0), r.Time));
    }

    [Fact]
    public void An_old_letter_is_archived_by_its_flow_after_the_years_of_the_setting()
    {
        var flow = ModelFlow.Parse("correspondence.letter", ShippedDefinitions.Payload("workflow", "correspondence.letter").ToJsonString())!;
        var timer = Assert.Single(flow.Timers);
        Assert.Equal(("LetterReminders:AutoArchiveAfterYears", "years", "archive"), (timer.AgeSetting, timer.AgeUnit, timer.Transition));
        Assert.Contains("param:cutoff", timer.Where!.ToJsonString());
        Assert.DoesNotContain("Draft", timer.Where!["status"]!.ToJsonString());
        Assert.DoesNotContain("PendingApproval", timer.Where!["status"]!.ToJsonString());
    }

    /// <summary>A condition word the engine does not know is refused only when the row is read, so every condition of the flow and of the reminders is checked here.</summary>
    [Theory]
    [InlineData("flow", "correspondence.letter")]
    [InlineData("model", "correspondence.letter-referral")]
    public void Every_condition_on_rows_is_one_the_engine_knows(string kind, string key)
    {
        var wrong = new List<string>();
        void Walk(JsonNode? node)
        {
            if (node is JsonObject o)
                foreach (var (name, value) in o)
                {
                    if (name == "where" && o["entity"] is null && !RecordFilter.IsWhere(value)) wrong.Add(value!.ToJsonString());   // a condition on a platform table names its properties and is checked with the where around it
                    Walk(value);
                }
            else if (node is JsonArray a) foreach (var item in a) Walk(item);
        }
        Walk(ShippedDefinitions.ContainerPayload(kind, key));
        Assert.Empty(wrong);
    }

    // ---------------------------------------------------------------- organisations and the outside readers
    [Fact]
    public void A_vendor_is_an_organisation_letters_can_name()
    {
        var follows = Section("model", "correspondence.party", "storage")["follows"]!;
        Assert.Equal(("vendor", "Vendor"), ((string?)follows["field"], (string?)follows["values"]!["party-type"]));
        var vendor = ShippedDefinitions.Payload("model", "correspondence.party")["fields"]!.AsArray().Single(f => (string?)f!["slug"] == "vendor")!;
        Assert.Equal("supply.vendor", (string?)vendor["target"]);   // the field says which rows are followed
    }

    [Fact]
    public void The_letters_of_a_requisition_are_a_source_of_the_letter_model()
    {
        var source = ShippedDefinitions.Payload("data-source", "mr-letters");
        Assert.Equal(("record", "MaterialRequisition.View", "correspondence.letter"), ((string?)source["provider"], (string?)source["permission"], (string?)source["parameters"]!["recordType"]));
    }

    [Fact]
    public void No_definition_calls_an_operation_of_the_letters_any_more()
    {
        string[] gone = ["LetterDetail", "LetterPage", "LetterCompose", "LetterRef", "LetterTemplate", "Letter", "Cartable", "Tag", "ContactGroup"];
        var offenders = new List<string>();
        void Walk(string at, JsonNode? node)
        {
            if (node is JsonObject o)
            {
                if ((string?)(o["model"] as JsonValue)?.ToString() is { } model && o["action"] is JsonValue && gone.Contains(model)) offenders.Add(at + ": " + model + "." + o["action"]);
                foreach (var p in o) Walk(at, p.Value);
            }
            else if (node is JsonArray a) foreach (var item in a) Walk(at, item);
        }
        foreach (var kind in new[] { "data-source", "action" })
            foreach (var definition in ShippedDefinitions.All(kind)) Walk(definition.Key, definition.Envelope["payload"]);
        Assert.Empty(offenders);
    }
}
