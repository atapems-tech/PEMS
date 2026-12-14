using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Tests.Surface;

/// <summary>
/// SCRUM-1283: the parity check catches real losses. In a model module, a copy of the survey definitions loses one form field, one permission of a button's action and one role grant; the check reports
/// exactly those three things (the action's own gate still holds, so no role gains it), and nothing else, against the surface of the shipped survey module. In a record-type module (corp-strategy), five losses and one widening are each
/// reported as their own change. Also the rules of the comparison itself (accepted changes, whole removals, order lists).
/// </summary>
[Collection(SurfaceCollection.Name)]
public sealed class SurfaceProofTests(SurfaceFixture fixture)
{
    private const string Module = "survey";
    private const string FormScreen = "survey.question.form";      // its own form: the question form at /f/survey.question, /survey/question/new ...
    private const string LostField = "text-fa";
    private const string ButtonAction = "survey.campaign.create";   // the save button of the new-campaign form posts to it
    private const string GrantPermission = "survey.question.read";
    private const string LostRole = "Survey.Respondent";

    private static JsonObject Payload(PublishedDefinition d) => (JsonObject)JsonNode.Parse(d.PayloadJson)!;

    /// <summary>The three losses, made on a copy of the shipped definitions as they are read; every other definition is served unchanged.</summary>
    private static PublishedDefinition? Lose(PublishedDefinition d)
    {
        switch (d.Kind, d.Key)
        {
            case ("screen", FormScreen):
            {
                var p = Payload(d);
                var fields = (JsonArray)p["form"]!["fields"]!;
                var field = fields.OfType<JsonObject>().Single(f => (string?)f["name"] == LostField);
                fields.Remove(field);
                if (p["form"]!["modes"] is JsonObject modes)
                    foreach (var (_, mode) in modes) (mode?["fields"] as JsonObject)?.Remove(LostField);
                return d with { PayloadJson = p.ToJsonString() };
            }
            case ("action", ButtonAction):
            {
                var p = Payload(d);
                Assert.NotNull(p["permission"]);
                p.Remove("permission");
                return d with { PayloadJson = p.ToJsonString() };
            }
            case ("permission-set", _) when d.Key.StartsWith(Module + "-", StringComparison.Ordinal):
            {
                var p = Payload(d);
                var grant = ((JsonArray)p["grants"]!).OfType<JsonObject>().Single(g => (string?)g["permission"] == GrantPermission);
                var roles = (JsonArray)grant["roles"]!;
                roles.Remove(roles.Single(r => (string?)r == LostRole));
                return d with { PayloadJson = p.ToJsonString() };
            }
            default:
                return d;
        }
    }

    [Fact]
    public async Task Removing_a_field_a_button_permission_and_a_role_grant_is_reported_as_exactly_those_three()
    {
        var before = await fixture.SurfaceAsync(Module);
        using var lossy = await SurfaceWorld.CreateAsync(Lose);
        var after = await new SurfaceExtractor(lossy).ExtractAsync(Module);

        var differences = SurfaceDiff.Compare(before, after);
        var groups = SurfaceDiff.Group(differences);
        var report = SurfaceDiff.Report(Module, differences, []);
        Assert.True(groups.Keys.SequenceEqual(new[] { "address /a/" + ButtonAction, "field " + LostField, "role " + LostRole }, StringComparer.Ordinal), report);

        // the field: gone from the question form in both modes, and from nowhere else
        Assert.All(groups["field " + LostField], d => { Assert.Null(d.New); Assert.Contains("/fields/" + LostField, d.Pointer, StringComparison.Ordinal); });
        Assert.Contains(groups["field " + LostField], d => d.Pointer == SurfaceDiff.Pointer("addresses", "/f/survey.question", "fields", LostField));
        Assert.Contains(groups["field " + LostField], d => d.Pointer == SurfaceDiff.Pointer("addresses", "/f/survey.question/{id}", "fields", LostField));
        // the button's action: its permission is gone; the handler's own gate (the model's write right, asked by ActionExecutor.AccessAsync as by the run) still refuses the roles
        // without it, so the loss is reported on the action and no role gains it
        Assert.Contains(groups["address /a/" + ButtonAction], d => d.Pointer == SurfaceDiff.Pointer("addresses", "/a/" + ButtonAction, "permission") && d.New is null);
        Assert.DoesNotContain(differences, d => SurfaceDiff.Widens(d.Old, d.New, d.Pointer));
        // the grant: the respondent no longer opens the questions (the list, its slug address, its rows)
        var lost = groups["role " + LostRole];
        Assert.All(lost, d => { Assert.StartsWith(SurfaceDiff.Pointer("roles", LostRole), d.Pointer, StringComparison.Ordinal); Assert.Null(d.New); });
        Assert.Contains(lost, d => d.Pointer == SurfaceDiff.Pointer("roles", LostRole, "may", "/p/survey.question"));
        Assert.Contains(lost, d => d.Pointer == SurfaceDiff.Pointer("roles", LostRole, "may", "/survey/question"));
        Assert.Contains(lost, d => d.Pointer == SurfaceDiff.Pointer("roles", LostRole, "may", "/d/survey.question"));

        // and the parity check fails on them until they are accepted, one entry each
        var accepted = differences.Select(d => new AcceptedChange(d.Pointer, d.Old, d.New, "the proof", "SCRUM-1283")).ToList();
        var expected = SurfaceDiff.Apply(before, accepted, out var stale);
        Assert.Empty(stale);
        Assert.Empty(SurfaceDiff.Compare(expected, after));
    }

