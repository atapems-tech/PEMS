using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1294 (E2 IB3b of SCRUM-1250), heavy: the rank handlers over real model tables (<see cref="ModelSqlHarness"/>): the order written, and the lead gate (A10's exists with where) asked
/// for the ranked row's space. Written now, run with the heavy tier after R17. Synthetic slugs only.
/// </summary>
public sealed class RecordRanksSqlTests
{
    private const string Member = """
        { "fields": [
            { "slug": "space", "type": "text", "maxLength": 40, "title": { "fa": "فضا", "en": "Space" } },
            { "slug": "user", "type": "text", "maxLength": 100, "title": { "fa": "کاربر", "en": "User" } },
            { "slug": "role", "type": "text", "maxLength": 20, "title": { "fa": "نقش", "en": "Role" } } ] }
        """;

    private const string TaskModel = """
        { "titleField": "title",
          "fields": [
            { "slug": "title", "type": "text", "maxLength": 100, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "space", "type": "text", "maxLength": 40, "title": { "fa": "فضا", "en": "Space" } },
            { "slug": "rank", "type": "decimal", "scale": 3, "title": { "fa": "رتبه", "en": "Rank" },
              "rank": { "scope": ["space"],
                        "gate": { "exists": { "model": "@module.member", "match": { "space": "space" }, "user": "user", "where": { "role": "Lead" } } } } } ] }
        """;

    private static async Task<(ModelSqlHarness H, List<int> Ids)> SeedAsync(string role)
    {
        var h = await ModelSqlHarness.StartAsync(("member", Member), ("task", TaskModel));
        Assert.True((await h.CreateAsync("member", new JsonObject { ["space"] = "space", ["user"] = "user", ["role"] = "role" },
            new Dictionary<string, string?> { ["space"] = "S1", ["user"] = "tester", ["role"] = role })).Ok);
        foreach (var title in new[] { "Survey", "Design", "Build" })
            Assert.True((await h.CreateAsync("task", new JsonObject { ["title"] = "title", ["space"] = "space" }, new Dictionary<string, string?> { ["title"] = title, ["space"] = "S1" })).Ok);
        var ids = (await h.ColumnAsync("task", "id")).Select(v => int.Parse(v!, CultureInfo.InvariantCulture)).ToList();
        return (h, ids);
    }

    private static async Task<List<decimal>> RanksAsync(ModelSqlHarness h)
        => (await h.ColumnAsync("task", "rank")).Select(v => decimal.Parse(v!, CultureInfo.InvariantCulture)).ToList();

    private static JsonObject Rank(ModelSqlHarness h) => new() { ["recordType"] = h.Key("task"), ["field"] = "rank" };

    [Fact]
    public async Task Rank_actions_write_the_order_in_one_transaction()
    {
        var (h, ids) = await SeedAsync("Lead");
        await using var _ = h;
        Assert.Equal([1m, 2m, 3m], await RanksAsync(h));   // a new row goes last (A13's rank step)

        Assert.True((await h.RunAsync(new RankUpAction(h.Scopes), Rank(h), new Dictionary<string, string?> { ["id"] = ids[2].ToString(CultureInfo.InvariantCulture) })).Ok);
        Assert.Equal([1m, 3m, 2m], await RanksAsync(h));   // Build swapped with Design

        var order = $"[{ids[1]},{ids[0]}]";   // Design before Survey, in their own slots 1 and 3
        Assert.True((await h.RunAsync(new RankReorderAction(h.Scopes), Rank(h), new Dictionary<string, string?> { ["ids"] = order })).Ok);
        Assert.Equal([3m, 1m, 2m], await RanksAsync(h));
    }

    [Fact]
    public async Task A_member_who_is_not_a_lead_is_refused_by_the_rank_action()
    {
        var (h, ids) = await SeedAsync("Member");
        await using var _ = h;
        var refused = await h.RunAsync(new RankUpAction(h.Scopes), Rank(h), new Dictionary<string, string?> { ["id"] = ids[2].ToString(CultureInfo.InvariantCulture) });
        Assert.False(refused.Ok);
        Assert.Equal("You are not allowed to do this.", refused.FormError!.Resolve(CultureInfo.GetCultureInfo("en")));
        Assert.Equal([1m, 2m, 3m], await RanksAsync(h));   // nothing written
    }
}
