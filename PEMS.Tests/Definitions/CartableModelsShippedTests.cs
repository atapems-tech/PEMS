using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1080: the shipped models correspondence.routing-rule and correspondence.cartable-setting keep what LetterRoutingRuleService (the writes) and LetterUserSettingsService did.</summary>
public sealed class CartableModelsShippedTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 9, 0, 0);

    private static RecordType Type(string slug) => ModelRecords.Parse("correspondence", slug, ShippedDefinitions.Payload("model", "correspondence." + slug));

    private static Dictionary<string, object?> Rule(params (string Key, object? Value)[] changed)
    {
        var row = new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = "urgent", ["owner"] = 2, ["active"] = true, ["priority"] = "Urgent", ["star"] = true };
        foreach (var (key, value) in changed) row[key] = value;
        return row;
    }

    /// <summary>The English text of the rule that refuses the save, or null. <paramref name="below"/>: the referred employee is below the owner; <paramref name="mine"/>: the owner's other rules.</summary>
    private static string? Refusal(Dictionary<string, object?> row, Dictionary<string, object?>? tag = null, bool below = true, int mine = 0, Dictionary<string, object?>? stored = null)
    {
        var rules = Type("routing-rule").Rules!;
        var counts = rules.Where(r => r.Counts.Count > 0).ToDictionary(r => r,
            r => (IReadOnlyDictionary<string, object?>)r.Counts.ToDictionary(c => c.Name, c => (object?)(c.Subordinate is not null ? (below ? 1d : 0d) : (double)mine), StringComparer.Ordinal));
        var lookups = rules.Where(r => r.Lookups.Count > 0).ToDictionary(r => r, _ => (IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>)(tag is null
            ? new Dictionary<string, IReadOnlyDictionary<string, object?>>() : new Dictionary<string, IReadOnlyDictionary<string, object?>> { ["tag"] = tag }));
        var broken = RecordRules.Broken(rules, row, new Dictionary<string, IReadOnlyDictionary<string, object?>>(), counts, Now, lookups, stored);
        return broken is null ? null : RecordRules.MessageOf(broken).Resolve(CultureInfo.GetCultureInfo("en"));
    }

    private static Dictionary<string, object?> Tag(int? owner, bool active = true) => new() { ["owner"] = owner, ["is-active"] = active };

    [Fact]
    public void A_rule_needs_a_condition_and_an_action()
    {
        Assert.Null(Refusal(Rule()));
        Assert.StartsWith("Set at least one condition", Refusal(Rule(("priority", null))));
        Assert.StartsWith("Choose at least one action", Refusal(Rule(("star", false))));
        foreach (var condition in new (string, object?)[] { ("letter-type", "Incoming"), ("category", "x"), ("project", 1), ("discipline", 1), ("sender-contains", "a"), ("subject-contains", "a") })
            Assert.Null(Refusal(Rule(("priority", null), condition)));
    }

    [Fact]
    public void The_tag_is_active_and_shared_or_the_owners_own()
    {
        const string text = "The chosen tag is not available to you.";
        var row = Rule(("star", false), ("apply-tag", 7));
        Assert.Null(Refusal(row, Tag(null)));
        Assert.Null(Refusal(row, Tag(2)));
        Assert.Equal(text, Refusal(row, Tag(1)));
        Assert.Equal(text, Refusal(row, Tag(2, active: false)));
        Assert.Equal(text, Refusal(row));   // no such tag
    }

    [Fact]
    public void A_rule_refers_only_to_an_employee_below_its_owner()
    {
        var row = Rule(("star", false), ("refer-to", 3));
        Assert.Null(Refusal(row));
        Assert.StartsWith("Automatic referral is only allowed", Refusal(row, below: false));
        Assert.StartsWith("Automatic referral is only allowed", Refusal(row, below: false, stored: row));   // an edit asks again
    }

    [Fact]
    public void A_stale_rule_can_still_be_switched_off()
    {
        var stored = Rule(("refer-to", 3), ("apply-tag", 7));
        var off = Rule(("refer-to", 3), ("apply-tag", 7), ("active", false));
        Assert.Null(Refusal(off, Tag(1, active: false), below: false, stored: stored));
    }

    [Fact]
    public void A_user_keeps_at_most_thirty_rules()
    {
        Assert.Null(Refusal(Rule(), mine: 29));
        Assert.Equal("You can keep at most 30 rules.", Refusal(Rule(), mine: 30));
        Assert.Null(Refusal(Rule(), mine: 30, stored: Rule()));   // asked on create only
    }

    [Fact]
    public void Rules_and_settings_are_the_users_own_rows_on_the_old_tables()
    {
        foreach (var (slug, table) in new[] { ("routing-rule", "LetterRoutingRules"), ("cartable-setting", "LetterUserSettings") })
        {
            var flat = ShippedDefinitions.Payload("model", "correspondence." + slug);
            Assert.Contains(table, flat.ToJsonString());
            var access = (JsonObject)flat["rowAccess"]!;
            Assert.Equal("none", access["default"]!.GetValue<string>());
            Assert.Equal("$userId", Assert.Single(access["rules"]!.AsArray())!["where"]!["owner"]!.GetValue<string>());
        }
    }

    [Fact]
    public void The_save_never_takes_the_owner_or_the_order_from_the_form()
    {
        var steps = ShippedDefinitions.Payload("action", "cartable-rule-save")["parameters"]!["steps"]!.AsArray();
        Assert.Equal(["record.create", "record.update"], steps.Select(s => s!["handler"]!.GetValue<string>()));
        foreach (var step in steps)
        {
            var map = step!["parameters"]!["map"]!.AsObject().Select(m => m.Value!.GetValue<string>()).ToList();
            Assert.DoesNotContain("owner", map);
            Assert.DoesNotContain("sort-order", map);
        }
        Assert.Equal("$userId", steps[0]!["parameters"]!["defaults"]!["owner"]!.GetValue<string>());
        var settings = Assert.Single(ShippedDefinitions.Payload("action", "cartable-settings-save")["parameters"]!["steps"]!.AsArray())!;
        Assert.Equal("record.save", settings["handler"]!.GetValue<string>());
        Assert.Equal("context:userId", settings["values"]!["owner"]!.GetValue<string>());
    }

    [Fact]
    public void A_user_without_saved_settings_sees_the_old_defaults()
    {
        var fields = ShippedDefinitions.Payload("form", "cartable-settings")["fields"]!.AsArray().ToDictionary(f => f!["name"]!.GetValue<string>(), f => f!["default"]?.GetValue<string>());
        Assert.Equal("flat", fields["view"]);
        Assert.Equal("normal", fields["density"]);
        Assert.Equal("50", fields["pageSize"]);
        Assert.Equal("0", fields["frozenColumns"]);
        Assert.Equal("discipline,attachments,lastActivity", fields["hiddenColumns"]);
        foreach (var name in new[] { "openPreviewPane", "markReadOnOpen", "confirmTrash" }) Assert.Equal("true", fields[name]);
    }

    [Fact]
    public void A_count_of_subordinates_is_checked_and_stands_alone()
    {
        static List<string> Check(string count)
        {
            var errors = new List<DefinitionFieldError>();
            RecordRules.Validate(JsonNode.Parse($$"""[ { "when": "counts.b == 0", "counts": { "b": {{count}} }, "message": { "fa": "ب", "en": "b" } } ]"""), Type("routing-rule"), errors);
            return errors.Select(e => e.Code).ToList();
        }
        Assert.Empty(Check("""{ "subordinate": "refer-to" }"""));
        Assert.Contains("unknown-field", Check("""{ "subordinate": "nope" }"""));
        Assert.Contains("wrong-type", Check("""{ "subordinate": "refer-to", "recordType": "correspondence.tag" }"""));
    }
}