    // ------------------------------------------------------------------ a record-type module: corp-strategy

    private const string Corp = "corp-strategy";
    private const string CostForm = "corp-strategy-action-cost";            // its amount field has a min; the proof adds a repeating-row field to it
    private const string CostPage = "corp-strategy-action-cost";            // its details page part "record" gets a permission in the base
    private const string CostDetails = "/p/corp-strategy-action-cost-details";
    private const string ActionPage = "corp-strategy-action";               // its grid's toggle row action gets a permission in the base
    private const string Access = "corp-strategy-access";
    private const string LostGrantRole = "CorpStrategy.UnitRep";           // loses CorpStrategy.UnitEdit
    private const string WidenedRole = "CorpStrategy.Viewer";              // gains CorpStrategy.Edit
    private const string RuleField = "amount";
    private const string RowsField = "costLines";
    private const string RowActions = "_actions";                          // the grid column that holds the row actions

    private static PublishedDefinition With(PublishedDefinition d, Action<JsonObject> change)
    {
        var p = Payload(d);
        change(p);
        return d with { PayloadJson = p.ToJsonString() };
    }

    /// <summary>Every object of a payload that <paramref name="match"/> takes.</summary>
    private static List<JsonObject> Find(JsonNode? node, Func<JsonObject, bool> match)
    {
        var found = new List<JsonObject>();
        void Walk(JsonNode? n)
        {
            switch (n)
            {
                case JsonObject o: if (match(o)) found.Add(o); foreach (var (_, v) in o) Walk(v); break;
                case JsonArray a: foreach (var v in a) Walk(v); break;
            }
        }
        Walk(node);
        return found;
    }

    /// <summary>
    /// corp-strategy as a record-type module that has every feature the losses need: the shipped package with a permission on a page part (the record part of the cost details), a permission on
    /// a row action (the toggle of the actions grid, kept or dropped by the renderer's KeepPermittedActionsAsync) and a repeating-row field on the cost form (the module ships none of these today).
    /// </summary>
    private static PublishedDefinition? Base(PublishedDefinition d) => (d.Kind, d.Key) switch
    {
        ("page", CostPage) => With(d, p => Assert.Single(Find(p, o => (string?)o["id"] == "record" && o["component"] is not null))["permission"] = "CorpStrategy.Edit"),
        ("page", ActionPage) => With(d, p => Assert.Single(Find(p, o => (string?)o["key"] == "toggle" && o["url"] is not null))["permission"] = "CorpStrategy.Edit"),
        ("form", CostForm) => With(d, p => ((JsonArray)p["fields"]!).Add(JsonNode.Parse($$$"""
            {"name":"{{{RowsField}}}","label":{"en":"Cost lines","fa":"سطرهای هزینه"},"kind":"textArea","itemRows":{"columns":[
              {"key":"what","label":{"en":"What","fa":"چه"}},{"key":"howMuch","label":{"en":"How much","fa":"چقدر"},"kind":"number"}]}}
            """))),
        _ => d,
    };

