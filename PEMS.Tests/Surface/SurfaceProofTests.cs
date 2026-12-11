using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Tests.Surface;

/// <summary>
/// SCRUM-1283: the parity check catches real losses. A copy of the survey definitions loses one form field, one permission of a button's action and one role grant; the check reports
/// exactly those three things, and nothing else, against the surface of the shipped survey module. Also the rules of the comparison itself.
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
        // the button's action: its permission is gone, so roles without the write permission may now run it
        Assert.Contains(groups["address /a/" + ButtonAction], d => d.Pointer == SurfaceDiff.Pointer("addresses", "/a/" + ButtonAction, "permission") && d.New is null);
        Assert.Contains(groups["address /a/" + ButtonAction], d => d.Pointer.StartsWith("/roles/", StringComparison.Ordinal) && d.Old is null);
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
            new AcceptedChange(SurfaceDiff.Pointer("addresses", "/p/b/c"), JsonNode.Parse("""{"kind":"page"}"""), null, "removed", "SCRUM-2"),
            new AcceptedChange(SurfaceDiff.Pointer("addresses", "/p/new"), null, JsonNode.Parse("""{"kind":"page"}"""), "added", "SCRUM-3"),
            new AcceptedChange(SurfaceDiff.Pointer("addresses", "/p/a", "layout"), JsonValue.Create("list-page"), null, "stale", "SCRUM-4"),
        ], out var stale);
        Assert.Equal("""{"addresses":{"/p/a":{"permission":"m.view"},"/p/new":{"kind":"page"}}}""", applied.ToJsonString());
        Assert.Equal(["/addresses/~1p~1a/layout"], stale.Select(s => s.Split(':')[0]));
        Assert.Throws<InvalidOperationException>(() => SurfaceDiff.ReadAccepted("""[{"pointer":"/a","old":1,"new":2,"reason":"","jira":"SCRUM-1"}]"""));
        Assert.Throws<InvalidOperationException>(() => SurfaceDiff.ReadAccepted("""[{"pointer":"/a","old":1,"new":2,"reason":"r","jira":"none"}]"""));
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
}
