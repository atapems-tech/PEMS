using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1007 (ADR-0017): save rules of a record type over values, the customer's settings row and counts of other records: the definition check, the start check and the evaluation.</summary>
public sealed class RecordRulesTests
{
    private static string Payload(string rules) => $$"""
        { "titleField": "title",
          "fields": [
            { "slug": "title", "type": "text", "maxLength": 200, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "visits", "type": "number", "title": { "fa": "بازدیدها", "en": "Visits" } },
            { "slug": "saving", "type": "decimal", "title": { "fa": "صرفه‌جویی", "en": "Saving" } },
            { "slug": "unit", "type": "text", "maxLength": 50, "title": { "fa": "واحد", "en": "Unit" } } ],
          "rules": {{rules}} }
        """;

    private const string Rules = """
        [ { "when": "values.visits < settings['min-visits']", "field": "visits", "settings": "services.settings",
            "message": { "fa": "تعداد بازدید کمتر از حداقل است.", "en": "Fewer visits than the minimum." } },
          { "when": "counts.open >= settings['max-open']", "settings": "services.settings",
            "counts": { "open": { "recordType": "services.visit", "match": { "unit": "unit" }, "where": { "is-active": true } } },
            "message": { "fa": "واحد بیش از حد مجاز پرونده‌ی باز دارد.", "en": "The unit has too many open visits." } },
          { "when": "counts.items == 0 && values.saving > 0",
            "counts": { "items": { "recordType": "services.visit-item", "parent": "visit-id" } },
            "message": { "fa": "بدون ردیف، صرفه‌جویی ثبت نمی‌شود.", "en": "A saving needs at least one line." } } ]
        """;

    private static IReadOnlyList<DefinitionFieldError> Validate(string rules) => new ModelDefinitionKind().Validate(Payload(rules), new DefinitionLimits());

    private static RecordType Type(string rules = Rules) => ModelRecords.Parse("services", "visit", Payload(rules));

    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>> Settings =
        new Dictionary<string, IReadOnlyDictionary<string, object?>> { ["services.settings"] = new Dictionary<string, object?> { ["min-visits"] = 3, ["max-open"] = 5m } };

    private static Dictionary<RecordRule, IReadOnlyDictionary<string, object?>> Counts(RecordType t, double open, double items) => new()
    {
        [t.Rules![1]] = new Dictionary<string, object?> { ["open"] = open },
        [t.Rules![2]] = new Dictionary<string, object?> { ["items"] = items },
    };

    [Fact]
    public void A_record_type_may_declare_rules_over_values_settings_and_counts()
    {
        Assert.Empty(Validate(Rules));
        var t = Type();
        Assert.Equal(3, t.Rules!.Count);
        Assert.Equal("visits", t.Rules[0].Field);
        Assert.Equal("services.settings", t.Rules[0].Settings);
        Assert.Equal("open", t.Rules[1].Counts.Single().Name);
        Assert.Equal("visit-id", t.Rules[2].Counts.Single().Parent);
        Assert.Null(ModelRecords.Parse("x", "y", Payload("null")).Rules);
    }

    [Theory]
    [InlineData("[]", "/rules")]
    [InlineData("[ { \"message\": { \"fa\": \"م\", \"en\": \"m\" } } ]", "/rules/0/when")]
    [InlineData("[ { \"when\": \"record.visits > 1\", \"message\": { \"fa\": \"م\", \"en\": \"m\" } } ]", "/rules/0/when")]
    [InlineData("[ { \"when\": \"values.visits > 1\" } ]", "/rules/0/message")]
    [InlineData("[ { \"when\": \"values.visits > 1\", \"message\": { \"en\": \"m\" } } ]", "/rules/0/message")]
    [InlineData("[ { \"when\": \"values.visits > 1\", \"field\": \"nope\", \"message\": { \"fa\": \"م\", \"en\": \"m\" } } ]", "/rules/0/field")]
    [InlineData("[ { \"when\": \"values.visits < settings.min\", \"message\": { \"fa\": \"م\", \"en\": \"m\" } } ]", "/rules/0/settings")]
    [InlineData("[ { \"when\": \"counts.n > 1\", \"message\": { \"fa\": \"م\", \"en\": \"m\" } } ]", "/rules/0/counts")]
    [InlineData("[ { \"when\": \"counts.n > 1\", \"counts\": { \"n\": { \"recordType\": \"a\", \"sql\": \"x\" } }, \"message\": { \"fa\": \"م\", \"en\": \"m\" } } ]", "/rules/0/counts/n/sql")]
    [InlineData("[ { \"when\": \"counts.n > 1\", \"counts\": { \"n\": { \"recordType\": \"a\", \"match\": { \"unit\": \"nope\" } } }, \"message\": { \"fa\": \"م\", \"en\": \"m\" } } ]", "/rules/0/counts/n/match/unit")]
    [InlineData("[ { \"when\": \"values.visits > 1\", \"message\": { \"fa\": \"م\", \"en\": \"m\" }, \"deny\": true } ]", "/rules/0/deny")]
    public void A_bad_rule_is_refused_at_its_pointer(string rules, string pointer)
        => Assert.Contains(Validate(rules), e => e.Pointer == pointer);

