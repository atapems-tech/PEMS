using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Interfaces;
using PEMS.Tests.TestSupport;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1086: the shipped rules of the equipment classification, run over rows in memory: which rule fits, what a certain match fills, what a likely one suggests, and what is never overwritten.
/// </summary>
public sealed class AssetsClassificationShippedTests
{
    private const string Equipment = "assets.equipment", Class = "assets.equipment-class", Suggestion = "assets.classification-suggestion", Rule = "assets.classification-rule";
    private static JsonObject Parameters => (JsonObject)ShippedDefinitions.Payload("action", "equipment-classify")["parameters"]!;
    private static readonly RuleTable Table = RuleTable.ReadAsync(ShippedRules(), Parameters, default).GetAwaiter().GetResult()!;

    // the rules as a new installation writes them
    private static FakeRecordRows ShippedRules()
    {
        var (rows, id) = (new FakeRecordRows(), 1);
        var list = ShippedDefinitions.Payload("reference-data", "assets-classification-rules");
        foreach (var row in list["rows"]!.AsArray().Select(r => (JsonObject)r!["values"]!))
            rows.Add(Rule, id++, [.. row.Select(c => (c.Key, c.Key == "display-order" ? (int)c.Value! : (object?)(string?)c.Value)), ("is-active", true)]);
        return rows;
    }

    [Fact]
    public async Task An_inactive_rule_and_one_without_a_text_do_not_count()
    {
        var rows = ShippedRules();
        foreach (var row in rows.Rows[Rule].Where(r => (string?)r["class-code"] == "PUMP")) row["is-active"] = false;
        rows.Add(Rule, 900, ("tier", "name-start"), ("equipment-type", "DEVICE"), ("name-text", null), ("class-code", "PUMP"), ("display-order", 1), ("is-active", true));

        var table = (await RuleTable.ReadAsync(rows, Parameters, default))!;

        Assert.Null(table.Find(Texts("pump", null)));
        Assert.Null(table.Find(Texts("DEVICE", "Anything")));
    }

    private static Dictionary<string, object?> Texts(string? type, string? name) => new() { ["equipment-type"] = type, ["name"] = name };

    private static FakeRecordRows World(params (int Id, string Type, string Name, int? Class)[] equipment)
    {
        var rows = new FakeRecordRows();
        var id = 100;
        foreach (var code in Table.Tiers.SelectMany(t => t.Rules).Select(r => r.Result).Distinct()) rows.Add(Class, id++, ("code", code), ("is-active", true));
        foreach (var e in equipment) rows.Add(Equipment, e.Id, ("equipment-type", e.Type), ("name", e.Name), ("equipment-class", e.Class), ("is-active", true));
        return rows;
    }

    private static Task<(int Filled, int Suggested, IReadOnlyList<string> Problems)> RunAsync(FakeRecordRows rows)
        => RuleTableRun.RunAsync(new ServiceCollection().AddSingleton<IRecordRows>(rows).AddSingleton<IRecordCreator>(rows).BuildServiceProvider(), Table, "system:rules", default);

    private static int ClassOf(FakeRecordRows rows, string code) => (int)rows.Rows[Class].Single(r => (string)r["code"]! == code)["id"]!;

    [Fact]
    public void Every_shipped_rule_counts_in_a_tier()
        => Assert.Equal(ShippedDefinitions.Payload("reference-data", "assets-classification-rules")["rows"]!.AsArray().Count, Table.Tiers.Sum(t => t.Rules.Count));

    [Fact]
    public void The_Persian_reason_of_a_suggestion_has_a_column_of_its_own()
        => Assert.True(ModelAdoption.Parse(ShippedDefinitions.Payload("model", "assets.classification-suggestion")["adopt"])!.IsOwn("reason-fa"));

    [Theory]
    [InlineData("pummp", "Anything", "EXACT (same type)", "PUMP")]
    [InlineData(" PUMP ", null, "EXACT (same type)", "PUMP")]
    [InlineData("DEVICE", "pressure gauge", "HIGH (exact Type+Name)", "PRESSURE_GAUGE")]
    [InlineData("F&G DEVICE", "TOXIC GAS DETECTOR\n( HVAC ROOM )", "HIGH (Type+Name prefix)", "GAS_DETECTOR")]
    [InlineData("DEVICE", "CUMULATIVE ALARM", "MEDIUM (review queue only)", "FIRE_ALARM_PANEL")]
    public void The_first_rule_that_fits_names_its_tier_and_class(string type, string? name, string tier, string code)
    {
        var match = Table.Find(Texts(type, name));
        Assert.Equal((tier, code), (match!.Value.Tier.Label.Resolve(CultureInfo.GetCultureInfo("en")), match.Value.Rule.Result));
        Assert.Contains(match.Value.Tier.Label.Resolve(CultureInfo.GetCultureInfo("fa")), c => c > '\u0600' && c < '\u0700');
        Assert.DoesNotContain(match.Value.Rule.ReasonIn(false)!, c => c > '\u0600' && c < '\u0700');   // each reader in the own language
        Assert.Contains(match.Value.Rule.ReasonIn(true)!, c => c > '\u0600' && c < '\u0700');
    }

