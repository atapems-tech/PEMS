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

    private static ShippedRows Links() => new(Now, new(StringComparer.Ordinal)
    {
        ["relationship-equipment-rows"] = [Unit(1, "P-1", " mr-7 "), Unit(2, "P-10", "MR-7", "PO-3"), Unit(3, "P-3", "MR-7", linked: 70), Unit(4, "P-4", "MR-NONE")],
        ["relationship-requisition-rows"] = [Row(("id", 70), ("mRNumber", "MR-7"))],
        ["relationship-order-rows"] = [Row(("id", 30), ("poNumber", "po-3"))],
        ["relationship-free-document-rows"] = [Row(("id", 500), ("documentNumber", "VD-1"), ("orderId", 30)), Row(("id", 501), ("documentNumber", "VD-2"), ("orderId", 30))]
    });

    [Fact]
    public void A_link_is_suggested_only_where_the_written_number_is_found_and_nothing_is_linked()
    {
        var rows = Links().Read("relationship-suggestions");

        Assert.Equal([("P-1", "MR", "70"), ("P-10", "MR", "70"), ("P-10", "VDR", "500")], rows.Select(r => ((string)r["equipmentTag"]!, (string)r["nodeType"]!, Convert.ToString(r["targetId"])!)));
        Assert.Equal(rows.Count, rows.Select(r => Convert.ToString(r["id"])).Distinct().Count());
        Assert.Equal("VDR", Assert.Single(Links().Read("relationship-suggestions", ("id", "5")))["nodeType"]);   // the id a confirmation posts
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
        var step = ((JsonArray)ShippedDefinitions.Payload("action", "relationship-confirm-suggestion")["parameters"]!["steps"]!).OfType<JsonObject>().Single(s => (string?)s["handler"] == "values.compute");
        var outcome = await new ValuesComputeStep().ExecuteAsync(new ActionInvocation(new Dictionary<string, string?> { ["found"] = found }, "en", [], "sara", (JsonObject)step["parameters"]!.DeepClone()), CancellationToken.None);

        Assert.Equal(ok, outcome.Ok);
    }

    [Fact]
    public void The_choices_of_a_field_are_the_rows_of_a_source()
    {
        var parameters = (JsonObject)Source("relationship-suggestion-choices")["parameters"]!;
        var options = RowsOptionsProvider.Options(Links().Read("relationship-suggestions"), (string)parameters["value"]!, (string)parameters["label"]!);

        Assert.Equal(["2", "4", "5"], options.Select(o => o.Value));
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
}