    /// <summary>The five losses and the one widening, made over <see cref="Base"/>; every other definition is served as in the base.</summary>
    private static PublishedDefinition? LoseCorp(PublishedDefinition shipped)
    {
        var d = Base(shipped)!;
        return (d.Kind, d.Key) switch
        {
            ("permission-set", Access) => With(d, p =>
            {
                var grants = ((JsonArray)p["grants"]!).OfType<JsonObject>().ToList();
                var unitEdit = (JsonArray)grants.Single(g => (string?)g["permission"] == "CorpStrategy.UnitEdit")["roles"]!;
                unitEdit.Remove(unitEdit.Single(r => (string?)r == LostGrantRole));                                        // 1. a role removed from a grant
                ((JsonArray)grants.Single(g => (string?)g["permission"] == "CorpStrategy.Edit")["roles"]!).Add(WidenedRole);   // 6. the widening
            }),
            ("page", CostPage) => With(d, p => Find(p, o => (string?)o["id"] == "record" && o["component"] is not null).Single().Remove("permission")),   // 2. a part's permission
            ("page", ActionPage) => With(d, p => Find(p, o => (string?)o["key"] == "toggle" && o["url"] is not null).Single().Remove("permission")),      // 3. a row action's permission
            ("form", CostForm) => With(d, p =>
            {
                Find(p, o => (string?)o["name"] == RuleField && o["min"] is not null).ForEach(f => f.Remove("min"));                                       // 4. a validation rule
                var columns = (JsonArray)Find(p, o => (string?)o["name"] == RowsField).Single()["itemRows"]!["columns"]!;
                columns.Remove(columns.OfType<JsonObject>().Single(c => (string?)c["key"] == "howMuch"));                                                 // 5. a repeating-row sub-field
            }),
            _ => d,
        };
    }

    [Fact]
    public async Task Five_losses_and_a_widening_in_a_record_type_module_are_each_reported_as_their_own_change()
    {
        using var baseWorld = await SurfaceWorld.CreateAsync(Base);
        var before = await new SurfaceExtractor(baseWorld).ExtractAsync(Corp);
        using var lossy = await SurfaceWorld.CreateAsync(LoseCorp);
        var after = await new SurfaceExtractor(lossy).ExtractAsync(Corp);

        var differences = SurfaceDiff.Compare(before, after);
        var groups = SurfaceDiff.Group(differences);
        var report = SurfaceDiff.Report(Corp, differences, []);
        string[] expected = ["address " + CostDetails, "field " + RowActions, "field " + RowsField, "field " + RuleField, "role " + LostGrantRole, "role " + WidenedRole];
        Assert.True(groups.Keys.SequenceEqual(expected.Order(StringComparer.Ordinal), StringComparer.Ordinal), report);

        // 1. the grant: the unit rep no longer creates or edits cost lines, and gains nothing
        var lost = groups["role " + LostGrantRole];
        Assert.All(lost, d => { Assert.StartsWith(SurfaceDiff.Pointer("roles", LostGrantRole), d.Pointer, StringComparison.Ordinal); Assert.False(SurfaceDiff.Widens(d.Old, d.New, d.Pointer)); });
        Assert.Contains(lost, d => d.Pointer == SurfaceDiff.Pointer("roles", LostGrantRole, "may", "/a/corp-strategy-action-cost-create") && d.New is null);
        // 2. the part: its permission is gone, and the roles without CorpStrategy.Edit now see it (a widening reported with the address)
        var part = groups["address " + CostDetails];
        Assert.Contains(part, d => d.Pointer == SurfaceDiff.Pointer("addresses", CostDetails, "parts", "record", "permission") && d.New is null);
        Assert.Contains(part, d => d.Pointer.StartsWith("/roles/", StringComparison.Ordinal) && SurfaceDiff.Widens(d.Old, d.New, d.Pointer));
        // 3. the row action: its permission is gone from the row actions of the grid's actions column, and the renderer now keeps it for the roles it dropped it for (reported with it)
        var row = groups["field " + RowActions];
        Assert.Contains(row, d => d.Pointer.StartsWith(SurfaceDiff.Pointer("addresses", "/p/" + ActionPage, "parts"), StringComparison.Ordinal)
            && d.Old?.ToJsonString().Contains("\"permission\":\"CorpStrategy.Edit\"", StringComparison.Ordinal) == true
            && d.New?.ToJsonString().Contains("\"permission\":\"CorpStrategy.Edit\"", StringComparison.Ordinal) == false);
        Assert.Contains(row, d => d.Pointer.StartsWith("/roles/", StringComparison.Ordinal) && d.Pointer.EndsWith("/toggle", StringComparison.Ordinal) && d.Old is null);
        // 4. the rule: min is gone from the amount field of both modes of the form
        Assert.All(groups["field " + RuleField], d => { Assert.EndsWith("/fields/" + RuleField + "/min", d.Pointer, StringComparison.Ordinal); Assert.Null(d.New); });
        Assert.Contains(groups["field " + RuleField], d => d.Pointer == SurfaceDiff.Pointer("addresses", "/f/" + CostForm, "fields", RuleField, "min"));
        // 5. the sub-field: a column of the repeating rows is gone
        Assert.All(groups["field " + RowsField], d => Assert.Contains("/fields/" + RowsField + "/itemRows/columns", d.Pointer, StringComparison.Ordinal));
        // 6. the widening: the viewer gains what CorpStrategy.Edit opens, and it is reported as a widening (a loss), never as an improvement
        var widened = groups["role " + WidenedRole];
        Assert.All(widened, d => Assert.True(SurfaceDiff.Widens(d.Old, d.New, d.Pointer), d.Pointer));
        Assert.Contains("WIDENS", report, StringComparison.Ordinal);

        // accepting them: the whole-role removal rule does not apply (no whole role or address goes), and the applied list names every removal and widening
        var accepted = differences.Select(d => new AcceptedChange(d.Pointer, d.Old, d.New, "the proof", "SCRUM-1283", AcceptedChange.Change)).ToList();
        var applied = SurfaceDiff.Apply(before, accepted, out var stale, out var listed);
        Assert.Empty(stale);
        Assert.Empty(SurfaceDiff.Compare(applied, after));
        Assert.Contains(listed, l => l.StartsWith("widening", StringComparison.Ordinal) && l.Contains(WidenedRole, StringComparison.Ordinal));
        Assert.Contains(listed, l => l.StartsWith("removal", StringComparison.Ordinal) && l.Contains(LostGrantRole, StringComparison.Ordinal));
    }

