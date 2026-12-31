using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1): the quantity posting (record.post, flow effect post) and the shipped stock movements of the material page (model warehouse.stock), which were
/// MaterialStockService.ReceiveAsync, AdjustAsync and TransferAsync behind the function warehouse.post-inventory. Spec tests of the pure parts; the run against a database is not covered here.
/// </summary>
public sealed class RecordPostingTests
{
    private static readonly DateTime Now = new(2026, 1, 1, 8, 0, 0);

    private static JsonObject Stock() => ShippedDefinitions.Payload("model", "warehouse.stock");

    /// <summary>The action of the model's actions section, as the loader reads it (a definition of its own).</summary>
    private static JsonObject Action(string action) => ShippedDefinitions.Payload("action", action);

    /// <summary>The posting of an action: the action itself, or its last step when it reads the names of its ledger text first.</summary>
    private static JsonObject Posting(string action)
        => Action(action)["parameters"] is JsonObject all && all["steps"] is JsonArray steps ? (JsonObject)steps[^1]!["parameters"]! : (JsonObject)Action(action)["parameters"]!;

    /// <summary>The fields of the shipped stock model on a table of its own (no adoption), so the SQL names need no database.</summary>
    private static RecordModel Type()
    {
        var flat = Stock();
        flat.Remove("adopt");
        return ModelRecords.Parse("warehouse", "stock", flat);
    }

