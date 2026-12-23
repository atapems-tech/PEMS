using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1350: record.read <c>orderExpr</c> and <c>agree</c>, the id in the key of a posting, and the work that outlives a rollback.</summary>
public class RecordReadPickTests
{
    private static JsonObject Obj(string json) => (JsonObject)JsonNode.Parse(json)!;

    private static RecordType Shelf() => ModelRecords.Parse("shop", "shelf", Obj("""
        { "module": "shop", "slug": "shelf", "titleField": "code", "fields": [
          { "slug": "code", "type": "text", "title": { "en": "Code", "fa": "کد" } },
          { "slug": "item", "type": "number", "title": { "en": "Item", "fa": "قلم" } },
          { "slug": "store", "type": "number", "title": { "en": "Store", "fa": "انبار" } },
          { "slug": "bin", "type": "number", "title": { "en": "Bin", "fa": "قفسه" } },
          { "slug": "held", "type": "decimal", "title": { "en": "Held", "fa": "موجود" } },
          { "slug": "kept", "type": "decimal", "title": { "en": "Kept", "fa": "رزرو" } } ] }
        """));

    private static readonly Dictionary<string, string?> Values = new() { ["itemId"] = "3" };

    [Fact]
    public void OrderExpr_orders_the_match_by_the_expression_and_ties_by_the_lowest_id()
    {
        var p = Obj("""{ "recordType": "shop.shelf", "match": { "item": "itemId" }, "orderExpr": "row.held - row.kept", "desc": true }""");
        Assert.Empty(new RecordReadAction(null!).ValidateParameters(p));
        var (sql, parameters) = RecordReadAction.PickSql(Shelf(), p, Values, [], "sara")!.Value;
        Assert.StartsWith("SELECT TOP (1) ", sql);
        var order = sql[sql.IndexOf(" ORDER BY ", StringComparison.Ordinal)..];
        Assert.Contains("[held]", order); Assert.Contains("[kept]", order); Assert.Contains(" DESC, [id];", order);
        Assert.Equal(new object?[] { 3 }, parameters);
    }

    [Theory]
    [InlineData("""{ "recordType": "shop.shelf", "orderExpr": "row.held" }""", "/orderExpr")]
    [InlineData("""{ "recordType": "shop.shelf", "match": { "item": "itemId" }, "order": "held", "orderExpr": "row.held" }""", "/orderExpr")]
    [InlineData("""{ "recordType": "shop.shelf", "match": { "item": "itemId" }, "orderExpr": "values.held" }""", "/orderExpr")]
    [InlineData("""{ "recordType": "shop.shelf", "agree": { "fields": ["store"], "message": { "en": "x", "fa": "x" } } }""", "/agree")]
    [InlineData("""{ "recordType": "shop.shelf", "match": { "item": "itemId" }, "agree": { "fields": [], "message": { "en": "x", "fa": "x" } } }""", "/agree")]
    [InlineData("""{ "recordType": "shop.shelf", "match": { "item": "itemId" }, "agree": { "fields": ["store"] } }""", "/agree")]
    [InlineData("""{ "recordType": "shop.shelf", "match": { "item": "itemId" }, "agree": { "fields": ["store"], "message": { "en": "x", "fa": "x" }, "other": 1 } }""", "/agree")]
    public void A_wrong_input_is_refused_at_load(string parameters, string pointer)
        => Assert.Contains(pointer, new RecordReadAction(null!).ValidateParameters(Obj(parameters)).Select(e => e.Pointer));

    [Fact]
    public void Agree_counts_the_rows_of_the_match_that_hold_other_values_and_an_empty_value_is_a_value()
    {
        var p = Obj("""{ "recordType": "shop.shelf", "match": { "item": "itemId" }, "agree": { "fields": ["store", "bin"], "message": { "en": "Several stores.", "fa": "چند انبار." } } }""");
        Assert.Empty(new RecordReadAction(null!).ValidateParameters(p));
        var (sql, parameters) = RecordReadPick.DiffersSql(Shelf(), p, null, Values, new Dictionary<string, object?> { ["store"] = 7, ["bin"] = null }, [], "sara")!.Value;
        Assert.StartsWith("SELECT COUNT(*) FROM ", sql);
        Assert.EndsWith("[item] = @p0 AND ([store] IS NULL OR [store] <> @p1 OR [bin] IS NOT NULL);", sql.Replace("(([store] IS NULL OR [store] <> @p1) OR", "([store] IS NULL OR [store] <> @p1 OR"));
        Assert.Equal(new object?[] { 3, 7 }, parameters);
        Assert.Null(RecordReadPick.DiffersSql(Shelf(), Obj("""{ "match": { "item": "itemId" }, "agree": { "fields": ["nothing"] } }"""), null, Values, new Dictionary<string, object?>(), [], "sara"));
    }

    [Fact]
    public void A_posting_finds_its_row_by_id_under_the_same_lock_and_never_creates_one_by_id()
    {
        var (sql, parameters) = RecordPosting.FindSql(Shelf(), new Dictionary<string, object?> { ["id"] = 12 }, activeOnly: false);
        Assert.Contains("WITH (UPDLOCK, HOLDLOCK) WHERE [id] = @p0", sql);
        Assert.Equal(new object?[] { 12 }, parameters);

        var errors = new List<DefinitionFieldError>();
        RecordPosting.Check(Obj("""{ "legs": [ { "balance": "shop.shelf", "key": { "id": "posted.id" }, "add": { "held": "1" } } ] }"""), "", errors, action: true);
        Assert.Empty(errors);
        RecordPosting.Check(Obj("""{ "legs": [ { "balance": "shop.shelf", "key": { "id": "posted.id" }, "create": true, "add": { "held": "1" } } ] }"""), "", errors, action: true);
        Assert.Equal(["/legs/0/create"], errors.Select(e => e.Pointer));
    }

    [Fact]
    public async Task Work_held_for_a_rollback_runs_once_after_it_and_is_dropped_by_a_commit()
    {
        using var db = PemsDbContextFactory.CreateInMemory("after-rollback-" + Guid.NewGuid());
        var ran = new List<string>();
        ActionAfterRollback.Hold(db, () => { ran.Add("a"); throw new InvalidOperationException("the log failed"); });
        ActionAfterRollback.Hold(db, () => { ran.Add("b"); return Task.CompletedTask; });
        await ActionAfterRollback.ReleaseAsync(db);
        await ActionAfterRollback.ReleaseAsync(db);
        Assert.Equal(["a", "b"], ran);

        ActionAfterRollback.Hold(db, () => { ran.Add("c"); return Task.CompletedTask; });
        ActionAfterRollback.Discard(db);
        await ActionAfterRollback.ReleaseAsync(db);
        Assert.Equal(["a", "b"], ran);
    }
}
