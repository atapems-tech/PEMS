using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1469: where a storage location and a material category may stand, and the document a stock movement names. No database.</summary>
public sealed class WarehousePlacesShippedTests
{
    private static JsonObject Field(string model, string slug)
        => Assert.Single(ShippedDefinitions.Payload("model", model)["fields"]!.AsArray(), f => (string?)f!["slug"] == slug)!.AsObject();

    [Theory]
    [InlineData("warehouse.storage-location", "parent-location")]
    [InlineData("warehouse.material-category", "parent-category")]
    [InlineData("erm.objective", "parent")]
    [InlineData("erm.rbs", "parent")]
    public void A_place_never_stands_under_itself(string model, string parent) => Assert.True((bool?)Field(model, parent)["tree"]);

    [Theory]
    [InlineData(5, 1, 2, null, null, true)]   // a new location under one of another warehouse
    [InlineData(5, 1, 1, null, null, false)]
    [InlineData(null, 1, null, null, null, false)]
    [InlineData(5, 1, 2, 5, 1, false)]   // stored so before: its name can still be corrected
    [InlineData(5, 1, 2, 4, 1, true)]
    public void The_parent_of_a_location_is_in_the_same_warehouse(int? parent, int warehouse, int? above, int? parentBefore, int? warehouseBefore, bool refused)
    {
        var rules = ModelRecords.Parse("warehouse", "storage-location", ShippedDefinitions.Payload("model", "warehouse.storage-location")).Rules!;
        var lookups = rules.ToDictionary(r => r, _ => (IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>)(above is null
            ? new Dictionary<string, IReadOnlyDictionary<string, object?>>()
            : new Dictionary<string, IReadOnlyDictionary<string, object?>> { ["above"] = new Dictionary<string, object?> { ["warehouse"] = above } }));
        var stored = new Dictionary<string, object?>();
        if (warehouseBefore is not null) (stored["parent-location"], stored["warehouse"]) = (parentBefore, warehouseBefore);
        var broken = RecordRules.Broken(rules, new Dictionary<string, object?> { ["parent-location"] = parent, ["warehouse"] = warehouse },
            new Dictionary<string, IReadOnlyDictionary<string, object?>>(), new Dictionary<RecordRule, IReadOnlyDictionary<string, object?>>(), new DateTime(2026, 12, 30),
            lookups, stored);
        Assert.Equal(refused ? "The parent location must be in the same warehouse." : null,
            broken is null ? null : RecordRules.MessageOf(broken).Resolve(CultureInfo.GetCultureInfo("en")));
    }

    [Theory]
    [InlineData("inventory-ledger")]
    [InlineData("inventory-recent-transactions")]
    [InlineData("material-item-transactions")]
    public void A_movement_shows_the_number_on_its_document_and_never_an_inner_number(string source)
    {
        var parameters = ShippedDefinitions.Payload("data-source", source)["parameters"]!;
        string? Shown(string kind)
        {
            var row = new Dictionary<string, object?>
            {
                ["reference-type"] = kind, ["reference-id"] = 57, ["workOrderNumber"] = "WO-1", ["requisitionNumber"] = "SR-1", ["receiptNumber"] = "IRN-1",
            };
            RecordReadColumns.FillComputed([row], (JsonArray)parameters["computed"]!.DeepClone(), new Dictionary<string, object?>(), [], new DateTime(2026, 12, 30), "en");
            return row["reference"] as string;
        }
        Assert.Equal(["WO-1", "SR-1", "IRN-1", null], new[] { "WorkOrder", "StoreRequisition", "IrnReceipt", "Manual" }.Select(Shown));
        Assert.Equal("reference-type", (string?)parameters["as"]!["referenceType"]);
    }
}
