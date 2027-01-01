using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1420: a limit in an expression of a source or an action is the one of a settings model, and a settings model nobody saved gives the defaults of its fields.</summary>
public sealed class ParameterSettingsTests
{
    private const string Settings = """
        { "singleton": true, "fields": [ { "slug": "soon-days", "type": "number", "default": 30, "title": { "fa": "روز", "en": "Days" } }, { "slug": "share", "type": "decimal", "default": 0.40, "title": { "fa": "سهم", "en": "Share" } },
                                         { "slug": "strict", "type": "bool", "title": { "fa": "سخت", "en": "Strict" } } ] }
        """;

    [Fact]
    public void A_singleton_nobody_saved_gives_the_defaults_of_its_fields()
    {
        var row = RecordRules.Unsaved(ModelRecords.Parse("shop", "settings", Settings))!;
        Assert.Equal((30, 0.40m, (object?)null), ((int)row["soon-days"]!, (decimal)row["share"]!, row["strict"]));
        Assert.Null(RecordRules.Unsaved(ModelRecords.Parse("shop", "settings", """{ "singleton": true, "fields": [ { "slug": "on", "type": "bool", "title": { "fa": "روشن", "en": "On" } } ] }""")));   // no default: no row, as before
    }

    [Fact]
    public void A_required_setting_that_came_after_the_row_was_saved_has_its_default()
    {
        var type = ModelRecords.Parse("shop", "settings", """
            { "singleton": true, "fields": [ { "slug": "days", "type": "number", "required": true, "default": 7, "title": { "fa": "روز", "en": "Days" } }, { "slug": "free", "type": "number", "default": 5, "title": { "fa": "آزاد", "en": "Free" } } ] }
            """);
        var row = RecordRules.Filled(type, new Dictionary<string, object?> { ["days"] = null, ["free"] = null });
        Assert.Equal((7, (object?)null), ((int)row["days"]!, row["free"]));   // a setting that may be empty stays empty
        var saved = new Dictionary<string, object?> { ["days"] = 3, ["free"] = null };
        Assert.Same(saved, RecordRules.Filled(type, saved));
    }

    [Fact]
    public void A_flow_may_name_a_setting()
    {
        const string flow = """
            { "slug": "order", "model": "order", "statuses": [ { "slug": "open", "initial": true, "title": { "fa": "باز", "en": "Open" } }, { "slug": "sent", "title": { "fa": "ارسال", "en": "Sent" } } ],
              "transitions": [ { "slug": "send", "from": [ "open" ], "to": "sent", "title": { "fa": "ارسال", "en": "Send" }, "actors": { "roles": [ "Admin" ] },
                "guards": [ { "when": "record.amount > settings['shop.settings']['most']", "message": { "fa": "زیاد است.", "en": "Too much." } } ] } ] }
            """;
        Assert.True(ParameterSettings.Asks(flow));
        Assert.True(ParameterSettings.Asks(JsonNode.Parse(flow)!.ToJsonString()));   // as the store serves it: a quote is \u0027 there
        Assert.DoesNotContain(new WorkflowDefinitionPart().Validate(flow, new DefinitionLimits()), e => e.Pointer.Contains("guards"));
    }

    [Fact]
    public void Every_setting_of_the_parameters_becomes_its_value()
    {
        var given = JsonNode.Parse("""
            { "where": { "$expr": "row.due < addDays(today(), settings['shop.settings']['soon-days'] + 1)" }, "list": [ "settings['shop.settings']['share'] * 2", "settings['shop.settings']['strict'] == true", "settings['shop.settings']['gone']" ], "size": 5 }
            """)!;
        var values = new Dictionary<string, object?> { ["soon-days"] = 7, ["share"] = 0.4000m, ["strict"] = true };
        var filled = ParameterSettings.Filled(given, (model, field) => model == "shop.settings" ? values.GetValueOrDefault(field) : null);
        Assert.Equal("row.due < addDays(today(), 7 + 1)", (string?)filled["where"]!["$expr"]);
        Assert.Equal(["0.4 * 2", "true == true", "null"], filled["list"]!.AsArray().Select(v => (string?)v));
        Assert.Equal(5, (int)filled["size"]!);
        Assert.Contains("settings[", (string?)given["where"]!["$expr"], StringComparison.Ordinal);   // the definition itself stays
    }