    [Fact]
    public void A_value_below_the_threshold_kept_as_a_setting_breaks_the_rule()
    {
        var t = Type();
        var broken = RecordRules.Broken(t.Rules!, new Dictionary<string, object?> { ["visits"] = 2, ["saving"] = 0m, ["unit"] = "A" }, Settings, Counts(t, 0, 1), DateTime.Today);
        Assert.Same(t.Rules![0], broken);
        Assert.Equal("Fewer visits than the minimum.", RecordRules.MessageOf(broken!).Texts["en"]);
        Assert.Null(RecordRules.Broken(t.Rules!, new Dictionary<string, object?> { ["visits"] = 3, ["saving"] = 0m, ["unit"] = "A" }, Settings, Counts(t, 0, 1), DateTime.Today));
    }

    [Fact]
    public void The_customer_changes_the_threshold_by_changing_the_settings_row()
    {
        var t = Type();
        var values = new Dictionary<string, object?> { ["visits"] = 2, ["saving"] = 0m, ["unit"] = "A" };
        var lower = new Dictionary<string, IReadOnlyDictionary<string, object?>> { ["services.settings"] = new Dictionary<string, object?> { ["min-visits"] = 2, ["max-open"] = 5m } };
        Assert.Null(RecordRules.Broken(t.Rules!, values, lower, Counts(t, 0, 1), DateTime.Today));
    }

    [Fact]
    public void Counts_of_other_records_are_read_by_name()
    {
        var t = Type();
        var values = new Dictionary<string, object?> { ["visits"] = 9, ["saving"] = 100m, ["unit"] = "A" };
        Assert.Same(t.Rules![1], RecordRules.Broken(t.Rules!, values, Settings, Counts(t, 5, 1), DateTime.Today));
        Assert.Same(t.Rules![2], RecordRules.Broken(t.Rules!, values, Settings, Counts(t, 4, 0), DateTime.Today));
        Assert.Null(RecordRules.Broken(t.Rules!, values, Settings, Counts(t, 4, 2), DateTime.Today));
    }

    [Fact]
    public void A_rule_whose_settings_row_is_missing_or_empty_does_not_block_the_save()
    {
        var t = Type();
        var values = new Dictionary<string, object?> { ["visits"] = 0, ["saving"] = 0m, ["unit"] = "A" };
        var none = new Dictionary<string, IReadOnlyDictionary<string, object?>>();
        Assert.Null(RecordRules.Broken(t.Rules!, values, none, Counts(t, 99, 1), DateTime.Today));
        var empty = new Dictionary<string, IReadOnlyDictionary<string, object?>> { ["services.settings"] = new Dictionary<string, object?> { ["min-visits"] = null, ["max-open"] = null } };
        Assert.Null(RecordRules.Broken(t.Rules!, values, empty, Counts(t, 99, 1), DateTime.Today));
    }

    [Fact]
    public void The_start_check_names_a_missing_settings_type_and_a_count_field_the_counted_type_does_not_have()
    {
        var t = Type();
        var visitItem = ModelRecords.Parse("services", "visit-item", """{ "fields": [ { "slug": "visit-id", "type": "lookup", "target": "services.visit", "title": { "fa": "ب", "en": "V" } } ] }""");
        var settings = ModelRecords.Parse("services", "settings", """{ "fields": [ { "slug": "min-visits", "type": "number", "title": { "fa": "ح", "en": "M" } } ] }""");
        var all = new Dictionary<string, RecordType> { [t.Key] = t, [visitItem.Key] = visitItem, [settings.Key] = settings };
        Assert.Empty(RecordRules.Problems(t, all));
        Assert.Contains(RecordRules.Problems(t, new Dictionary<string, RecordType> { [t.Key] = t, [visitItem.Key] = visitItem }), p => p.Contains("'services.settings'", StringComparison.Ordinal));
        var noParent = ModelRecords.Parse("services", "visit-item", """{ "fields": [ { "slug": "title", "type": "text", "title": { "fa": "ع", "en": "T" } } ] }""");
        Assert.Contains(RecordRules.Problems(t, new Dictionary<string, RecordType> { [t.Key] = t, [noParent.Key] = noParent, [settings.Key] = settings }), p => p.Contains("'visit-id'", StringComparison.Ordinal));
    }
}
