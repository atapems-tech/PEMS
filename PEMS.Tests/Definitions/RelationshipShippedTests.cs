using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using static PEMS.Tests.TestSupport.ShippedRows;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1349: the suggested links of the equipment, their confirmation (one or many) and the gap report are SHIPPED sources and actions of the relationship screens; four operations and four
/// service methods are deleted. Pure: no database, synthetic rows only.
/// </summary>
public sealed class RelationshipShippedTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 10, 0, 0);

    private static Dictionary<string, object?> Unit(int id, string tag, string? requisition = null, string? order = null, int? linked = null)
        => Row(("id", id), ("tagNumber", tag), ("name", tag), ("area", "A"), ("disciplineName", null), ("relatedMRId", linked), ("mRNumberRaw", requisition), ("pONumberRaw", order));

    private static ShippedRows Links(string? tagOfRequisition = null) => new(Now, new(StringComparer.Ordinal)
    {
        ["relationship-equipment-rows"] = [Unit(1, "P-1", " mr-7 "), Unit(2, "P-10", "MR-7", "PO-3"), Unit(3, "P-3", "MR-7", linked: 70), Unit(4, "P-4", "MR-NONE")],
        ["relationship-requisition-rows"] = [Row(("id", 70), ("mRNumber", "MR-7"), ("equipmentTagNumber", tagOfRequisition))],
        ["relationship-order-rows"] = [Row(("id", 30), ("poNumber", "po-3"))],
        ["relationship-free-document-rows"] = [Row(("id", 500), ("documentNumber", "VD-1"), ("orderId", 30)), Row(("id", 501), ("documentNumber", "VD-2"), ("orderId", 30))]
    });

    [Fact]
    public void A_link_is_suggested_only_where_the_written_number_is_found_and_nothing_is_linked()
    {
        var rows = Links().Read("relationship-suggestions");

        Assert.Equal([("P-1", "MR", "70"), ("P-10", "MR", "70"), ("P-10", "VDR", "500")], rows.Select(r => ((string)r["equipmentTag"]!, (string)r["nodeType"]!, Convert.ToString(r["targetId"])!)));
        Assert.Equal(rows.Count, rows.Select(r => Convert.ToString(r["id"])).Distinct().Count());
        Assert.Equal("VDR", Assert.Single(Links().Read("relationship-suggestions", ("id", "2-vdr")))["nodeType"]);   // the id a confirmation posts
    }

    [Fact]
    public void The_explorer_shows_the_suggestions_of_the_unit_by_id_or_by_the_longest_tag_of_the_text()
    {
        Assert.Equal(2, Links().Read("relationship-suggested", ("kind", "equipment"), ("id", "2")).Count);
        Assert.Empty(Links().Read("relationship-suggested", ("kind", "vendor"), ("id", "2")));
        Assert.All(Links().Read("relationship-suggested", ("q", "status of p-10 please")), r => Assert.Equal("P-10", r["equipmentTag"]));
        Assert.Empty(Links().Read("relationship-suggested"));
    }

    [Fact]
    public void The_gap_report_counts_what_each_unit_is_linked_to()
    {
        var rows = new ShippedRows(Now, new(StringComparer.Ordinal)
        {
            ["relationship-equipment-rows"] = [Unit(1, "P-1", linked: 70), Unit(2, "P-2"), Unit(3, "P-3")],
            ["relationship-document-counts"] = [Row(("equipmentId", 1), ("count", 2))], ["relationship-vendor-document-counts"] = [Row(("equipment", 1), ("count", 1))],
            ["relationship-requisition-counts"] = [Row(("equipmentTagNumber", "P-2"), ("count", 1))], ["relationship-work-order-counts"] = [Row(("equipmentId", 1), ("count", 9))]
        });

        var totals = Assert.Single(rows.Read("relationship-gap-report"));
        Assert.Equal([3, 1, 1, 1], new[] { "totalEquipmentCount", "fullyLinkedCount", "partiallyLinkedCount", "unlinkedCount" }.Select(c => Convert.ToInt32(totals[c])));
        var items = rows.Read("relationship-gap-items");
        Assert.Equal(["P-2", "P-3"], items.Select(r => r["tagNumber"]));
        Assert.Equal([true, false], items.Select(r => r["hasMR"]));
    }

    [Theory]
    [InlineData("relationship-confirm-suggestion")]
    [InlineData("relationship-bulk-confirm")]
    public void Confirming_asks_the_right_to_approve_and_calls_no_code(string action)
    {
        var payload = ShippedDefinitions.Payload("action", action);

        Assert.Equal("Relationship.Approve", (string?)payload["permission"]);
        Assert.DoesNotContain(((JsonArray)payload["parameters"]!["steps"]!).Select(s => (string?)s!["handler"]), h => h is "operation.invoke" or "function.call");
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("1", true)]
    public async Task A_link_that_is_no_longer_suggested_is_refused(string found, bool ok)
    {
        var step = ((JsonArray)ShippedDefinitions.Payload("action", "relationship-confirm-suggestion")["parameters"]!["steps"]!).OfType<JsonObject>().Last(s => (string?)s["handler"] == "values.compute");
        var outcome = await new ValuesComputeStep().ExecuteAsync(new ActionInvocation(new Dictionary<string, string?> { ["found"] = found }, "en", [], "sara", (JsonObject)step["parameters"]!.DeepClone()), CancellationToken.None);

        Assert.Equal(ok, outcome.Ok);
    }

    [Theory]   // SCRUM-1383
    [InlineData("false", "MR-9", "", "Equipment P-1 is already linked to MR «MR-9».")]
    [InlineData("true", "", "VD-1", "The VDR item VD-1 is already linked to equipment «P-1».")]
    [InlineData("true", "MR-9", "", "This link is no longer suggested")]
    public async Task A_refused_link_names_what_is_linked_already(string document, string requisition, string number, string text)
    {
        var step = ((JsonArray)ShippedDefinitions.Payload("action", "relationship-confirm-suggestion")["parameters"]!["steps"]!).OfType<JsonObject>().Last(s => (string?)s["handler"] == "values.compute");
        var values = new Dictionary<string, string?> { ["found"] = "0", ["tag"] = "P-1", ["document"] = document, ["requisition"] = requisition, ["number"] = number };
        var outcome = await new ValuesComputeStep().ExecuteAsync(new ActionInvocation(values, "en", [], "sara", (JsonObject)step["parameters"]!.DeepClone()), CancellationToken.None);

        Assert.StartsWith(text, outcome.FormError!.Texts["en"]);
    }

    [Fact]
    public void The_choices_of_a_field_are_the_rows_of_a_source()
    {
        var parameters = (JsonObject)Source("relationship-suggestion-choices")["parameters"]!;
        var options = RowsOptionsProvider.Options(Links().Read("relationship-suggestions"), (string)parameters["value"]!, (string)parameters["label"]!);

        Assert.Equal(["1-mr", "2-mr", "2-vdr"], options.Select(o => o.Value));
        Assert.Equal("P-10 → VDR: VD-1 (PO-3)", options[2].Label.Texts.Values.Single());
        Assert.Empty(RowsOptionsProvider.Options([Row(("name", "x"))], "id", "{name}"));   // a row without a value is no choice
    }

    [Fact]
    public void The_check_at_save_time_names_what_is_missing()
    {
        var provider = new RowsOptionsProvider(null!);

        Assert.Empty(provider.ValidateParameters((JsonObject)Source("relationship-suggestion-choices")["parameters"]!.DeepClone()));
        Assert.Contains(provider.ValidateParameters(new JsonObject { ["source"] = "a" }), e => e.Pointer.EndsWith("label"));
        Assert.Contains(provider.ValidateParameters(new JsonObject { ["source"] = "a", ["label"] = "{x}", ["lable"] = "y" }), e => e.Code == "unknown-property");
    }

    [Fact]
    public void The_equipment_page_lists_the_suggestions_of_the_rows_it_asked_for()
    {
        var rows = Links().Read("equipment-suggested-links", ("id", "2"));   // the stored rows of the test are not narrowed, the filter is the one of the source

        Assert.Equal(3, rows.Count);
        Assert.Equal(["70", "70", "500"], rows.Select(r => Convert.ToString(r["nodeId"])));
        Assert.All(rows, r => Assert.Equal(true, r["isAIProposed"]));
        Assert.Equal("param:equipmentId?", (string?)Source("relationship-equipment-rows")["parameters"]!["where"]!["id"]);
        // SCRUM-1385: a requisition that names the unit stands on the page already, so it is not suggested too; the list of all suggestions keeps it
        var named = Links("p-10");
        Assert.Equal(["70", "500"], named.Read("equipment-suggested-links", ("id", "2")).Select(r => Convert.ToString(r["nodeId"])));   // of the other unit, and the document
        Assert.DoesNotContain(named.Read("relationship-suggested", ("kind", "equipment"), ("id", "2")), r => (string)r["nodeType"]! == "MR");
        Assert.Contains(named.Read("relationship-suggestions"), r => (string)r["nodeType"]! == "MR" && (string)r["equipmentTag"]! == "P-10");
        Assert.Equal("param:id", (string?)Source("equipment-suggested-links")["parameters"]!["args"]!["equipmentId"]);
    }

    [Theory]
    [InlineData("equipment-strategies", "maintenance.strategy")]
    [InlineData("equipment-plan-list-rows", "work.pm-plan")]
    public void The_equipment_page_lists_only_the_active_strategies_and_plans_of_its_own_equipment(string source, string model)
    {
        var parameters = Source(source)["parameters"]!;

        Assert.Equal(model, (string?)parameters["recordType"]);
        Assert.Equal("param:id", (string?)parameters["where"]!["equipment"]);
        Assert.True((bool)parameters["where"]!["is-active"]!);
    }

    [Fact]
    public void The_plans_of_the_equipment_page_start_with_the_next_one_and_end_with_the_ones_without_a_date()
    {
        var rows = new ShippedRows(Now, new(StringComparer.Ordinal)
        {
            ["equipment-plan-list-rows"] = [Row(("maintenancePlanId", 1), ("nextDueDate", null)), Row(("maintenancePlanId", 2), ("nextDueDate", new DateTime(2027, 3, 1))), Row(("maintenancePlanId", 3), ("nextDueDate", new DateTime(2027, 1, 1)))]
        });

        Assert.Equal([3, 2, 1], rows.Read("equipment-plans", ("id", "1")).Select(r => r["maintenancePlanId"]));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]   // no monitoring point: no line, so the tab stays away
    public void The_equipment_page_shows_the_condition_monitoring_in_one_line(bool monitored, int lines)
    {
        var rows = new ShippedRows(Now, new(StringComparer.Ordinal)
        {
            ["equipment-point-rows"] = monitored ? [Row(("id", 1), ("equipmentId", 1), ("cbmStrategyCount", 1)), Row(("id", 2), ("equipmentId", 1), ("cbmStrategyCount", 0))] : [],
            ["equipment-cbm-strategies"] = [Row(("id", 5), ("pointId", 1), ("nextDueDate", new DateTime(2027, 1, 1)))],
            ["equipment-open-findings"] = [Row(("equipmentId", 1), ("openFindingCount", 4))]
        }).Read("equipment-condition-monitoring", ("id", "1"));

        Assert.Equal(lines, rows.Count);
        if (!monitored) return;
        Assert.Equal([2, 4], new[] { "pointCount", "openFindingCount" }.Select(c => Convert.ToInt32(rows[0][c])));
        Assert.Equal(true, rows[0]["hasCbmStrategy"]);
        Assert.Equal(new DateTime(2027, 1, 1), Convert.ToDateTime(rows[0]["nextDueDate"], System.Globalization.CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("equipment-strategies")]
    [InlineData("equipment-plans")]
    [InlineData("equipment-plan-list-rows")]
    [InlineData("equipment-condition-monitoring")]
    [InlineData("equipment-condition-points")]
    [InlineData("equipment-point-rows")]
    [InlineData("equipment-cbm-strategies")]
    public void The_parts_of_the_equipment_page_ask_the_right_of_the_page(string source)
        => Assert.Equal("Equipment.View", (string?)Source(source)["permission"]);

    [Fact]
    public void The_suggested_links_of_the_equipment_page_ask_the_right_of_the_suggestions()
        => Assert.Equal("Relationship.View", (string?)Source("equipment-suggested-links")["permission"]);
}
