using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Expressions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1067, SCRUM-1069, SCRUM-1070: a request of the shipped part catalogue: its route, its checks, who sees and changes it, its number, and the menu and rights of the module. No database.
/// </summary>
public sealed class PartCatalogueRequestShippedTests
{
    private const string Key = "part-catalogue.request";
    private static JsonObject Model => ShippedDefinitions.Payload("model", Key);
    private static JsonObject Module => ShippedDefinitions.ContainerPayload("module", "part-catalogue");
    private static ModelFlow Flow() { var head = ShippedFlows.Head(Key); return ModelFlow.Parse(head.Key, head.PayloadJson)!; }

    // ---- the route

    /// <summary>The stored steps of a request carry these keys.</summary>
    [Fact]
    public void The_eight_steps_keep_their_keys_and_their_order()
        => Assert.Equal(["DirectManager", "SuperiorManager", "MaintenanceSupervisor", "SparePartsSpecialist", "SourcingUnit", "CommodityGroupReview", "PartCataloguer", "InventoryControl"],
            Flow().Statuses.Where(s => s.Responsible).Select(s => s.Actors.Single().Key));

    [Theory]
    [InlineData("maintenance-supervisor", "is-critical", true, true)]
    [InlineData("maintenance-supervisor", "is-capital", true, true)]
    [InlineData("maintenance-supervisor", "is-critical", false, false)]
    [InlineData("spare-parts-specialist", "SectionNeedsSpareReview", true, true)]
    [InlineData("spare-parts-specialist", "SectionNeedsSpareReview", false, false)]
    [InlineData("sourcing-unit", "is-new-manufacturer", true, true)]
    [InlineData("sourcing-unit", "is-new-manufacturer", false, false)]
    [InlineData("inventory-control", "PlanningMethodCode", " a ", false)]
    [InlineData("inventory-control", "PlanningMethodCode", "B", true)]
    [InlineData("inventory-control", "PlanningMethodCode", null, true)]
    public void A_step_is_on_the_route_only_under_its_condition(string status, string fact, object? value, bool runs)
    {
        var record = new Dictionary<string, object?> { ["is-critical"] = null, ["is-capital"] = null, ["is-new-manufacturer"] = null, ["SectionNeedsSpareReview"] = null, ["PlanningMethodCode"] = null };
        record[fact] = value;
        var when = Flow().Status(status)!.Actors.Single().When!;
        Assert.Equal(runs, ExpressionCompiler.Compile(when, ["record"]).EvaluateCondition(new ExpressionContext(new Dictionary<string, object?> { ["record"] = record }, DateTime.Now)));
    }

    [Fact]
    public void A_request_without_a_manager_waits_and_a_return_needs_a_comment()
    {
        var flow = Flow();
        FlowTransition Of(string slug) => flow.Transitions.Single(t => t.Slug == slug);
        Assert.Equal(("block", "routing-block-reason", "PartCatalogue.Admin"), (Of("submit").Route!.Otherwise, Of("submit").Route!.Reason, Of("submit").Route!.Explain));
        Assert.Equal("blocked", Of("block").To);
        Assert.Null(Of("retry-routing").Route!.Otherwise);   // a new try that is still blocked is refused with its reason
        var root = JsonNode.Parse(ShippedFlows.Head(Key).PayloadJson)!;
        JsonObject Raw(string slug) => root["transitions"]!.AsArray().OfType<JsonObject>().Single(t => t["slug"]!.GetValue<string>() == slug);
        Assert.Equal("required", Raw("return")["comment"]!.GetValue<string>());
        Assert.True(ModelFlowRouting.ByGate(Raw("cancel")));   // the requester withdraws it at any step
        Assert.Equal("cancel", Raw("cancel")["gate"]!.GetValue<string>());
        Assert.True(flow.Facts.Single(f => f.Name == "SectionNeedsSpareReview") is { Lookup: "section" } spare && Equals(PEMS.Application.Definitions.JsonText.Plain(spare.None), true));   // no section: the review runs
    }

    // ---- the checks of a request

