using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1027: a computed field that reads the settings row, a lookup's row key in a fixed where, and the lookups root of a save rule.</summary>
public sealed class RecordSettingsLookupsTests
{
    private const string Quota = """
        { "titleField": "title", "fields": [
            { "name": "title", "type": "text", "maxLength": 200, "title": { "fa": "عنوان", "en": "Title" } },
            { "name": "hours", "type": "decimal", "title": { "fa": "ساعت", "en": "Hours" } },
            { "name": "cost", "type": "decimal", "compute": "values.hours * settings.hourRate", "settings": "svc-settings", "title": { "fa": "هزینه", "en": "Cost" } },
            { "name": "groupId", "type": "lookup", "target": "svc-group", "title": { "fa": "گروه", "en": "Group" } } ],
          "rules": [ { "when": "counts.mine >= lookups.group.quota", "lookups": { "group": "groupId" },
                       "counts": { "mine": { "recordType": "svc-request", "match": { "groupId": "groupId" } } },
                       "message": { "fa": "سهمیه‌ی گروه پر شده است.", "en": "The group's quota is used up." } } ] }
        """;

    private static IReadOnlyList<DefinitionFieldError> Check(string payload) => new RecordTypeKind().Validate(payload, new DefinitionLimits());
    private static RecordType Type(string payload = Quota) => RecordTypeKind.Parse("svc-request", payload);

    [Fact]
    public void A_computed_field_reads_the_settings_row_and_is_empty_while_there_is_none()
    {
        Assert.Empty(Check(Quota));
        var type = Type();
        Assert.Equal("svc-settings", type.Field("cost")!.ComputeSettings);
        var settings = new Dictionary<string, IReadOnlyDictionary<string, object?>> { ["svc-settings"] = new Dictionary<string, object?> { ["hourRate"] = 120m } };
        var row = new Dictionary<string, object?>(StringComparer.Ordinal) { ["hours"] = 2.5m };
        Assert.Null(RecordComputed.Apply(type, row, "u", new DateTime(2026, 12, 3), settings));
        Assert.Equal(300m, row["cost"]);
        var unset = new Dictionary<string, object?>(StringComparer.Ordinal) { ["hours"] = 2.5m, ["cost"] = 9m };
        Assert.Null(RecordComputed.Apply(type, unset, "u", new DateTime(2026, 12, 3)));
        Assert.Null(unset["cost"]);                                            // no settings row: the field is left empty, the save is not refused
    }

    [Theory]
    [InlineData("\"settings\": \"svc-settings\", ", "", "/fields/2/settings")]                       // reads settings without naming them
    [InlineData("\"compute\": \"values.hours * settings.hourRate\", ", "", "/fields/2/settings")]    // settings without compute
    [InlineData("\"svc-settings\"", "\"Bad Key\"", "/fields/2/settings")]
    [InlineData("\"lookups\": { \"group\": \"groupId\" }", "\"lookups\": { \"group\": \"title\" }", "/rules/0/lookups/group")]   // not a lookup field
    [InlineData(", \"lookups\": { \"group\": \"groupId\" }", "", "/rules/0/lookups")]                // reads lookups without declaring them
    public void A_wrong_settings_or_lookups_is_refused_at_its_pointer(string from, string to, string pointer)
        => Assert.Contains(Check(Quota.Replace(from, to)), e => e.Pointer == pointer);

    [Fact]
    public void The_start_check_names_a_missing_settings_record_type()
    {
        var types = new Dictionary<string, RecordType> { ["svc-request"] = Type(), ["svc-group"] = RecordTypeKind.Parse("svc-group", Quota) };
        Assert.Contains(RecordRules.Problems(Type(), types), p => p.Contains("'svc-settings' of the computed field 'cost'", StringComparison.Ordinal));
    }

    [Fact]
    public void A_rule_reads_the_looked_up_row_and_does_not_apply_without_it()
    {
        var type = Type();
        var rule = type.Rules!.Single();
        Assert.Equal("groupId", rule.Lookups["group"]);
        var values = new Dictionary<string, object?> { ["groupId"] = 4 };
        var none = new Dictionary<string, IReadOnlyDictionary<string, object?>>();
        IReadOnlyDictionary<RecordRule, IReadOnlyDictionary<string, object?>> Counts(double n) => new Dictionary<RecordRule, IReadOnlyDictionary<string, object?>> { [rule] = new Dictionary<string, object?> { ["mine"] = n } };
        IReadOnlyDictionary<RecordRule, IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>> Group(int quota) => new Dictionary<RecordRule, IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>>
            { [rule] = new Dictionary<string, IReadOnlyDictionary<string, object?>> { ["group"] = new Dictionary<string, object?> { ["quota"] = quota } } };
        Assert.Same(rule, RecordRules.Broken(type.Rules!, values, none, Counts(3), DateTime.Today, Group(3)));
        Assert.Null(RecordRules.Broken(type.Rules!, values, none, Counts(2), DateTime.Today, Group(3)));
        Assert.Null(RecordRules.Broken(type.Rules!, values, none, Counts(99), DateTime.Today));               // no group row: the rule does not apply
        var empty = new Dictionary<RecordRule, IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>> { [rule] = new Dictionary<string, IReadOnlyDictionary<string, object?>>() };
        Assert.Null(RecordRules.Broken(type.Rules!, values, none, Counts(99), DateTime.Today, empty));
    }

    [Fact]
    public void A_text_on_a_lookup_in_a_fixed_where_is_the_target_rows_key()
    {
        var parameters = new List<object?>();
        var filter = new RecordFilter(Type(), parameters);
        filter.Fixed(new System.Text.Json.Nodes.JsonObject { ["groupId"] = "STAFF", ["title"] = "A" }, "u");
        Assert.Contains("[groupId] = (SELECT TOP (1) [Id] FROM [mod].", filter.Sql);
        Assert.Contains("WHERE [RecordKey] = @p0)", filter.Sql);
        Assert.Equal(["STAFF", "A"], parameters);
        var byId = new List<object?>();
        var direct = new RecordFilter(Type(), byId);
        direct.Fixed(new System.Text.Json.Nodes.JsonObject { ["groupId"] = "7" }, "u");
        Assert.Equal("[groupId] = @p0", direct.Sql.Replace(" WHERE ", ""));
        Assert.Equal([7], byId);
    }
}