    [Fact]
    public void A_whole_address_role_or_collection_is_taken_away_only_by_a_removal_with_its_scrum_key()
    {
        var golden = JsonNode.Parse("""{"addresses":{"/p/a":{"kind":"page"}},"roles":{"R":{"may":{"/p/a":true}}},"menus":{"m":{}}}""")!;
        AcceptedChange Entry(string pointer, JsonNode? old, string kind) => new(pointer, old, null, "gone", "SCRUM-7", kind);
        SurfaceDiff.Apply(golden, [
            Entry(SurfaceDiff.Pointer("addresses", "/p/a"), JsonNode.Parse("""{"kind":"page"}"""), AcceptedChange.Change),
            Entry(SurfaceDiff.Pointer("roles", "R"), JsonNode.Parse("""{"may":{"/p/a":true}}"""), AcceptedChange.Improvement),
            Entry(SurfaceDiff.Pointer("menus"), JsonNode.Parse("""{"m":{}}"""), AcceptedChange.Change),
        ], out var refused, out _);
        Assert.Equal(3, refused.Count);
        Assert.All(refused, r => Assert.Contains("\"kind\": \"removal\"", r, StringComparison.Ordinal));
        var applied = SurfaceDiff.Apply(golden, [
            Entry(SurfaceDiff.Pointer("addresses", "/p/a"), JsonNode.Parse("""{"kind":"page"}"""), AcceptedChange.Removal),
            Entry(SurfaceDiff.Pointer("roles", "R"), JsonNode.Parse("""{"may":{"/p/a":true}}"""), AcceptedChange.Removal),
        ], out var none, out var listed);
        Assert.Empty(none);
        Assert.Equal("""{"addresses":{},"roles":{},"menus":{"m":{}}}""", applied.ToJsonString());
        Assert.Equal(2, listed.Count(l => l.StartsWith("removal", StringComparison.Ordinal)));
        Assert.Throws<InvalidOperationException>(() => SurfaceDiff.ReadAccepted("""[{"pointer":"/a","old":1,"new":2,"reason":"r","jira":"SCRUM-1"}]"""));            // no kind
        Assert.Throws<InvalidOperationException>(() => SurfaceDiff.ReadAccepted("""[{"pointer":"/a","old":1,"new":2,"reason":"r","jira":"SCRUM-1","kind":"fix"}]"""));
        Assert.Single(SurfaceDiff.ReadAccepted("""[{"pointer":"/a","old":1,"new":2,"reason":"r","jira":"SCRUM-1","kind":"improvement"}]"""));
    }

