using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1082: the letter page, its conversation and the letter list are sources of the letter model; the cases are those of the deleted read operations (LetterDetail, LetterPage).</summary>
public sealed class LetterReadsShippedTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 9, 0, 0);

    private static JsonObject Source(string key) => ShippedDefinitions.Payload("data-source", key);

    private static Dictionary<string, object?> Shown(string source, Dictionary<string, object?> row, int userId = 1, bool approver = false, string culture = "en", string? openId = null)
    {
        var computed = new JsonArray(Source(source)["parameters"]!["computed"]!.AsArray().Where(c => c!["param"] is null).Select(c => c!.DeepClone()).ToArray());
        if (openId is not null) row["openId"] = openId;
        RecordReadColumns.FillComputed([row], computed, new Dictionary<string, object?> { ["id"] = userId, ["roles"] = Array.Empty<string>() }, approver ? ["Correspondence.Approve"] : [], Now, culture);
        return row;
    }

    private static Dictionary<string, object?> Letter(string status, string type = "Outgoing", int author = 1, params (string Key, object? Value)[] more)
    {
        var row = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = 7, ["status"] = status, ["letter-type"] = type, ["registered-by"] = author, ["answers"] = 0, ["firstPending"] = null, ["myStep"] = null, ["signed-by"] = null,
            ["response-required"] = false, ["response-due-date"] = null, ["return-reason"] = null, ["reject-reason"] = null,
        };
        foreach (var (key, value) in more) row[key] = value;
        return row;
    }

    [Theory]
    [InlineData("Draft", "Outgoing", true, false, "canEdit canSubmit canSign canResponse canAudit")]
    [InlineData("ReturnedForRevision", "Outgoing", true, false, "canEdit canResubmit canReplyRefer canSign canResponse canAudit")]
    [InlineData("Approved", "Internal", true, false, "canSend canReplyRefer canSign canResponse canAudit")]
    [InlineData("Approved", "Outgoing", false, true, "canIssue canReplyRefer canSign canResponse canAudit")]
    [InlineData("Approved", "Internal", false, true, "canReplyRefer canSign canResponse canAudit")]
    [InlineData("PendingApproval", "Outgoing", false, true, "canApprove canSign canResponse canAudit")]
    [InlineData("PendingApproval", "Outgoing", false, false, "canSign")]
    [InlineData("Issued", "Outgoing", false, true, "canArchive canClose canReplyRefer canSign canResponse canAudit")]
    [InlineData("Closed", "Outgoing", true, false, "canArchive canReplyRefer canSign canAudit")]
    [InlineData("Rejected", "Outgoing", true, false, "canSign canAudit")]
    [InlineData("Sent", "Internal", false, false, "canReplyRefer canSign")]
    public void The_head_says_what_the_reader_may_do(string status, string type, bool author, bool approver, string expected)
    {
        foreach (var source in new[] { "letter-head", "letter-head-actions" })
        {
            var row = Shown(source, Letter(status, type, author ? 1 : 2), approver: approver);
            Assert.Equal(expected.Split(' ').Order(StringComparer.Ordinal), row.Where(c => c.Key.StartsWith("can", StringComparison.Ordinal) && c.Value is true).Select(c => c.Key).Order(StringComparer.Ordinal));
        }
    }

    [Theory]
    [InlineData(2, 2, true)]
    [InlineData(3, 2, false)]     // a later step waits for the first open one
    [InlineData(null, 2, false)]
    public void Only_the_approver_of_the_first_open_step_may_approve(int? mine, int first, bool may)
        => Assert.Equal(may, Shown("letter-head", Letter("PendingApproval", author: 2, more: [("myStep", mine), ("firstPending", first)]))["canApprove"]);

    [Theory]
    [InlineData("Issued", "2026-12-23T00:00:00", 0, true)]
    [InlineData("Issued", "2026-12-24T00:00:00", 0, false)]   // due today is not late
    [InlineData("Issued", "2026-12-23T00:00:00", 1, false)]
    [InlineData("Closed", "2026-12-23T00:00:00", 0, false)]
    [InlineData("Issued", null, 0, false)]
    public void An_answer_is_late_after_its_day_while_nobody_answered(string status, string? due, int answers, bool late)
    {
        var letter = Letter(status, more: [("response-required", true), ("response-due-date", due), ("answers", answers)]);
        Assert.Equal(late, Shown("letter-head", letter)["responseOverdue"]);
        Assert.Equal(late, Shown("letter-list", InList(letter))["responseOverdue"]);
    }

    [Fact]
    public void A_returned_letter_shows_who_returned_it_when_and_why()
    {
        (string, object?)[] facts = [("returnedBy", "Sara Ahmadi"), ("returned-date", "2026-12-20T14:05:33"), ("return-reason", "Wrong date")];
        Assert.Equal("Sara Ahmadi · 2026-12-20 14:05 · Wrong date", Shown("letter-head", Letter("ReturnedForRevision", more: facts))["returnReason"]);
        Assert.Null(Shown("letter-head", Letter("Draft", more: facts))["returnReason"]);   // only while it waits for the author
    }

    [Fact]
    public void Opening_a_letter_is_recorded_by_the_page_and_not_by_its_action_bar()
    {
        Assert.Equal("letter-seen", (string?)Source("letter-head")["opened"]);
        Assert.Null(Source("letter-head-actions")["opened"]);
        var steps = ShippedDefinitions.Payload("action", "letter-seen")["parameters"]!["steps"]!.AsArray().Select(s => s!.AsObject()).ToList();
        Assert.Equal(["record.read", "record.save", "record.update-where", "record.update-where", "notification.read"], steps.Select(s => (string)s["handler"]!));
        Assert.All(steps.Where(s => (string)s["as"]! is "first" or "again" or "read"), s => Assert.Contains("'Approved'", (string)s["when"]!));   // before it is sent nobody has read it
        Assert.Null(steps[^1]["when"]);
    }

    private static Dictionary<string, object?> InList(Dictionary<string, object?> row, params (string Key, object? Value)[] more)
    {
        foreach (var name in new[] { "copied", "toMe", "notRead", "stars", "trashed", "lateReferrals" }) row.TryAdd(name, 0);
        foreach (var name in new[] { "sender", "receiver", "senderName", "nextReferralDue", "body", "created-at", "approved-date", "issued-date", "closed-date", "signed-date", "returned-date", "rejected-date", "lastReferred", "lastRead", "lastDone", "lastReview" }) row.TryAdd(name, null);
        foreach (var (key, value) in more) row[key] = value;
        return row;
    }

    [Theory]
    [InlineData("Incoming", 0, 0, "Vendor Co", null)]
    [InlineData("Outgoing", 0, 0, "Client", null)]
    [InlineData("Internal", 1, 1, "Vendor Co", "To")]
    [InlineData("Internal", 0, 1, "Vendor Co", "Cc")]
    public void A_letter_I_received_shows_its_sender_and_any_other_its_receiver(string type, int to, int copied, string shown, string? role)
    {
        var row = Shown("letter-list", InList(Letter("Sent", type), ("sender", "Vendor Co"), ("receiver", "Client"), ("toMe", to), ("copied", copied)));
        Assert.Equal(shown, row["senderReceiver"]);
        Assert.Equal(role, row["myRole"]);
    }

    [Theory]
    [InlineData("Sent", 1, true)]
    [InlineData("Approved", 1, false)]   // not sent yet
    [InlineData("Sent", 0, false)]
    public void Only_a_sent_letter_can_be_unread(string status, int notRead, bool unread) => Assert.Equal(unread, Shown("letter-list", InList(Letter(status), ("notRead", notRead)))["unread"]);

    [Fact]
    public void A_row_shows_the_next_due_day_the_last_activity_and_the_first_words()
    {
        var row = Shown("letter-list", InList(Letter("Sent"), ("nextReferralDue", "2026-12-30T00:00:00"), ("created-at", "2026-12-01T08:00:00"), ("issued-date", "2026-12-05T08:00:00"), ("lastDone", "2026-12-09T10:00:00"),
            ("body", "<p>Dear  <b>all</b>,</p><p>" + new string('x', 200) + "</p>"), ("lateReferrals", 1)));
        Assert.Equal("2026-12-30T00:00:00", row["responseDue"]);
        Assert.Equal("2026-12-09T10:00:00", row["lastActivity"]);
        Assert.StartsWith("Dear all, xxx", (string)row["snippet"]!, StringComparison.Ordinal);
        Assert.Equal(121, ((string)row["snippet"]!).Length);
        Assert.Equal("danger", row["rowTone"]);
        Assert.Equal("strikethrough", Shown("letter-list", InList(Letter("Sent"), ("trashed", 1), ("lateReferrals", 1)))["rowTone"]);
    }

    [Theory]
    [InlineData(null, "notExists")]
    [InlineData("inbox", "notExists,status,$or")]
    [InlineData("sent", "notExists,registered-by,status")]
    [InlineData("starred", "notExists,exists")]
    [InlineData("trash", "exists")]
    [InlineData("archive", "exists")]
    [InlineData("all", "notExists")]
    [InlineData("no-such-folder", "notExists")]
    public void A_folder_adds_its_own_conditions_and_hides_what_the_reader_put_away(string? folder, string parts)
    {
        var when = new JsonObject { ["$when"] = Source("letter-list")["parameters"]!["where"]!["$when"]!.DeepClone() };
        var applied = RecordWhereWhen.Apply(when, name => name == "folder" ? folder : null)!;
        Assert.Equal(parts.Split(',').Order(StringComparer.Ordinal), applied.Select(p => p.Key).Order(StringComparer.Ordinal));
        if (folder is "trash" or "archive") return;
        var state = applied["notExists"]!["expr"]!.GetValue<string>();
        Assert.Equal(folder == "all" ? "row.purged == true" : "row.trashed == true or row.purged == true or row.archived == true", state);
    }

    [Fact]
    public void The_filters_of_the_page_hold_together()
    {
        var where = Source("letter-list")["parameters"]!["where"]!.AsObject();
        Assert.True(RecordFilter.IsWhere(where));
        var asked = new Dictionary<string, string?> { ["folder"] = "inbox", ["unread"] = "true", ["hasAttachments"] = "false", ["tagId"] = "4", ["overdueResponse"] = "true" };
        var applied = RecordWhereWhen.Apply(where, asked.GetValueOrDefault)!;
        var text = applied.ToJsonString();
        foreach (var part in new[] { "letter-user-state", "letter-recipient", "letter-attachment", "letter-tag", "response-due-date" }) Assert.Contains(part, text, StringComparison.Ordinal);
        Assert.DoesNotContain("$when", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_folder_has_its_count_and_the_count_reads_what_the_list_reads()
    {
        var source = Source("letter-counts")["parameters"]!;
        var measures = source["measures"]!.AsArray().Select(m => m!.AsObject()).ToDictionary(m => (string)m["name"]!, m => m["where"]!.AsObject());
        Assert.Equal(["inbox", "inboxUnread", "shared", "sent", "drafts", "starred", "delegated", "archive", "trash", "all", "pendingApproval", "returnedForRevision", "approved", "referredToMe"], measures.Keys);
        Assert.All(measures.Values, w => Assert.True(RecordFilter.IsWhere(w, requireEntry: true)));
        var when = Source("letter-list")["parameters"]!["where"]!["$when"]!.AsArray().Select(w => w!.AsObject()).ToList();
        foreach (var folder in new[] { "trash", "archive", "all" })
            Assert.True(JsonNode.DeepEquals(when.Single(w => (string?)w["param"] == "folder" && (string?)w["equals"] == folder)["where"], measures[folder]));
    }

    [Theory]
    [InlineData("en", "Original · L-1 · this letter", "info", "7")]
    [InlineData("en", "Original · L-1", "neutral", "9")]
    [InlineData("fa", "نامه‌ی اصلی · L-1 · همین نامه", "info", "7")]
    public void The_conversation_marks_the_open_letter(string culture, string kind, string tone, string open)
    {
        var row = Shown("letter-conversation", new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = 7, ["letter-number"] = "L-1", ["letter-type"] = "Internal", ["sender"] = "Sara", ["senderName"] = "Sara Ahmadi", ["receiver"] = "x", ["is-referral"] = false, ["parent-letter"] = null,
            ["toNames"] = "Ali، Reza", ["ccNames"] = null, ["body"] = "<p>Hello</p>",
        }, culture: culture, openId: open);
        Assert.Equal((kind, tone), ((string)row["kind"]!, (string)row["tone"]!));
        Assert.Equal("→ Ali، Reza\nHello", row["text"]);
        Assert.Equal("Sara Ahmadi", row["from"]);
    }
}
