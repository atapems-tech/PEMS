using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>Who may write, as the shipped definitions say it: no write is open by oversight, and no duty rule stands only in a list.</summary>
public class WriteRightsShippedTests
{
    private static readonly string[] Unrecorded = ["Production.Create", "Production.Edit"];   // the approval asks, nothing records them yet

    [Fact]
    public async Task Every_write_to_a_model_open_to_everyone_names_its_right_or_says_it_is_open()
    {
        var check = new OpenWriteCheck(new StubDefinitionStore([.. ShippedDefinitions.All("model")
            .Select(m => new PublishedDefinition("model", m.Key, "core", 1, m.PayloadJson, "hash"))]));
        var open = new List<string>();
        foreach (var action in ShippedDefinitions.All("action"))
            if ((await check.CheckAsync("core", action.Key, action.PayloadJson)).Count > 0) open.Add(action.Key);
        Assert.Empty(open);
    }

    [Theory]
    [InlineData("""{ "handler": "record.update" }""", ModelOpenAccess.Edit)]
    [InlineData("""{ "handler": "record.delete" }""", ModelOpenAccess.Delete)]
    [InlineData("""{ "handler": "record.update", "permission": "Equipment.Edit" }""", null)]
    [InlineData("""{ "handler": "record.update", "parameters": { "gate": "edit" } }""", null)]
    [InlineData("""{ "handler": "record.update", "open": true }""", null)]
    [InlineData("""{ "handler": "rows.read" }""", null)]
    public void A_write_without_a_word_about_who_may_is_found(string action, string? verb)
        => Assert.Equal(verb, OpenWriteCheck.Unsaid(JsonNode.Parse(action)!.AsObject()));

    [Fact]
    public void Both_duties_of_every_rule_are_reached_by_a_step()
    {
        var steps = ShippedDefinitions.Containers("model", "module").SelectMany(Objects).ToList();
        HashSet<string> Named(string handler) => steps.Where(s => (string?)s["handler"] == handler).Select(s => s["parameters"] as JsonObject ?? s)
            .Select(p => $"{p["resource"]}.{p["action"]}").ToHashSet();
        var (asked, done) = (Named(AccessCheckAction.HandlerKey), Named(AccessRecordAction.HandlerKey));
        var rules = steps.SelectMany(s => s["separationOfDuties"] as JsonArray ?? []).Select(r => ((string)r!["first"]!, (string)r["second"]!)).ToList();
        Assert.NotEmpty(rules);
        Assert.Empty(rules.Where(r => !asked.Contains(r.Item2) || (!done.Contains(r.Item1) && !Unrecorded.Contains(r.Item1))));
    }

    private static IEnumerable<JsonObject> Objects(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => Objects(p.Value)).Prepend(o),
        JsonArray list => list.SelectMany(Objects),
        _ => [],
    };
}