    [Fact]
    public void An_order_list_differs_only_when_the_common_entries_move()
    {
        JsonNode Surface(params string[] order) => new JsonObject { ["a"] = new JsonObject { ["fieldOrder"] = new JsonArray(order.Select(o => (JsonNode?)o).ToArray()) } };
        Assert.Empty(SurfaceDiff.Compare(Surface("x", "y", "z"), Surface("x", "z")));          // y removed: reported where y is described
        Assert.Empty(SurfaceDiff.Compare(Surface("x", "z"), Surface("x", "w", "z")));          // w added
        Assert.Single(SurfaceDiff.Compare(Surface("x", "y", "z"), Surface("y", "x", "z")));    // moved
        Assert.Single(SurfaceDiff.Compare(new JsonObject { ["list"] = new JsonArray("x", "y") }, new JsonObject { ["list"] = new JsonArray("x") }));   // any other array is a value
    }

    [Fact]
    public void An_accepted_change_applies_only_over_the_value_it_names()
    {
        var golden = JsonNode.Parse("""{"addresses":{"/p/a":{"permission":"m.read"},"/p/b/c":{"kind":"page"}}}""")!;
        var applied = SurfaceDiff.Apply(golden, [
            new AcceptedChange(SurfaceDiff.Pointer("addresses", "/p/a", "permission"), JsonValue.Create("m.read"), JsonValue.Create("m.view"), "renamed", "SCRUM-1"),
            new AcceptedChange(SurfaceDiff.Pointer("addresses", "/p/b/c"), JsonNode.Parse("""{"kind":"page"}"""), null, "removed", "SCRUM-2", AcceptedChange.Removal),
            new AcceptedChange(SurfaceDiff.Pointer("addresses", "/p/new"), null, JsonNode.Parse("""{"kind":"page"}"""), "added", "SCRUM-3"),
            new AcceptedChange(SurfaceDiff.Pointer("addresses", "/p/a", "layout"), JsonValue.Create("list-page"), null, "stale", "SCRUM-4"),
        ], out var stale);
        Assert.Equal("""{"addresses":{"/p/a":{"permission":"m.view"},"/p/new":{"kind":"page"}}}""", applied.ToJsonString());
        Assert.Equal(["/addresses/~1p~1a/layout"], stale.Select(s => s.Split(':')[0]));
        Assert.Throws<InvalidOperationException>(() => SurfaceDiff.ReadAccepted("""[{"pointer":"/a","old":1,"new":2,"reason":"","jira":"SCRUM-1","kind":"change"}]"""));
        Assert.Throws<InvalidOperationException>(() => SurfaceDiff.ReadAccepted("""[{"pointer":"/a","old":1,"new":2,"reason":"r","jira":"none","kind":"change"}]"""));
    }

    [Fact]
    public void A_role_change_is_reported_with_the_address_that_changed_else_as_the_role()
    {
        var groups = SurfaceDiff.Group([
            new SurfaceDifference(SurfaceDiff.Pointer("addresses", "/a/x", "permission"), JsonValue.Create("p"), null),
            new SurfaceDifference(SurfaceDiff.Pointer("roles", "R", "may", "/a/x"), null, JsonValue.Create(true)),
            new SurfaceDifference(SurfaceDiff.Pointer("roles", "R", "may", "/p/y"), JsonValue.Create(true), null),
            new SurfaceDifference(SurfaceDiff.Pointer("addresses", "/f/z", "fields", "f1", "required"), JsonValue.Create(true), null),
            new SurfaceDifference(SurfaceDiff.Pointer("addresses", "/p/z", "parts", "grid", "columns", "f1"), JsonNode.Parse("{}"), null),
        ]);
        Assert.Equal(["address /a/x", "field f1", "role R"], groups.Keys);
        Assert.Equal(2, groups["address /a/x"].Count);
        Assert.Equal(2, groups["field f1"].Count);
    }