    private static List<string> Refusals(Dictionary<string, object?> posted, string status = "Draft", string? currency = null, double known = 0)
    {
        Dictionary<string, object?> Row()
        {
            var row = Model["fields"]!.AsArray().ToDictionary(f => f!["slug"]!.GetValue<string>(), _ => (object?)null, StringComparer.Ordinal);
            row["status"] = status;
            return row;
        }
        var values = Row();
        foreach (var (name, value) in posted) values[name] = value;
        var context = new ExpressionContext(new Dictionary<string, object?>
        {
            ["row"] = Row(), ["values"] = values, ["old"] = Row(),
            ["lookups"] = new Dictionary<string, object?> { ["currency"] = new Dictionary<string, object?> { ["code"] = currency } },
            ["counts"] = new Dictionary<string, object?> { ["mapped"] = 0d, ["allowed"] = 0d, ["used"] = 0d, ["known"] = known },
            ["settings"] = ShippedSettings.Of("part-catalogue.limits").Values.Single(),
        }, DateTime.Now);
        return Model["rules"]!.AsArray().Where(r => r!["lookups"] is null || (r["lookups"] as JsonObject)?.ContainsKey("currency") == true)
            .Where(r => ExpressionCompiler.Compile(r!["when"]!.GetValue<string>(), ["row", "values", "old", "lookups", "counts", "settings"]).EvaluateCondition(context)).Select(r => r!["message"]!["en"]!.GetValue<string>()).ToList();
    }

    [Fact]
    public void Numbers_prices_and_a_new_manufacturer_are_checked_while_the_request_is_open()
    {
        Assert.Contains("Minimum Stock: Value cannot be negative.", Refusals(new() { ["minimum-stock"] = -1m }));
        Assert.Contains("Currency: Select a currency for the price.", Refusals(new() { ["part-price"] = 5m }));
        Assert.DoesNotContain("Currency: Select a currency for the price.", Refusals(new() { ["part-price"] = 5m, ["currency"] = 1 }));
        Assert.Contains("New Manufacturer Name: Enter the new manufacturer name.", Refusals(new() { ["is-new-manufacturer"] = true }));
        Assert.Contains("New Manufacturer Name: New manufacturer name must be Latin uppercase.", Refusals(new() { ["is-new-manufacturer"] = true, ["new-manufacturer-name"] = "سازنده" }));
        Assert.Contains(Refusals(new() { ["is-new-manufacturer"] = true, ["new-manufacturer-name"] = "SIEMENS" }, known: 1), m => m.EndsWith("{new-manufacturer-name}", StringComparison.Ordinal));   // already in the catalogue
        Assert.Empty(Refusals(new() { ["is-new-manufacturer"] = true, ["new-manufacturer-name"] = "SIEMENS" }));
        Assert.Empty(Refusals(new() { ["minimum-stock"] = -1m }, "Completed"));   // a finished request is not checked again
    }

    [Theory]
    [InlineData(250000, "IRR", false)]
    [InlineData(250001, "IRR", true)]
    [InlineData(250001, "EUR", false)]
    public void A_low_value_asset_stays_under_the_price_limit(int price, string currency, bool refused)
        => Assert.Equal(refused, Refusals(new() { ["asset-type"] = "LowValueAsset", ["part-price"] = (decimal)price, ["currency"] = 1 }, currency: currency).Any(m => m.StartsWith("Asset Type: Low Value Asset", StringComparison.Ordinal)));

    [Theory]
    [InlineData("submit")]
    [InlineData("resubmit")]
    public void A_request_is_checked_when_it_is_submitted(string transition)
        => Assert.True(Flow().Transitions.Single(t => t.Slug == transition).Guards.Count > 15);

    [Fact]
    public void The_number_follows_an_administrators_scheme_and_a_running_request_without_an_instance_is_taken_up()
    {
        var number = ShippedDefinitions.Payload("action", "pc-request-generate-number")["parameters"]!["steps"]!.AsArray().Single(s => s!["handler"]!.GetValue<string>() == "record.number")!["parameters"]!.AsObject();
        Assert.Equal("PartCatalogueRequest", number["scheme"]!.GetValue<string>());
        var root = JsonNode.Parse(ShippedFlows.Head(Key).PayloadJson)!;
        Assert.Empty(EntityFlowCutover.Check(root["legacy"], Flow().Statuses.Select(s => s.Slug).ToList()));
        var unstarted = EntityFlowCutover.Parse(root["legacy"])!.Unstarted!;
        Assert.Equal(("requester", "blocked"), (unstarted.Initiator, unstarted.Otherwise));
        Assert.Equal(("part-catalogue.request-step", "request", "assigned-employee", "Active"), (unstarted.Assigned!.Model, unstarted.Assigned.Match, unstarted.Assigned.Employee, unstarted.Assigned.Where!["status"]!.GetValue<string>()));   // SCRUM-1386
        Assert.All(unstarted.Set.Keys, name => Assert.Contains(Model["fields"]!.AsArray(), f => f!["slug"]!.GetValue<string>() == name));
    }

