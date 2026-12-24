using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1385: what lists, forms and pages of shipped definitions gave before their conversion and give again: one test per group of rows.</summary>
public sealed class ListsAndFormsShippedTests
{
    private static JsonObject At(string kind, string key, string path)
    {
        JsonNode node = ShippedDefinitions.ContainerPayload(kind, key);
        foreach (var part in path.Split('/')) node = node[part] ?? throw new InvalidOperationException($"{key}: {part} of {path} is missing.");
        return (JsonObject)node;
    }

    private static IEnumerable<JsonObject> Objects(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => Objects(p.Value)).Prepend(o),
        JsonArray a => a.SelectMany(Objects),
        _ => [],
    };

    private static JsonObject Named(JsonNode? list, string name, string property = "name") => ((JsonArray)list!).OfType<JsonObject>().Single(o => (string?)o[property] == name);

    // ---------------------------------------------------------------- work orders and work requests

    [Fact]
    public void The_completion_form_asks_for_the_failure_only_when_the_kind_of_work_has_one()
    {
        var form = At("module", "work", "forms/work-order-complete/payload");
        Assert.Equal("work-order-head", (string)form["load"]!["source"]!);
        Assert.Equal("work-order-type", (string)At("screen", "core.work-order-details", "sources/work-order-head/payload/parameters/as")["typeCode"]!);
        foreach (var name in new[] { "failureModeCode", "failureCauseCode", "rootCause", "downtimeHours", "failureEffect", "correctiveAction" })
        {
            var visible = (string)Named(form["fields"], name)["visible"]!;
            Assert.Contains("'Corrective'", visible); Assert.Contains("'Emergency'", visible); Assert.DoesNotContain("Preventive", visible);
        }
        Assert.Null(Named(form["fields"], "contractorName")["visible"]);
        Assert.Equal(["display-order", "name"], EntityJson.Names(At("module", "work", "sources/work-order-failure-mode-options-opts/payload/parameters")["order"]));
    }

    [Fact]
    public void A_work_order_shows_its_planned_window_in_one_line_and_a_work_request_is_submitted_with_one_click()
    {
        var head = Objects(ShippedDefinitions.ContainerPayload("screen", "core.work-order-details")).First(o => (string?)o["id"] == "head");
        Assert.Contains("plannedWindow", ((JsonArray)head["inputs"]!["fields"]!).Select(f => (string)f!["key"]!));
        var submit = Objects(ShippedDefinitions.ContainerPayload("screen", "core.work-request-details")).Single(o => (string?)o["key"] == "submit" && o["url"] is not null);
        Assert.Equal(("/a/work-request-workflow-action", "post", "{raw.instanceId}", "{id}"),
            ((string)submit["url"]!, (string)submit["method"]!, (string)submit["values"]!["id"]!, (string)submit["values"]!["actionType"]!));
    }
}