    private static Dictionary<string, object?> Roots(params (string Name, object? Value)[] posted) => new(StringComparer.Ordinal)
    {
        ["record"] = new Dictionary<string, object?>(StringComparer.Ordinal),
        ["posted"] = posted.ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal),
        ["user"] = new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = "u", ["employee"] = 7 },
    };

    private static JsonObject Leg(string action, int index = 0) => (JsonObject)Posting(action)["legs"]![index]!;

    [Theory]
    [InlineData("material-stock-receive", "MaterialItem.Create")]
    [InlineData("material-stock-adjust", "MaterialItem.Edit")]
    [InlineData("material-stock-transfer", "MaterialItem.Edit")]
    public void The_shipped_stock_movements_are_valid_postings_with_the_permission_their_operation_had(string action, string permission)
    {
        var payload = Action(action);
        Assert.Equal(RecordPostAction.HandlerKey, (string?)(payload["parameters"]!["steps"] is JsonArray steps ? steps[^1]! : payload)["handler"]);
        Assert.Equal(permission, (string?)payload["permission"]);
        Assert.Empty(new RecordPostAction(null!).ValidateParameters(Posting(action)));
    }

    [Fact]
    public void A_posting_is_an_effect_kind_of_a_flow_and_its_shape_is_checked()
    {
        Assert.Contains(RecordPosting.Kind, SlugWorkflowShape.EffectKinds);
        var errors = new List<DefinitionFieldError>();
        RecordPosting.Check(JsonNode.Parse("""{ "legs": [ { "balance": "shop.stock", "key": { "item": "record.item" }, "extra": 1 } ] }"""), "/post", errors, action: false);
        Assert.Contains(errors, e => e.Pointer == "/post/legs/0/extra");
        Assert.Contains(errors, e => e.Pointer == "/post/legs/0/add");   // a leg changes its balance row
        errors.Clear();
        RecordPosting.Check(JsonNode.Parse("""{ "model": "shop.order", "legs": [ { "balance": "shop.stock", "key": { "item": "line.item" }, "add": { "on-hand": "1" } } ] }"""), "/post", errors, action: false);
        Assert.Contains(errors, e => e.Pointer == "/post/model");   // the record of a flow effect is the flow's
        Assert.Contains(errors, e => e.Pointer == "/post/legs/0/key/item");   // line is a root only with each
    }

    [Fact]
    public void Receive_adds_the_quantity_and_a_received_quantity_of_zero_or_less_is_refused()
    {
        var balance = new Dictionary<string, object?>(StringComparer.Ordinal) { ["on-hand-quantity"] = 5m, ["reserved-quantity"] = 1m };
        var (changes, delta, problem) = RecordPosting.Change(Leg("material-stock-receive"), Type(), balance, Roots(("quantity", "2.5")), "u", Now);
        Assert.Null(problem);
        Assert.Equal(7.5m, Assert.IsType<decimal>(changes!["on-hand-quantity"]));
        Assert.Equal(2.5m, RecordPosting.Number(delta["on-hand-quantity"]));

        Assert.NotNull(RecordPosting.Refused(Posting("material-stock-receive")["refuse"], Roots(("quantity", "0")), Now));
        Assert.NotNull(RecordPosting.Refused(Posting("material-stock-receive")["refuse"], Roots(("quantity", null)), Now));
        Assert.Null(RecordPosting.Refused(Posting("material-stock-receive")["refuse"], Roots(("quantity", "3")), Now));
    }

    [Fact]
    public void Adjust_sets_the_counted_quantity_changes_nothing_for_the_same_one_and_never_goes_below_the_reserved_quantity()
    {
        var balance = new Dictionary<string, object?>(StringComparer.Ordinal) { ["on-hand-quantity"] = 5m, ["reserved-quantity"] = 4m };
        var leg = Leg("material-stock-adjust");

        var same = RecordPosting.Change(leg, Type(), balance, Roots(("newOnHandQuantity", "5")), "u", Now);
        Assert.Empty(same.Changes!);   // the old service answered success and wrote no ledger row

        var (changes, delta, _) = RecordPosting.Change(leg, Type(), balance, Roots(("newOnHandQuantity", "3")), "u", Now);
        Assert.Equal(3m, changes!["on-hand-quantity"]);
        Assert.Equal(-2m, RecordPosting.Number(delta["on-hand-quantity"]));
        var roots = Roots(("newOnHandQuantity", "3"));
        roots["balance"] = RecordPosting.Shown(balance);
        roots["after"] = new Dictionary<string, object?>(StringComparer.Ordinal) { ["on-hand-quantity"] = 3m, ["reserved-quantity"] = 4m };
        roots["delta"] = delta;
        var refused = RecordPosting.Refused(leg["refuse"], roots, Now);
        Assert.NotNull(refused);
        Assert.Contains("(4)", refused!.Texts["fa"]);

        Assert.NotNull(RecordPosting.Refused(Posting("material-stock-adjust")["refuse"], Roots(("newOnHandQuantity", "-1")), Now));
    }

    [Fact]
    public void Transfer_takes_from_an_active_source_with_enough_available_stock_and_gives_to_the_target()
    {
        var posting = Posting("material-stock-transfer");
        Assert.NotNull(RecordPosting.Refused(posting["refuse"], Roots(("quantity", "2"), ("fromWarehouseId", "1"), ("toWarehouseId", "1")), Now));   // the same place
        Assert.Null(RecordPosting.Refused(posting["refuse"], Roots(("quantity", "2"), ("fromWarehouseId", "1"), ("toWarehouseId", "2")), Now));

        var source = Leg("material-stock-transfer");
        Assert.True((bool)source["activeOnly"]!);
        Assert.Null(source["create"]);
        var balance = new Dictionary<string, object?>(StringComparer.Ordinal) { ["on-hand-quantity"] = 5m, ["reserved-quantity"] = 4m };
        var roots = Roots(("quantity", "2"));
        var (changes, delta, _) = RecordPosting.Change(source, Type(), balance, roots, "u", Now);
        Assert.Equal(3m, changes!["on-hand-quantity"]);
        roots["balance"] = RecordPosting.Shown(balance);
        roots["after"] = new Dictionary<string, object?>(StringComparer.Ordinal) { ["on-hand-quantity"] = 3m };
        roots["delta"] = delta;
        var refused = RecordPosting.Refused(source["refuse"], roots, Now);   // available is 1, asked 2
        Assert.NotNull(refused);
        Assert.Contains(": 1.", refused!.Texts["fa"]);

        var none = Roots(("quantity", "2"));   // no source row: available 0
        none["balance"] = new Dictionary<string, object?>(StringComparer.Ordinal);
        none["after"] = new Dictionary<string, object?>(StringComparer.Ordinal);
        none["delta"] = new Dictionary<string, object?>(StringComparer.Ordinal);
        Assert.Contains(": 0.", RecordPosting.Refused(source["refuse"], none, Now)!.Texts["fa"]);

        Assert.True((bool)Leg("material-stock-transfer", 1)["create"]!);
    }

    /// <summary>The reason a transfer writes names the other warehouse by its code, not by the number of its row.</summary>
    [Fact]
    public void Transfer_names_the_other_warehouse_by_its_code()
    {
        var steps = Action("material-stock-transfer")["parameters"]!["steps"]!.AsArray();
        Assert.Equal(["warehouse.warehouse", "warehouse.warehouse"], steps.SkipLast(1).Select(s => (string?)s!["parameters"]!["model"]));
        var names = (JsonObject)steps[^1]!["values"]!;
        Assert.Equal(("step:from.code", "step:to.code"), ((string?)names["fromWarehouse"], (string?)names["toWarehouse"]));
        string Reason(int leg) => (string)Leg("material-stock-transfer", leg)["ledger"]!["values"]!["reason"]!;
        Assert.Contains("posted.toWarehouse)", Reason(0));
        Assert.Contains("posted.fromWarehouse)", Reason(1));
    }

    [Fact]
    public void The_balance_row_is_read_under_an_update_lock_and_several_rows_of_a_key_are_named_not_picked()
    {
        var key = new Dictionary<string, object?>(StringComparer.Ordinal) { ["material-item"] = 3, ["warehouse"] = 2, ["storage-location"] = null };
        var (sql, parameters) = RecordPosting.FindSql(Type(), key, activeOnly: true);
        Assert.Contains("WITH (UPDLOCK, HOLDLOCK)", sql);
        Assert.Contains("IS NULL", sql);   // no location is its own identity
        Assert.Equal(2, parameters.Count);
        var text = RecordPosting.Ambiguous(Type(), [4, 9]);
        Assert.Contains("4, 9", text.Texts["en"]);
        Assert.Contains("4, 9", text.Texts["fa"]);
    }
}
