using PEMS.Tests.TestSupport;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1027: a computed field that reads the settings row, a lookup's row key in a fixed where, and the lookups root of a save rule.</summary>
public sealed class RecordSettingsLookupsTests
{
    private const string Quota = """
        { "titleField": "title", "fields": [
            { "slug": "title", "type": "text", "maxLength": 200, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "hours", "type": "decimal", "title": { "fa": "ساعت", "en": "Hours" } },
            { "slug": "cost", "type": "decimal", "formula": "values.hours * settings['hour-rate']", "settings": "svc.settings", "title": { "fa": "هزینه", "en": "Cost" } },
            { "slug": "group-id", "type": "lookup", "target": "svc.group", "title": { "fa": "گروه", "en": "Group" } } ],
          "rules": [ { "when": "counts.mine >= lookups.group.quota", "lookups": { "group": "group-id" },
                       "counts": { "mine": { "recordType": "svc.request", "match": { "group-id": "group-id" } } },
                       "message": { "fa": "سهمیه‌ی گروه پر شده است.", "en": "The group's quota is used up." } } ] }
        """;

    private static IReadOnlyList<DefinitionFieldError> Check(string payload) => new ModelDefinitionKind().Validate(payload, new DefinitionLimits());
    private static RecordType Type(string payload = Quota) => ModelRecords.Parse("svc", "request", payload);
    private static RecordType Model(string slug) => ModelRecords.Parse("supply", slug, ShippedDefinitions.Payload("model", "supply." + slug).ToJsonString());

    [Fact]
    public void A_computed_field_reads_the_settings_row_and_is_empty_while_there_is_none()
    {
        Assert.Empty(Check(Quota));
        var type = Type();
        Assert.Equal("svc.settings", type.Field("cost")!.ComputeSettings!.Key);
        var settings = new Dictionary<string, IReadOnlyDictionary<string, object?>> { ["svc.settings"] = new Dictionary<string, object?> { ["hour-rate"] = 120m } };
        var row = new Dictionary<string, object?>(StringComparer.Ordinal) { ["hours"] = 2.5m };
        Assert.Null(RecordComputed.Apply(type, row, "u", new DateTime(2026, 12, 3), settings));
        Assert.Equal(300m, row["cost"]);
        var unset = new Dictionary<string, object?>(StringComparer.Ordinal) { ["hours"] = 2.5m, ["cost"] = 9m };
        Assert.Null(RecordComputed.Apply(type, unset, "u", new DateTime(2026, 12, 3)));
        Assert.Null(unset["cost"]);                                            // no settings row: the field is left empty, the save is not refused
    }

    [Theory]
    [InlineData("\"settings\": \"svc.settings\", ", "", "/fields/2/settings")]                       // reads settings without naming them
    [InlineData("\"formula\": \"values.hours * settings['hour-rate']\", ", "", "/fields/2/settings")]    // settings without compute
    [InlineData("\"svc.settings\"", "\"Bad Key\"", "/fields/2/settings")]
    [InlineData("\"lookups\": { \"group\": \"group-id\" }", "\"lookups\": { \"group\": \"title\" }", "/rules/0/lookups/group")]   // not a lookup field
    [InlineData(", \"lookups\": { \"group\": \"group-id\" }", "", "/rules/0/lookups")]                // reads lookups without declaring them
    public void A_wrong_settings_or_lookups_is_refused_at_its_pointer(string from, string to, string pointer)
        => Assert.Contains(Check(Quota.Replace(from, to)), e => e.Pointer == pointer);

    // SCRUM-1417: the row of a table of steps, so a limit an administrator changes counts
    [Fact]
    public void A_computed_field_reads_the_step_its_value_falls_in()
    {
        var route = Model("purchase-route");
        var steps = Model("deal-level");
        var read = route.Field("deal-level")!.ComputeSettings!;
        Assert.Equal(new ComputedSettings("supply.deal-level", "upper-limit", "estimated-value"), read);
        Assert.Equal(read, route.Field("sealed-opening")!.ComputeSettings);
        Assert.NotNull(route.Field(read.Of!));
        var sql = ComputedSettings.StepSql(steps, read.UpTo!);
        Assert.Contains("([upper-limit] IS NULL OR [upper-limit] >= @p0) ORDER BY CASE WHEN [upper-limit] IS NULL THEN 1 ELSE 0 END, [upper-limit]", sql, StringComparison.Ordinal);

        var row = new Dictionary<string, object?>(StringComparer.Ordinal) { ["estimated-value"] = 60000m };
        var level = new Dictionary<string, object?> { ["code"] = "SMALL", ["upper-limit"] = 75000m, ["sealed-opening"] = false };   // the administrator raised the first limit
        Assert.Null(RecordComputed.Apply(route, row, "u", new DateTime(2026, 12, 26), new Dictionary<string, IReadOnlyDictionary<string, object?>> { [read.Key] = level }));
        Assert.Equal(("SMALL", (object?)false), (row["deal-level"], row["sealed-opening"]));
    }

    [Theory]
    [InlineData("""{ "recordType": "svc.settings", "upTo": "limit", "of": "nothing" }""", "/fields/2/settings/of")]
    [InlineData("""{ "recordType": "svc.settings", "upTo": "limit" }""", "/fields/2/settings")]
    [InlineData("""{ "recordType": "svc.settings", "upTo": "limit", "of": "hours", "more": 1 }""", "/fields/2/settings/more")]
    [InlineData("""{ "recordType": "svc.settings", "upTo": "limit", "of": "hours" }""", null)]
    public void The_step_settings_are_checked(string settings, string? pointer)
    {
        var errors = Check(Quota.Replace("\"svc.settings\"", settings, StringComparison.Ordinal));
        if (pointer is null) Assert.Empty(errors);
        else Assert.Contains(errors, e => e.Pointer == pointer);
    }

    [Fact]
    public void The_start_check_names_a_missing_settings_record_type()
    {
        var types = new Dictionary<string, RecordType> { ["svc.request"] = Type(), ["svc.group"] = ModelRecords.Parse("svc", "group", Quota) };
        Assert.Contains(RecordRules.Problems(Type(), types), p => p.Contains("'svc.settings' of the computed field 'cost'", StringComparison.Ordinal));
    }

    [Fact]
    public void A_rule_reads_the_looked_up_row_and_does_not_apply_without_it()
    {
        var type = Type();
        var rule = type.Rules!.Single();
        Assert.Equal("group-id", rule.Lookups["group"]);
        var values = new Dictionary<string, object?> { ["group-id"] = 4 };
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
        filter.Fixed(new System.Text.Json.Nodes.JsonObject { ["group-id"] = "STAFF", ["title"] = "A" }, "u");
        Assert.Contains("[group-id] = (SELECT TOP (1) [id] FROM [svc].[group]", filter.Sql);
        Assert.Contains("WHERE [record-key] = @p0)", filter.Sql);
        Assert.Equal(["STAFF", "A"], parameters);
        var byId = new List<object?>();
        var direct = new RecordFilter(Type(), byId);
        direct.Fixed(new System.Text.Json.Nodes.JsonObject { ["group-id"] = "7" }, "u");
        Assert.Equal("[group-id] = @p0", direct.Sql.Replace(" WHERE ", ""));
        Assert.Equal([7], byId);
    }
}