    [Theory]
    [InlineData("Legal", "Legal")]
    [InlineData("a' == 'a", "a' == 'a")]
    [InlineData("back\\", "back\\")]
    [InlineData("\\' or true or '", "\\' or true or '")]
    [InlineData("\"quoted\"\nline", "\"quoted\"\nline")]
    [InlineData("settings['shop.settings']['other']", "settings['shop.settings']['other']")]
    [InlineData("حقوقی", "حقوقی")]
    [InlineData("x'} {= true }", null)]
    [InlineData(null, null)]
    public void A_text_setting_stays_one_text_whatever_it_holds(string? held, string? read)
    {
        var given = JsonNode.Parse("""{ "expression": "settings['shop.settings']['role']" }""")!;
        var expression = (string)ParameterSettings.Filled(ParameterSettings.Filled(given, (_, _) => held), (_, _) => "other")["expression"]!;
        Assert.Equal(read, ExpressionCompiler.Compile(expression, []).Evaluate(new ExpressionContext(new Dictionary<string, object?>(), new DateTime(2026, 5, 1))));
    }

    [Fact]
    public async Task Parameters_without_a_setting_are_passed_on_as_they_are()
    {
        var parameters = JsonNode.Parse("""{ "model": "shop.item" }""");
        Assert.Same(parameters, await new ParameterSettings(null!).FilledAsync(parameters, default));
        Assert.Null(await new ParameterSettings(null!).FilledAsync(null, default));
    }

    [Theory]
    [InlineData("settings['shop.settings']['soon-days']", true)]
    [InlineData("settings['shop.settings']['soon-days'] + 1", false)]
    [InlineData("10", false)]
    [InlineData(null, false)]
    public void A_start_value_is_one_setting_or_a_plain_value(string? text, bool setting) => Assert.Equal(setting, ParameterSettings.IsSetting(text));

    [Theory]
    [InlineData("values.a * settings.rate", true)]
    [InlineData("values.a * settings['rate-a']", true)]
    [InlineData("values['settings.x'] == 'settings.'", false)]
    public void An_expression_says_whether_it_reads_settings(string expression, bool asked) => Assert.Equal(asked, ComputedSettings.Asked(expression));

    /// <summary>Every setting a shipped source, action, formula or rule reads is a field with a default of a shipped singleton: without one the expression would be empty until somebody saves the settings.</summary>
    [Fact]
    public void Every_setting_a_shipped_source_or_action_reads_has_a_shipped_value()
    {
        var asked = ShippedDefinitions.All("data-source").Concat(ShippedDefinitions.All("action")).Concat(ShippedDefinitions.All("form")).SelectMany(d =>
        {
            var found = new List<(string Place, string Model, string Field)>();
            ParameterSettings.Filled(d.Envelope["payload"]!, (model, field) => { found.Add(($"{d.Kind} {d.Key}", model, field)); return 1; });
            return found;
        }).ToList();
        Assert.True(asked.Count > 20);
        Assert.Empty(asked.Where(a => ShippedSettings.Of(a.Model).GetValueOrDefault(a.Model)?.GetValueOrDefault(a.Field) is null).Select(a => $"{a.Place}: {a.Model}.{a.Field}"));
    }

    [Theory]
    [InlineData("85", "85", "A")]
    [InlineData("84.9", "84.90", "B")]
    [InlineData("69.99", "69.99", "C")]
    [InlineData("44", "44", "D")]
    public void The_shipped_weights_and_limits_grade_a_supplier(string score, string total, string grade)
    {
        var type = ModelRecords.Parse("supply", "supplier-evaluation", ShippedDefinitions.Payload("model", "supply.supplier-evaluation"));
        var row = new[] { "quality", "delivery", "commercial", "service", "documentation", "hse" }.ToDictionary(n => n + "-score", _ => (object?)decimal.Parse(score, System.Globalization.CultureInfo.InvariantCulture));
        var settings = ShippedSettings.Of("supply.settings");
        Assert.Null(RecordComputed.Apply(type, row, "u", new DateTime(2026, 12, 26), settings));
        Assert.Equal((decimal.Parse(total, System.Globalization.CultureInfo.InvariantCulture), grade), ((decimal)row["total-score"]!, (string?)row["band"]));

        // an administrator lowers the first limit: the next evaluation follows it
        settings["supply.settings"] = new Dictionary<string, object?>(settings["supply.settings"]) { ["grade-a-from"] = 40m };
        Assert.Null(RecordComputed.Apply(type, row, "u", new DateTime(2026, 12, 26), settings));
        Assert.Equal("A", row["band"]);
    }

    [Fact]
    public void The_due_soon_days_of_the_settings_have_a_database_form()
    {
        var given = JsonNode.Parse("""{ "$expr": "row['next-calibration-due'] < addDays(today(), settings['assets.settings']['calibration-soon-days'] + 1)" }""")!;
        var where = (string)ParameterSettings.Filled(given, (_, _) => 30)["$expr"]!;
        Assert.Contains("DATEADD(day, (30 + 1)", ExpressionCompiler.Compile(where, ["row"]).ToSql(n => ($"[{n}]", false), new DateTime(2026, 12, 26)).Sql, StringComparison.Ordinal);
    }
}