    [Theory]
    [InlineData("DEVICE", "DEVICE")]
    [InlineData("CABLE", "PUMP")]
    [InlineData("DEVICE", "SMOKE DETECTOR ( HVAC ROOM )")]   // the start of a name counts for the F&G devices only
    [InlineData(null, null)]
    public void An_ambiguous_equipment_is_never_guessed(string? type, string? name) => Assert.Null(Table.Find(Texts(type, name)));

    [Fact]
    public async Task A_certain_match_fills_the_equipment_and_a_decided_one_is_never_overwritten()
    {
        var rows = World((1, "pump", "P-1", null), (2, "DEVICE", "THERMOWELL", null), (3, "pump", "P-3", 7), (4, "CABLE", "x", null));

        Assert.Equal((2, 0), await RunAsync(rows) is var (filled, suggested, _) ? (filled, suggested) : default);

        var first = rows.Rows[Equipment][0];
        Assert.Equal((ClassOf(rows, "PUMP"), "EXACT", "RULE"), (first["equipment-class"], first["classification-confidence"], first["classification-source"]));
        Assert.Equal("HIGH", rows.Rows[Equipment][1]["classification-confidence"]);
        Assert.Equal(7, rows.Rows[Equipment][2]["equipment-class"]);
        Assert.Null(rows.Rows[Equipment][3]["equipment-class"]);
        Assert.Equal((0, 0), await RunAsync(rows) is var (again, more, _) ? (again, more) : default);   // the second start changes nothing
    }

    [Fact]
    public async Task A_likely_match_makes_one_suggestion_that_is_not_made_again_after_a_rejection()
    {
        var rows = World((1, "DEVICE", "CUMULATIVE ALARM", null));

        await RunAsync(rows);

        var made = Assert.Single(rows.Rows[Suggestion]);
        Assert.Equal((1, "MEDIUM", "RULE", "PENDING"), (made["equipment"], made["confidence"], made["source"], made["status"]));
        Assert.StartsWith("Probably a part of the alarm panel", (string?)made["reason"]);
        Assert.StartsWith("احتمالاً", (string?)made["reason-fa"]);
        Assert.Null(rows.Rows[Equipment][0]["equipment-class"]);
        made["status"] = "REJECTED";
        await RunAsync(rows);
        Assert.Single(rows.Rows[Suggestion]);
    }

    [Fact]
    public async Task A_rule_whose_class_is_not_in_the_list_is_passed_over()
    {
        var rows = World((1, "pump", "P-1", null));
        rows.Rows[Class].RemoveAll(r => (string)r["code"]! == "PUMP");
        Assert.Equal(0, (await RunAsync(rows)).Filled);
    }

    [Fact]
    public async Task A_class_that_was_switched_off_is_given_to_no_equipment_and_named_on_no_page()
    {
        var rows = World((1, "pump", "P-1", null));
        rows.Rows[Class].Single(r => (string)r["code"]! == "PUMP")["is-active"] = false;

        Assert.Equal(0, (await RunAsync(rows)).Filled);
        Assert.Null(Table.Find(Texts("pump", "P-1"), await Table.CodesAsync(rows, default)));   // the page asks with the same codes
    }

    [Fact]
    public void The_explanation_says_what_was_compared()
    {
        var row = Texts("F&G DEVICE", "HOOTER ( ROOM 1 )");
        var match = Table.Find(row)!.Value;
        Assert.Equal("EquipmentType = \"F&G DEVICE\", Name starts with \"HOOTER\"", RuleTable.Input(match.Tier, match.Rule, row, f => f == "name" ? "Name" : "EquipmentType", persian: false));
    }

    [Fact]
    public void An_accepted_suggestion_is_refused_when_the_equipment_got_a_class_in_the_meantime()
    {
        var parameters = ShippedDefinitions.Payload("action", "classification-accept")["parameters"]!["steps"]![1]!["parameters"]!.AsObject();
        TranslatableText? Refusal(object? held) => RecordRowFind.Refused(parameters, new Dictionary<string, object?>(),
            new Dictionary<string, object?> { ["equipment-class"] = held }, new Dictionary<string, object?>(), new DateTime(2026, 12, 30));

        Assert.Null(Refusal(null));
        Assert.NotNull(Refusal(4));
    }

    [Fact]
    public void A_tag_pattern_is_the_second_part_of_the_tag_when_it_has_a_letter()
    {
        var stages = ShippedDefinitions.Payload("data-source", "classification-group-tag")["parameters"]!["stages"]!.AsArray();
        var tags = new[] { "80-PSH-601305", "81-psh-2", "80-123-9", "NOTAG", "82--PSH-7", " ", "83-شیر-1", "84-۱۲۳-1" }.Select((t, i) => new Dictionary<string, object?> { ["id"] = i, ["tag-number"] = t }).ToList();

        var rows = RowsPipelineStages.Run(stages, tags, new Dictionary<int, List<Dictionary<string, object?>>>(), new Dictionary<string, object?>(), new DateTime(2026, 12, 23));

        Assert.Equal(new[] { "PSH", "no-pattern", "شیر" }, rows.Select(r => (string)r["key"]!));
        Assert.Equal(new[] { 3, 3, 1 }, rows.Select(r => Convert.ToInt32(r["count"])));   // PSH three times (an empty part is skipped), three tags without a pattern (digits of any alphabet are none), a Persian part (SCRUM-1385); a blank tag is left out
        Assert.All(rows, r => Assert.Equal("Top unclassified tag patterns", r["group"]));
    }
}
