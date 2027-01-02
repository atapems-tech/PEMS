using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Licensing.Formats;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1593: what the client and the product both changed is told with its three sides and settled by a choice of the supplier only. Synthetic definitions.</summary>
public sealed class DefinitionConflictsTests
{
    private static JsonObject Json(string text) => (JsonObject)JsonNode.Parse(text)!;

    private static JsonObject Model(string titleField = "name", string icon = "a", string form = "New", string edit = "Edit")
        => Json($$"""
        { "model": { "module": "desk", "slug": "item", "titleField": "{{titleField}}" }, "list": { "icon": "{{icon}}" },
          "forms": { "item.new": { "title": { "en": "{{form}}" }, "payload": { "fields": [] } }, "item.edit": { "title": { "en": "{{edit}}" }, "payload": { "fields": [] } } } }
        """);

    private static (JsonObject Result, ShipDecisions Told, bool IsDecided) Ship(JsonObject before, JsonObject mine, JsonObject now, params ConflictDecision[] made)
    {
        var decisions = new ShipDecisions();
        decisions.Begin(made, mustFit: true);
        var done = DefinitionConflicts.Upgrade("model", "desk.item", before, mine, now, own => DefinitionMembers.Upgrade("model", "desk.item", before, own, now), decisions);
        return (Json(done.PayloadJson), decisions, done.IsDecided);
    }

    [Fact]
    public void What_only_one_side_changed_is_merged_and_is_no_conflict()
    {
        var (result, told, _) = Ship(Model(), Model(form: "Mine"), Model(edit: "Ours", icon: "b"));
        Assert.Empty(told.Open);
        Assert.Null(told.Refusal());
        Assert.Equal(("Mine", "Ours", "b"), ((string)result["forms"]!["item.new"]!["title"]!["en"]!, (string)result["forms"]!["item.edit"]!["title"]!["en"]!, (string)result["list"]!["icon"]!));
    }

    [Fact]
    public void Two_parts_of_the_head_changed_by_one_side_each_are_both_kept()
    {
        var (result, told, _) = Ship(Model(), Model(icon: "mine"), Model(titleField: "code"));
        Assert.Empty(told.Open);
        Assert.Equal(("mine", "code"), ((string)result["list"]!["icon"]!, (string)result["model"]!["titleField"]!));
    }

    [Fact]
    public void A_part_both_changed_is_open_with_its_three_sides_and_the_clients_stays()
    {
        var (result, told, _) = Ship(Model(), Model(form: "Mine", icon: "mine"), Model(form: "Ours", icon: "ours"));
        Assert.Equal(["model/desk.item#/forms/item.new", "model/desk.item#/list"], told.Open.Select(c => c.Place));
        var form = told.Open[0];
        Assert.Equal(("New", "Mine", "Ours"), ((string)Json(form.Before!)["title"]!["en"]!, (string)Json(form.Client!)["title"]!["en"]!, (string)Json(form.Product!)["title"]!["en"]!));
        Assert.Equal("Mine", (string)result["forms"]!["item.new"]!["title"]!["en"]!);
        Assert.Contains("item.new", told.Refusal());
    }

    [Theory]
    [InlineData(ConflictChoice.Client, null, "Mine")]
    [InlineData(ConflictChoice.Product, null, "Ours")]
    [InlineData(ConflictChoice.Edited, """{"title":{"en":"Both"},"payload":{"fields":[]}}""", "Both")]
    public void A_choice_is_applied_and_closes_the_conflict(ConflictChoice choice, string? content, string shown)
    {
        var (before, mine, now) = (Model(), Model(form: "Mine"), Model(form: "Ours"));
        var open = Assert.Single(Ship(before, mine, now).Told.Open);
        var (result, told, isDecided) = Ship(before, mine, now, new ConflictDecision(open.Place, open.Seal, choice, content));
        Assert.Equal((shown, true, 0, 1), ((string)result["forms"]!["item.new"]!["title"]!["en"]!, isDecided, told.Open.Count, told.Applied.Count));
        Assert.Null(told.Refusal());
    }

    [Fact]
    public void A_choice_counts_only_for_the_part_that_was_reported()
    {
        var open = Assert.Single(Ship(Model(), Model(form: "Mine"), Model(form: "Ours")).Told.Open);
        var (result, told, _) = Ship(Model(), Model(form: "Changed again"), Model(form: "Ours"), new ConflictDecision(open.Place, open.Seal, ConflictChoice.Product));
        Assert.Single(told.Open);
        Assert.Equal("Changed again", (string)result["forms"]!["item.new"]!["title"]!["en"]!);
    }

    [Fact]
    public void A_part_one_side_took_away_and_the_other_changed_is_a_conflict()
    {
        var mine = Model();
        ((JsonObject)mine["forms"]!).Remove("item.new");
        var open = Assert.Single(Ship(Model(), mine, Model(form: "Ours")).Told.Open);
        Assert.Null(open.Client);
        Assert.Equal("Ours", (string)Ship(Model(), mine, Model(form: "Ours"), new ConflictDecision(open.Place, open.Seal, ConflictChoice.Product)).Result["forms"]!["item.new"]!["title"]!["en"]!);
    }

    [Fact]
    public void Of_the_rows_of_a_list_only_the_names_are_told()
    {
        static JsonObject Module(string row) => Json($$"""{ "module": { "slug": "desk" }, "seed": { "levels": { "payload": { "lists": { "level": { "rows": "{{row}}" } } } } } }""");
        var decisions = new ShipDecisions();
        decisions.Begin([], mustFit: true);
        var (before, mine, now) = (Module("old"), Module("private"), Module("ours"));
        DefinitionConflicts.Upgrade("module", "desk", before, mine, now, own => DefinitionMembers.Upgrade("module", "desk", before, own, now), decisions);
        var open = Assert.Single(decisions.Open);
        Assert.DoesNotContain("private", System.Text.Json.JsonSerializer.Serialize(open));
        Assert.Contains(open.Fields!, f => f.EndsWith("/rows", StringComparison.Ordinal));
        Assert.False(new ConflictDecision(open.Place, open.Seal, ConflictChoice.Edited, "{}").IsFor(open));
    }

    [Fact]
    public void A_row_both_changed_is_a_conflict_and_one_the_product_left_alone_is_not()
    {
        static Dictionary<string, string?> Values(string name) => new() { ["name"] = name };
        static RowPlan Plan(string shipped, string stored, string written) => Assert.Single(ReferenceDataSync.Plan([new ShippedRow("KG", DataOwners.Platform, Values(shipped))],
            [new StoredRow("KG", DataOwners.Platform, Values(stored), ReferenceDataSync.Fingerprint(Values(written)), true, true)], ["KG"]));
        Assert.Null(Plan("old", "mine", "old").ConflictIn("unit"));
        var conflict = Plan("ours", "mine", "old").ConflictIn("unit")!;
        Assert.Equal(("reference-data/unit#KG", "name"), (conflict.Place, Assert.Single(conflict.Fields!)));
    }
}
