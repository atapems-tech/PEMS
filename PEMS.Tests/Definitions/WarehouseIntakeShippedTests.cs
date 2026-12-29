using System.Text.Json.Nodes;
using PEMS.Application.Expressions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using static PEMS.Tests.Definitions.RecordSetsTests;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1059: the warehouse intake of a work order is shipped in the models warehouse.store-requisition (the page, the sourcing) and work.work-order-material (the supply code), in place of
/// WarehouseIntakeService. The rules of its tests on the SHIPPED definitions. Pure: the rows are given (the sourcing against SQL Server is not covered here).
/// </summary>
public sealed class WarehouseIntakeShippedTests
{
    private static JsonObject Merge(string key) => (JsonObject)ShippedDefinitions.Payload("action", key)["parameters"]!["steps"]![0]!["parameters"]!;

    /// <summary>Work order 1 needs 10 and 3 of a stock item and 2 by direct purchase; 4 of the first line are on requisition SR-1.</summary>
    private static Dictionary<string, Dictionary<string, object?>[]> World(string? instance = "Running", string status = "InProgress") => new()
    {
        ["orders"] = [Row(("id", 1), ("number", "WO-1"), ("status", status))],
        ["needs"] = [Need(1, 10, "Stock"), Need(2, 3, "Stock"), Need(3, 2, "DirectPurchase")],
        ["materials"] = [Row(("id", 1), ("code", "M-1"), ("description", "Bearing"), ("uom", 1))],
        ["units"] = [Row(("id", 1), ("name", "Each"))],
        ["linked"] = [Row(("id", 1), ("requisition", 1), ("need", 1), ("requested", 5), ("approved", 4)), Row(("id", 2), ("requisition", 2), ("need", 2), ("requested", 3), ("approved", null))],
        ["requisitions"] = [Row(("id", 1), ("number", "SR-1"), ("state", "partially-issued"), ("warehouse", 1))],   // SR-2 is cancelled, so the table does not give it
        ["sites"] = [Row(("id", 1), ("code", "WH-1"))],
        ["site"] = [Row(("id", 1))],
        ["intake"] = instance == "Running" ? [Row(("id", 1), ("status", "warehouseintake"))] : [],   // only an open task is given by the table
        ["runs"] = instance is null ? [] : [Row(("id", 1), ("started", new DateTime(2026, 12, 1)))],
    };

    private static Dictionary<string, object?> Need(int id, int quantity, string supply) => Row(("id", id), ("order", 1), ("item", 1), ("uom", 1), ("supply", supply), ("quantity", quantity));

    private static async Task<IReadOnlyList<Dictionary<string, object?>>> SourceAsync(string key, string rows, Dictionary<string, Dictionary<string, object?>[]> world, params string[] permissions)
        => (await RunAsync((JsonObject)ShippedDefinitions.Payload("data-source", key)["parameters"]!["sets"]!, world, new() { ["id"] = "1" }, permissions))[rows];

    /// <summary>The English text of the first refusal, else null, and the lines picked.</summary>
    private static async Task<(string? Refusal, string Picked, string Finished)> SourcingAsync(string key, Dictionary<string, Dictionary<string, object?>[]> world, Dictionary<string, object?> posted)
    {
        var merge = Merge(key);
        var run = await RunAsync((JsonObject)merge["sets"]!, world, posted);
        var roots = new Dictionary<string, object?>(StringComparer.Ordinal) { ["posted"] = posted, ["user"] = new Dictionary<string, object?> { ["employee"] = 7m }, ["sets"] = run.Root() };
        bool Holds(string when) => ExpressionCompiler.Compile(when, roots.Keys.ToList()).EvaluateCondition(new ExpressionContext(roots, DateTime.Now));
        var refusal = ((JsonArray)merge["refuse"]!).FirstOrDefault(r => Holds((string)r!["when"]!));
        return ((string?)refusal?["message"]!["en"], string.Join(",", run["picked"].Select(p => RecordSets.TextOf(p["id"]) + "x" + RecordSets.TextOf(p["pick"]))), Holds((string)merge["returns"]!["finished"]!) ? "yes" : "no");
    }

    private static Dictionary<string, object?> Posted(string line = "", string quantity = "") => new() { ["workOrderId"] = "1", ["warehouseId"] = "1", ["workOrderMaterialId"] = line, ["quantity"] = quantity };

    [Fact]
    public void The_shipped_sourcing_is_valid()
    {
        foreach (var key in new[] { "warehouse-intake-source-all", "warehouse-intake-source-line" })
        {
            Assert.Empty(new RecordMergeAction(null!).ValidateParameters(Merge(key)));
            Assert.Equal("StoreRequisition.Create", (string)ShippedDefinitions.Payload("action", key)["permission"]!);
        }
    }

    [Fact]
    public async Task A_line_shows_what_its_live_requisitions_already_supply()
    {
        var lines = await SourceAsync("warehouse-intake-lines", "lines", World());

        Assert.Equal("6|3|0", Column(lines, "unsourced"));
        Assert.Equal("4|0|-", Column(lines, "sourced"));
        Assert.Equal(("M-1 - Bearing", "10 Each", "SR-1 · WH-1 · PartiallyIssued · 4"), ((string)lines[0]["material"]!, (string)lines[0]["required"]!, (string)lines[0]["requisitions"]!));
        Assert.Equal(("4 / 10", "SR-1 (WH-1)", true), ((string)lines[0]["progress"]!, (string)lines[0]["requisitionNumbers"]!, (bool)lines[0]["intakeOpen"]!));
    }