    [Fact]
    public void A_replaced_collection_or_role_is_walked_key_by_key_for_whole_removals_and_widenings()
    {
        // SCRUM-1301: a change or improvement that replaces /roles or /addresses with fewer roles or addresses takes them away as a whole: refused unless it is a removal
        var golden = JsonNode.Parse("""{"addresses":{"/p/a":{"kind":"page"},"/p/b":{"kind":"page"}},"roles":{"R":{"may":{"/p/a":true}},"S":{"may":{"/p/b":true}}}}""")!;
        SurfaceDiff.Apply(golden, [
            new AcceptedChange(SurfaceDiff.Pointer("roles"), golden["roles"]!.DeepClone(), JsonNode.Parse("""{"R":{"may":{"/p/a":true}}}"""), "fewer roles", "SCRUM-7"),
            new AcceptedChange(SurfaceDiff.Pointer("addresses"), golden["addresses"]!.DeepClone(), JsonNode.Parse("""{"/p/a":{"kind":"page"}}"""), "fewer addresses", "SCRUM-7", AcceptedChange.Improvement),
            new AcceptedChange(SurfaceDiff.Pointer("roles"), golden["roles"]!.DeepClone(), JsonNode.Parse("""{"R":{"may":{"/p/a":true}},"S":{}}"""), "an emptied role", "SCRUM-7"),
        ], out var refused, out _);
        Assert.Equal(3, refused.Count);
        Assert.Contains(refused, r => r.Contains("the whole role S", StringComparison.Ordinal));
        Assert.Contains(refused, r => r.Contains("the whole address /p/b", StringComparison.Ordinal));
        var applied = SurfaceDiff.Apply(golden, [
            new AcceptedChange(SurfaceDiff.Pointer("roles"), golden["roles"]!.DeepClone(), JsonNode.Parse("""{"R":{"may":{"/p/a":true}}}"""), "S retired", "SCRUM-7", AcceptedChange.Removal),
        ], out var none, out _);
        Assert.Empty(none);
        Assert.Equal("""{"R":{"may":{"/p/a":true}}}""", applied["roles"]!.ToJsonString());
        // the same keys with other values is not a whole removal
        SurfaceDiff.Apply(golden, [
            new AcceptedChange(SurfaceDiff.Pointer("addresses"), golden["addresses"]!.DeepClone(), JsonNode.Parse("""{"/p/a":{"kind":"form"},"/p/b":{"kind":"page"}}"""), "kind", "SCRUM-7"),
        ], out var kept, out _);
        Assert.Empty(kept);

        // anything added under /roles, at any depth, is a widening: listed and marked WIDENS
        var roles = golden["roles"]!;
        Assert.True(SurfaceDiff.Widens(roles, JsonNode.Parse("""{"R":{"may":{"/p/a":true}},"S":{"may":{"/p/b":true}},"T":{"may":{"/p/a":true}}}"""), SurfaceDiff.Pointer("roles")));   // a new role
        Assert.True(SurfaceDiff.Widens(roles, JsonNode.Parse("""{"R":{"may":{"/p/a":true,"/p/b":true}},"S":{"may":{"/p/b":true}}}"""), SurfaceDiff.Pointer("roles")));            // R reaches more
        Assert.True(SurfaceDiff.Widens(roles["R"], JsonNode.Parse("""{"may":{"/p/a":true},"shows":{"/p/a":true}}"""), SurfaceDiff.Pointer("roles", "R")));                      // R is shown more
        Assert.True(SurfaceDiff.Widens(JsonNode.Parse("""{"/p/a":false}"""), JsonNode.Parse("""{"/p/a":true}"""), SurfaceDiff.Pointer("roles", "R", "may")));                    // false turned true
        Assert.True(SurfaceDiff.Widens(null, JsonNode.Parse("""{"R":{"may":{"/p/a":true}}}"""), SurfaceDiff.Pointer("roles")));                                                  // a /roles that was not there
        Assert.False(SurfaceDiff.Widens(roles, JsonNode.Parse("""{"R":{"may":{}},"S":{"may":{"/p/b":true}}}"""), SurfaceDiff.Pointer("roles")));                                 // R reaches less
        Assert.False(SurfaceDiff.Widens(golden["addresses"], JsonNode.Parse("""{"/p/c":{"kind":"page"}}"""), SurfaceDiff.Pointer("addresses")));                                 // not under /roles
        SurfaceDiff.Apply(golden, [
            new AcceptedChange(SurfaceDiff.Pointer("roles", "R"), roles["R"]!.DeepClone(), JsonNode.Parse("""{"may":{"/p/a":true,"/p/b":true}}"""), "R opens b", "SCRUM-7"),
        ], out var fine, out var listed);
        Assert.Empty(fine);
        Assert.Contains(listed, l => l.StartsWith("widening /roles/R ", StringComparison.Ordinal));
    }
}
