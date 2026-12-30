using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1080, SCRUM-1130: writing a letter, registering an incoming one, the reminders and the automatic archive, run on the shipped steps themselves.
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

    /// <summary>SCRUM-1249: what a writer always needs stands open, the rarely used recipients and the earlier messages fold away, and the buttons stay in sight.</summary>
    [Fact]
    public void Every_field_of_the_letter_form_stands_in_one_section_and_the_rare_ones_fold_away()
    {
        var form = ShippedDefinitions.Payload("form", "letter-compose");
        Assert.True((bool?)form["stickyActions"]);
        Assert.Equal("/p/letters?folder=Drafts", (string?)form["cancelUrl"]);
        Assert.Equal(["draft", "preview"], form["submitActions"]!.AsArray().Select(x => (string?)x!["key"]));
        Assert.Equal([("main", 8), ("aside", 4)], form["layout"]!["regions"]!.AsArray().Select(x => ((string)x!["key"]!, (int)x["span"]!)));
        var sections = form["sections"]!.AsArray().Select(x => x!.AsObject()).ToList();
        Assert.Equal([("sender", "main", "summary"), ("recipients", "main", "card"), ("recipients-extra", "main", "disclosure"), ("message", "main", "card"), ("thread-history", "main", "disclosure"),
            ("details", "aside", "card"), ("response", "aside", "card"), ("approval", "aside", "card")], sections.Select(x => ((string)x["key"]!, (string)x["region"]!, (string)x["presentation"]!)));
        string[] FieldsOf(string section) => sections.Single(x => (string?)x["key"] == section)["fields"]!.AsArray().Select(x => (string)x!).ToArray();
        Assert.Contains("attachments", FieldsOf("recipients"));
        Assert.Contains("bccEmployeeIds", FieldsOf("recipients-extra"));
        Assert.Equal(["parentThread"], FieldsOf("thread-history"));
        var fields = sections.SelectMany(x => FieldsOf((string)x["key"]!)).ToList();
        Assert.Superset(new HashSet<string> { "senderName", "toEmployeeIds", "subject", "letterType", "approvalRequired" }, fields.ToHashSet());
        Assert.Equal(fields.Count, fields.Distinct(StringComparer.Ordinal).Count());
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
    [InlineData("correspondence.letter")]
    [InlineData("correspondence.letter-referral")]
    public void The_reminders_run_daily_only_when_the_setting_is_on(string model)
    {
        var parts = model.Split('.');
        var reminder = Assert.Single(ModelRecords.Parse(parts[0], parts[1], ShippedDefinitions.Payload("model", model).ToJsonString()).Reminders!);
        Assert.Equal("LetterReminders:Enabled", reminder.DailySetting);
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
    public void Only_an_administrator_sends_the_reminders_by_hand_and_sees_how_many_of_each_kind()
    {
        var action = ShippedDefinitions.Payload("action", "letter-send-reminders");
        Assert.Equal(["SystemAdmin"], action["roles"]!.AsArray().Select(r => (string?)r));
        Assert.Equal(["sent", "referrals", "responses"], new RemindersRunAction(null!).ReturnedKeys(action["parameters"]!.AsObject())!);   // SCRUM-1385: the message tells the two kinds apart
    }

    [Fact]
    public void An_old_letter_is_archived_by_its_flow_after_the_years_of_the_setting()
    {
        var flow = ModelFlow.Parse("correspondence.letter", ShippedDefinitions.Payload("flow", "correspondence.letter").ToJsonString())!;
        var timer = Assert.Single(flow.Timers);
        Assert.Equal(("LetterReminders:AutoArchiveAfterYears", "years", "archive"), (timer.AgeSetting, timer.AgeUnit, timer.Transition));
        Assert.Contains("param:cutoff", timer.Where!.ToJsonString());
        Assert.DoesNotContain("Draft", timer.Where!["status"]!.ToJsonString());
        Assert.DoesNotContain("PendingApproval", timer.Where!["status"]!.ToJsonString());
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
}