    [Theory]
    [InlineData("Running", "Open")]
    [InlineData("Completed", "NotRequested")]
    [InlineData(null, "NotRequested")]
    public async Task The_head_says_whether_the_materials_were_requested(string? instance, string state)
    {
        var head = Assert.Single(await SourceAsync("warehouse-intake-header", "header", World(instance)));
        Assert.Equal((state, "2", true, false), ((string)head["state"]!, RecordSets.TextOf(head["openLines"]), (bool)head["noPermission"]!, (bool)head["nothingLeft"]!));
        Assert.False((bool)Assert.Single(await SourceAsync("warehouse-intake-header", "header", World(instance), "StoreRequisition.Create"))["noPermission"]!);
    }

    [Theory]
    [InlineData("Assigned", null, "")]
    [InlineData("InProgress", "Completed", "")]
    [InlineData("OnHold", "Running", "Whi_Err_AlreadyRequested")]
    [InlineData("Open", null, "Whi_Err_NotReleased")]
    [InlineData("Closed", "Running", "Whi_Err_NotReleased")]
    public async Task The_work_order_page_learns_why_the_materials_cannot_be_requested(string status, string? instance, string refusal)
        => Assert.All(await SourceAsync("work-order-intake-lines", "answer", World(instance, status)), l => Assert.Equal(refusal, l["refusal"]));

    [Fact]
    public async Task Nothing_is_requested_when_every_stock_line_is_supplied()
    {
        var world = World(instance: null);   // no open intake: that refusal comes first, as in the old service
        world["needs"] = [Need(1, 4, "Stock"), Need(3, 2, "DirectPurchase")];

        Assert.Equal("Whi_Err_NothingToRequest|Whi_Err_NothingToRequest", Column(await SourceAsync("work-order-intake-lines", "answer", world), "refusal"));
    }

    [Fact]
    public async Task Sourcing_everything_takes_what_is_left_of_the_stock_lines_and_finishes_the_intake()
        => Assert.Equal((null, "1x6,2x3", "yes"), await SourcingAsync("warehouse-intake-source-all", World(), Posted()));

    [Theory]
    [InlineData("1", "2", null, "1x2", "no")]
    [InlineData("1", "7", "A quantity is negative or larger than what is left to source.", "1x7", "no")]
    [InlineData("1", "-1", "A quantity is negative or larger than what is left to source.", "1x-1", "no")]
    public async Task One_line_takes_at_most_what_is_left(string line, string quantity, string? refusal, string picked, string finished)
        => Assert.Equal((refusal, picked, finished), await SourcingAsync("warehouse-intake-source-line", World(), Posted(line, quantity)));

    [Fact]
    public async Task The_refusals_of_the_old_service_hold()
    {
        Assert.NotNull((await SourcingAsync("warehouse-intake-source-line", World(), Posted("1", ""))).Refusal);
        Assert.NotNull((await SourcingAsync("warehouse-intake-source-line", World(), Posted("3", "1"))).Refusal);   // direct purchase
        Assert.NotNull((await SourcingAsync("warehouse-intake-source-line", World(), Posted("9", "1"))).Refusal);
        Assert.NotNull((await SourcingAsync("warehouse-intake-source-all", World(status: "Open"), Posted())).Refusal);
        Assert.NotNull((await SourcingAsync("warehouse-intake-source-all", new(World()) { ["site"] = [] }, Posted())).Refusal);
        Assert.NotNull((await SourcingAsync("warehouse-intake-source-all", new(World()) { ["orders"] = [] }, Posted())).Refusal);
    }

    [Fact]
    public void The_supply_code_is_one_of_two_and_a_line_a_live_requisition_supplies_keeps_its_own()
    {
        var rules = (JsonArray)ShippedDefinitions.ContainerPayload("model", "work.work-order-material")["rules"]!["validation"]!;
        bool Refused(string from, string to, int linked)
        {
            var roots = new Dictionary<string, object?>
            {
                ["values"] = new Dictionary<string, object?> { ["supply-code"] = to }, ["row"] = new Dictionary<string, object?> { ["supply-code"] = from }, ["counts"] = new Dictionary<string, object?> { ["linked"] = (decimal)linked },
            };
            return rules.Any(r => ExpressionCompiler.Compile((string)r!["when"]!, roots.Keys.ToList()).EvaluateCondition(new ExpressionContext(roots, DateTime.Now)));
        }
        Assert.False(Refused("Stock", "DirectPurchase", 0));
        Assert.False(Refused("Stock", "Stock", 1));
        Assert.True(Refused("Stock", "DirectPurchase", 1));
        var code = ShippedDefinitions.Payload("model", "work.work-order-material")["fields"]!.AsArray().Single(f => (string?)f!["slug"] == "supply-code")!;
        Assert.True((string?)code["type"] == "choice" || !(bool)code["newValues"]!);   // the field itself refuses a third code
    }
}
