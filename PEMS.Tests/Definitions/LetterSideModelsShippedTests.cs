using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1080: letter tags, contact groups, cartable delegations and personal reminders are models over their own tables; what LetterTagTreeService, TagService, LetterContactService,
/// LetterDelegationService and LetterPersonalReminderService checked is data of the shipped models. The cases are those of the deleted service tests.
/// </summary>
public sealed class LetterSideModelsShippedTests
{
    private static readonly DateTime Now = new(2026, 10, 24, 9, 30, 0);

    private static RecordType Type(string slug) => ModelRecords.Parse("correspondence", slug, ShippedDefinitions.Payload("model", "correspondence." + slug));

    private static Dictionary<string, object?> Row(params (string Key, object? Value)[] values) => values.ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);

    /// <summary>The English text of the first rule of <paramref name="on"/> (null = every save) that refuses the row, or null; <paramref name="count"/> is the answer of every count.</summary>
    private static string? Refusal(string slug, Dictionary<string, object?> row, string? on = "create", string? counted = null, int count = 0, Dictionary<string, object?>? parent = null, string lookup = "parentTag")
    {
        var rules = Type(slug).Rules!.Where(r => on == "delete" ? r.On == "delete" : r.On != "delete").ToList();
        var counts = rules.Where(r => r.Counts.Count > 0).ToDictionary(r => r,
            r => (IReadOnlyDictionary<string, object?>)r.Counts.ToDictionary(c => c.Name, c => (object?)(c.Name == counted ? count : 0), StringComparer.Ordinal));
        var lookups = rules.Where(r => r.Lookups.Count > 0).ToDictionary(r => r, _ => (IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>)(parent is null
            ? new Dictionary<string, IReadOnlyDictionary<string, object?>>() : new Dictionary<string, IReadOnlyDictionary<string, object?>> { [lookup] = parent }));
        var broken = RecordRules.Broken(rules, row, new Dictionary<string, IReadOnlyDictionary<string, object?>>(), counts, Now, lookups, on == "update" ? row : null);
        return broken is null ? null : RecordRules.MessageOf(broken).Resolve(CultureInfo.GetCultureInfo("en"));
    }

    private static string GateSql(string slug, string gate, params string[] permissions)
    {
        var plain = Type(slug);
        Assert.Empty(ModelAdoptions.Register(plain, new EntityCatalog(), new Microsoft.EntityFrameworkCore.ModelBuilder().FinalizeModel()));   // the columns of the adopted table, as at start
        var type = plain with { RowBound = new RowAccessBound(new HashSet<string>(permissions, StringComparer.Ordinal), new Dictionary<string, AdoptedTable?>()) };
        return RecordGates.Sql(type, gate, "sara", _ => "@p");
    }

    private static JsonObject Action(string key) => ShippedDefinitions.Payload("action", key);

    private static JsonObject Source(string key) => ShippedDefinitions.Payload("data-source", key);

    // ---------- tags ----------

    [Fact]
    public void A_parent_tag_must_be_active_and_of_the_same_scope()
    {
        Assert.Null(Refusal("tag", Row(("name", "Root"))));
        Assert.Null(Refusal("tag", Row(("name", "a"), ("parent", 1)), parent: Row(("is-active", true), ("owner", null))));
        Assert.Null(Refusal("tag", Row(("name", "mine"), ("parent", 1), ("owner", 7)), parent: Row(("is-active", true), ("owner", null))));   // personal under organizational
        Assert.Null(Refusal("tag", Row(("name", "mine"), ("parent", 1), ("owner", 7)), parent: Row(("is-active", true), ("owner", 7))));
        Assert.Equal("The parent tag does not exist or is inactive.", Refusal("tag", Row(("name", "a"), ("parent", 99))));
        Assert.Equal("The parent tag does not exist or is inactive.", Refusal("tag", Row(("name", "a"), ("parent", 1)), parent: Row(("is-active", false), ("owner", null))));
        const string scope = "An organizational tag cannot sit under a personal tag, and personal tags cannot sit under another person's tag.";
        Assert.Equal(scope, Refusal("tag", Row(("name", "org"), ("parent", 5)), parent: Row(("is-active", true), ("owner", 7))));
        Assert.Equal(scope, Refusal("tag", Row(("name", "b"), ("parent", 5), ("owner", 8)), parent: Row(("is-active", true), ("owner", 7))));
    }

    [Fact]
    public void A_tag_tree_has_four_levels_no_cycle_and_a_name_once_per_place()
    {
        var type = Type("tag");
        Assert.Empty(RecordTrees.Problems(type));
        var parent = ShippedDefinitions.Payload("model", "correspondence.tag")["fields"]!.AsArray().Single(f => f!["slug"]!.GetValue<string>() == "parent")!;
        Assert.True(parent["tree"]!.GetValue<bool>());
        Assert.Equal(4, parent["maxDepth"]!.GetValue<int>());
        Assert.Equal(["name", "parent", "owner"], type.UniqueRules!.Single()["fields"]!.AsArray().Select(f => f!.GetValue<string>()));
        Assert.Equal("secondary", type.Field("color")!.Default!.GetValue<string>());
    }

    [Fact]
    public void A_tag_with_active_sub_tags_is_not_deleted()
    {
        Assert.Equal("Remove or move the sub-tags first.", Refusal("tag", Row(("name", "a")), "delete", "children", 1));
        Assert.Null(Refusal("tag", Row(("name", "a")), "delete"));
        Assert.Null(Refusal("tag", Row(("name", "a")), "update", "children", 1));   // a save does not ask
    }

    [Theory]
    [InlineData("tag")]
    [InlineData("contact-group")]
    public void A_personal_row_is_changed_by_its_owner_and_a_shared_one_with_the_approve_right(string slug)
    {
        Assert.NotEqual(GateSql(slug, "shared", "Correspondence.Approve"), GateSql(slug, "shared"));
        Assert.Equal("1 = 0", GateSql(slug, "shared").Trim('(', ')'));
        Assert.DoesNotContain("1 = 0", GateSql(slug, "own"), StringComparison.Ordinal);
        Assert.Contains("1 = 0", GateSql(slug, "edit"), StringComparison.Ordinal);   // only the owner's branch is left
        Assert.DoesNotContain("1 = 0", GateSql(slug, "edit", "Correspondence.Approve"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("cartable-tag-save")]
    [InlineData("cartable-group-save")]
    public void A_shared_row_is_created_with_the_approve_right_only_and_a_personal_one_belongs_to_the_user(string action)
    {
        var steps = Action(action)["parameters"]!["steps"]!.AsArray();
        Assert.Equal(["personal", "shared", "changed"], steps.Select(s => s!["as"]!.GetValue<string>()));
        Assert.Equal("$userId", steps[0]!["parameters"]!["defaults"]!["owner"]!.GetValue<string>());
        Assert.Null(steps[1]!["parameters"]!["defaults"]!["owner"]);
        Assert.Equal("!hasPermission('Correspondence.Approve')", steps[1]!["parameters"]!["deny"]![0]!["when"]!.GetValue<string>());
        Assert.Equal("edit", steps[2]!["parameters"]!["gate"]!.GetValue<string>());
        // exactly one of the three runs
        foreach (var (id, personal, runs) in new[] { ("", "true", "personal"), ("", "false", "shared"), ("", "", "shared"), ("4", "true", "changed"), ("4", "", "changed") })
        {
            var ctx = new ExpressionContext(new Dictionary<string, object?> { ["values"] = Row(("id", id), ("personal", personal)) }, Now);
            Assert.Equal([runs], steps.Where(s => ExpressionCompiler.Compile(s!["when"]!.GetValue<string>(), ["values"]).EvaluateCondition(ctx)).Select(s => s!["as"]!.GetValue<string>()));
        }
    }

    // ---------- contact groups ----------

    [Fact]
    public void A_group_needs_a_member_and_a_user_keeps_at_most_fifty()
    {
        Assert.Equal("Add at least one member.", Refusal("contact-group", Row(("name", "G"), ("employees", ""), ("parties", null))));
        Assert.Null(Refusal("contact-group", Row(("name", "G"), ("employees", "2,3"))));
        Assert.Null(Refusal("contact-group", Row(("name", "G"), ("parties", "1"))));
        Assert.Equal("You can keep at most 50 personal groups.", Refusal("contact-group", Row(("name", "G"), ("owner", 1), ("employees", "2")), counted: "mine", count: 50));
        Assert.Null(Refusal("contact-group", Row(("name", "G"), ("owner", 1), ("employees", "2")), counted: "mine", count: 49));
        Assert.Null(Refusal("contact-group", Row(("name", "G"), ("owner", 1), ("employees", "2")), "update", "mine", 50));
        Assert.Equal(["name", "owner"], Type("contact-group").UniqueRules!.Single()["fields"]!.AsArray().Select(f => f!.GetValue<string>()));
    }

    [Fact]
    public void The_members_are_two_link_lists_over_one_table()
    {
        var adopt = ModelAdoption.Parse(ShippedDefinitions.Payload("model", "correspondence.contact-group")["adopt"]);
        Assert.NotNull(adopt);
        var columns = ShippedDefinitions.Payload("model", "correspondence.contact-group")["adopt"]!["columns"]!;
        foreach (var (field, value, target) in new[] { ("employees", "EmployeeId", "entity:Employee"), ("parties", "CorrespondentPartyId", "entity:CorrespondentParty") })
        {
            var links = AdoptedLinks.Parse(columns[field]);
            Assert.NotNull(links);
            Assert.Equal((value, target, 200), (links.Value, links.Target, links.Max));
        }
    }

    // ---------- delegations ----------

    private static Dictionary<string, object?> Span(int from, int to, int delegator = 1, int @delegate = 2)
        => Row(("delegator", delegator), ("delegate", @delegate), ("from-date", Now.Date.AddDays(from)), ("to-date", Now.Date.AddDays(to)), ("active", true));

    [Theory]
    [InlineData(0, 2, 1, "You cannot delegate to yourself.")]
    [InlineData(3, 0, 2, "The end date is before the start date.")]
    [InlineData(-5, -1, 2, "The delegation has already ended.")]
    [InlineData(0, 400, 2, "A delegation can last at most 180 days.")]
    [InlineData(0, 181, 2, "A delegation can last at most 180 days.")]
    [InlineData(0, 180, 2, null)]
    [InlineData(0, 5, 2, null)]
    [InlineData(-3, 0, 2, null)]   // ends today
    public void A_delegation_is_checked_as_LetterDelegationRules_did(int from, int to, int @delegate, string? refusal)
        => Assert.Equal(refusal, Refusal("delegation", Span(from, to, 1, @delegate)));

    [Fact]
    public void An_overlapping_delegation_is_refused_in_both_directions()
    {
        Assert.Equal("You already delegated to this person in an overlapping period.", Refusal("delegation", Span(0, 5), counted: "same", count: 1));
        Assert.Equal("That person has delegated to you in an overlapping period.", Refusal("delegation", Span(0, 5), counted: "back", count: 1));
        // the periods overlap when each starts before the other ends; a revoked one does not count; the way back swaps the two people
        var counts = Type("delegation").Rules!.SelectMany(r => r.Counts).ToDictionary(c => c.Name);
        foreach (var c in counts.Values)
            Assert.Equal("""{"active":true,"from-date":{"lte":"param:to-date"},"to-date":{"gte":"param:from-date"}}""", c.Where!.ToJsonString());
        Assert.Equal("""{"delegator":"delegator","delegate":"delegate"}""", counts["same"].Match!.ToJsonString());
        Assert.Equal("""{"delegator":"delegate","delegate":"delegator"}""", counts["back"].Match!.ToJsonString());
    }

    [Theory]
    [InlineData(0, 3, true, true)]
    [InlineData(-3, 0, true, true)]
    [InlineData(1, 3, true, false)]
    [InlineData(-3, -1, true, false)]
    [InlineData(0, 3, false, false)]
    public void A_delegation_is_effective_inside_its_days_while_active(int from, int to, bool active, bool effective)
    {
        foreach (var key in new[] { "cartable-delegations-given", "cartable-delegations-received" })
        {
            var expression = Source(key)["parameters"]!["computed"]!.AsArray().Single(c => c!["name"]!.GetValue<string>() == "isEffectiveNow")!["expression"]!.GetValue<string>();
            var row = RecordRules.Shown(Row(("active", active), ("from-date", Now.Date.AddDays(from)), ("to-date", Now.Date.AddDays(to))));
            Assert.Equal(effective, ExpressionCompiler.Compile(expression, ["row"]).EvaluateCondition(new ExpressionContext(new Dictionary<string, object?> { ["row"] = row }, Now)));
        }
    }

    [Fact]
    public void Only_the_delegator_revokes_an_active_delegation_and_the_delegate_is_told_of_a_new_one()
    {
        var gate = Type("delegation").Gates!.Gates["revoke"];
        Assert.Equal("""{"delegator":"$userId","active":true}""", gate.Where!.ToJsonString());
        var revoke = Action("cartable-delegation-revoke")["parameters"]!["steps"]![0]!;
        Assert.Equal("revoke", revoke["parameters"]!["gate"]!.GetValue<string>());
        Assert.Equal("$now", revoke["parameters"]!["defaults"]!["revoked-at"]!.GetValue<string>());

        var notify = Action("cartable-delegation-create")["parameters"]!["after"]![0]!.AsObject();
        Assert.Equal([2], RecordNotify.UserIds(notify, Span(0, 5)));
    }

    // ---------- reminders ----------

    [Fact]
    public void A_reminder_is_in_the_future_within_two_years_on_a_letter_the_user_sees()
    {
        var letter = Row(("is-active", true));
        string? Of(DateTime at, Dictionary<string, object?>? seen, string? counted = null, int count = 0, string on = "create")
            => Refusal("letter-reminder", Row(("letter", 5), ("owner", 2), ("remind-at", at)), on, counted, count, seen, "letter");
        Assert.Null(Of(Now.AddMinutes(30), letter));
        Assert.Equal("Choose a time in the future.", Of(Now.AddDays(-1), letter));
        Assert.Equal("Choose a time in the future.", Of(Now.AddMinutes(-5), letter));   // earlier the same day
        Assert.Null(Of(Now, letter));   // the minute picked may just have begun
        Assert.Equal("A reminder can be at most two years ahead.", Of(Now.AddYears(2).AddMinutes(1), letter));
        Assert.Null(Of(Now.AddYears(2), letter));   // SCRUM-1385: two calendar years, whatever their days
        Assert.Equal("The letter was not found or you may not view it.", Of(Now.AddMinutes(30), null));
        Assert.Equal("The letter was not found or you may not view it.", Of(Now.AddMinutes(30), Row(("is-active", false))));
        Assert.Equal("You can keep at most 200 open reminders.", Of(Now.AddMinutes(30), letter, "open", 200));
        Assert.Null(Of(Now.AddDays(-1), letter, on: "update"));   // completing a due reminder is no new time
        // the letter is read under its own row rules before the reminder is kept
        var steps = Action("cartable-reminder-add")["parameters"]!["steps"]!.AsArray();
        Assert.Equal(("record.read", "correspondence.letter"), (steps[0]!["handler"]!.GetValue<string>(), steps[0]!["parameters"]!["recordType"]!.GetValue<string>()));
    }

    [Fact]
    public void A_due_reminder_tells_its_owner_once_with_the_note_when_there_is_one()
    {
        var reminders = Type("letter-reminder").Reminders!;
        Assert.All(reminders, r => Assert.Equal(("remind-at", "notified-at"), (r.At, r.Stamp)));
        Assert.All(reminders, r => Assert.Equal("""{"is-done":false}""", r.Where!.ToJsonString()));
        var rows = new[]
        {
            Row(("id", 1), ("owner", 2), ("letter", 5), ("note", "call back"), ("letter.letter-number", "L-5"), ("letter.subject", "Pumps")),
            Row(("id", 2), ("owner", 3), ("letter", 6), ("note", null), ("letter.letter-number", "L-6"), ("letter.subject", "Valves")),
        };
        var noted = reminders.Single(r => r.Name == "due-with-note");
        var plain = reminders.Single(r => r.Name == "due");
        Assert.Equal([(1, "#2")], RecordReminders.Due(noted, rows, Now));
        Assert.Equal([(2, "#3")], RecordReminders.Due(plain, rows, Now));
        var en = CultureInfo.GetCultureInfo("en");
        Assert.Equal("L-5 - Pumps — call back", RecordReminders.Fill(noted.Message.Resolve(en), rows[0], en));
        Assert.Equal("L-6 - Valves", RecordReminders.Fill(plain.Message.Resolve(en), rows[1], en));
        Assert.Equal("/Letter/Details/5", RecordReminders.Fill(noted.Url, rows[0], en, escape: true));
    }

    // ---------- all of them ----------

    [Fact]
    public void Everybody_sees_only_shared_rows_and_their_own()
    {
        foreach (var (slug, owner) in new[] { ("tag", "owner"), ("contact-group", "owner"), ("letter-reminder", "owner"), ("delegation", "delegator") })
        {
            var access = ShippedDefinitions.Payload("model", "correspondence." + slug)["rowAccess"]!;
            Assert.Equal("none", access["default"]!.GetValue<string>());
            Assert.Contains(access["rules"]!.AsArray(), r => r!["where"]![owner]?.ToString() == "$userId");
        }
    }

    [Fact]
    public void No_shipped_definition_calls_a_deleted_operation()
    {
        var text = string.Concat(new[] { "correspondence" }.Select(k => ShippedDefinitions.ContainerText("module", k)));
        foreach (var gone in new[] { "SaveTag", "DeleteTag", "CreateDelegation", "SaveGroup", "AddReminder", "Cartable/Tag", "Cartable/Group", "Cartable/Delegations", "Cartable/Reminders", "correspondence.create-tag", "correspondence.delete-tag" })
            Assert.DoesNotContain(gone, text, StringComparison.Ordinal);
    }
}