    // ---- rights, menu, pages

    /// <summary>SCRUM-1364: a copy of a part another user made, or of a stock item, is read under the right of the action, never under the rows of the reader.</summary>
    [Fact]
    public void A_part_is_copied_into_a_request_under_the_right_to_create()
    {
        var reads = ShippedDefinitions.Payload("action", "pc-request-load-part")["parameters"]!["steps"]!.AsArray().Where(s => s!["parameters"]!["permission"] is not null).ToList();
        Assert.Equal(["part-catalogue.request", "warehouse.material-item"], reads.Select(s => s!["parameters"]!["model"]!.GetValue<string>()));
        Assert.All(reads, s => Assert.Equal("PartCatalogue.Create", s!["parameters"]!["permission"]!.GetValue<string>()));
    }

    [Fact]
    public void A_request_is_seen_by_reviewers_its_requester_and_who_acts_on_it()
    {
        var access = Model["rowAccess"]!;
        Assert.Equal("none", access["default"]!.GetValue<string>());
        // who acts or acted on a step sees the request with the right to view; the requester needs none
        Assert.Equal(["PartCatalogue.Admin", "PartCatalogue.Review", "PartCatalogue.Approve", "PartCatalogue.View", "PartCatalogue.View"], access["rules"]!.AsArray().Select(r => r!["permission"]?.GetValue<string>()).OfType<string>());
        Assert.Contains(access["rules"]!.AsArray(), r => r!["where"]?["candidate"]?.GetValue<bool>() == true && r["permission"]!.GetValue<string>() == "PartCatalogue.View");
        Assert.Equal("$userEmployee", Assert.Single(access["rules"]!.AsArray(), r => r!["everyone"] is not null)!["where"]!["requester"]!.GetValue<string>());
        Assert.Equal("PartCatalogue.Create", Model["gates"]!["edit"]!["permission"]!.GetValue<string>());
    }

    [Fact]
    public void The_menu_shows_each_page_to_who_may_open_it_and_the_rights_come_from_the_module()
    {
        static string? Right(string kind, string key, string page) => (string?)(ShippedDefinitions.ContainerPayload(kind, key)["menu"]!["permission"] ?? ShippedDefinitions.Payload("page", page)["permission"]);
        Assert.Equal("PartCatalogue.Create|PartCatalogue.Review|PartCatalogue.Approve|PartCatalogue.Admin", Right("model", "part-catalogue.request", "pc-requests"));
        Assert.All(ShippedDefinitions.ContainerPayload("screen", "part-catalogue.admin")["sources"]!.AsObject(), s => Assert.Equal("PartCatalogue.Admin", (string?)s.Value!["payload"]!["permission"]));   // the page follows what it shows
        Assert.StartsWith("PartCatalogue.View|", Right("screen", "part-catalogue.report", "pc-report"));
        var set = Module["permissions"]!["part-catalogue-access"]!["payload"]!;
        Assert.Equal(["Admin", "Approve", "Create", "Review", "View"], set["permissions"]!.AsArray().Select(p => p!["name"]!.GetValue<string>()["PartCatalogue.".Length..]).Order());
        List<string> Roles(string permission) => set["grants"]!.AsArray().Single(g => g!["permission"]!.GetValue<string>() == "PartCatalogue." + permission)!["roles"]!.AsArray().Select(r => r!.GetValue<string>()).ToList();
        Assert.Equal(["WH.Manager"], Roles("Admin"));
        Assert.Equal(["ContractManager", "EngineeringManager", "WH.Manager"], Roles("Approve").Order(StringComparer.Ordinal));
        Assert.Contains("Viewer", Roles("View"));
        Assert.DoesNotContain("Viewer", Roles("Create"));
    }
}
