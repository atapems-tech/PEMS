using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1304 (E1-B8 of SCRUM-1250), heavy: update-records moves the matched siblings by their own flow's step, all or nothing, in the step's transaction (<see cref="ModelSqlHarness"/>).
/// Written now, run with the heavy tier after R17. Synthetic slugs only.
/// </summary>
public sealed class ModelFlowUpdateRecordsSqlTests
{
    private const string Strategy = """
        { "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "plan", "type": "number", "title": { "fa": "برنامه", "en": "Plan" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } } ] }
        """;

    // a sibling titled "Locked" cannot be superseded (its step's condition), so activating another one is refused as a whole
    private const string Flow = """
        { "slug": "strategy",
          "statuses": [
            { "slug": "draft", "title": { "en": "Draft", "fa": "پیش‌نویس" }, "initial": true },
            { "slug": "active", "title": { "en": "Active", "fa": "فعال" } },
            { "slug": "superseded", "title": { "en": "Superseded", "fa": "جایگزین‌شده" }, "final": true } ],
          "transitions": [
            { "slug": "activate", "title": { "en": "Activate", "fa": "فعال‌سازی" }, "from": [ "draft" ], "to": "active",
              "effects": [ { "kind": "update-records", "model": "@module.strategy", "match": { "plan": "plan" }, "where": { "stage": "active" }, "exceptSelf": true, "transition": "supersede" } ] },
            { "slug": "supersede", "title": { "en": "Supersede", "fa": "جایگزینی" }, "from": [ "active" ], "to": "superseded", "condition": "record.title != 'Locked'" } ] }
        """;

    private static readonly JsonObject Map = new() { ["title"] = "title", ["plan"] = "plan" };

    private static async Task<string> CreateAsync(ModelSqlHarness h, string title)
    {
        var created = await h.CreateAsync("strategy", Map, new Dictionary<string, string?>(StringComparer.Ordinal) { ["title"] = title, ["plan"] = "1" });
        Assert.True(created.Ok);
        return created.Returned!["id"]!;
    }

    private static Task<ActionOutcome> ActivateAsync(ModelSqlHarness h, string id)
        => h.RunAsync(new WorkflowTransitionAction(h.Scopes), new JsonObject { ["recordType"] = h.Key("strategy") },
            new Dictionary<string, string?>(StringComparer.Ordinal) { ["id"] = id, ["transition"] = "activate" });

    [Fact]
    public async Task Superseding_siblings_is_all_or_nothing()
    {
        await using var h = await ModelSqlHarness.StartAsync(("strategy", Strategy));
        h.Workflow("strategy", Flow);
        var first = await CreateAsync(h, "First");
        var second = await CreateAsync(h, "Second");
        Assert.True((await ActivateAsync(h, first)).Ok);
        Assert.True((await ActivateAsync(h, second)).Ok);   // the first is superseded by its own step
        Assert.Equal(new[] { "superseded", "active" }, await h.ColumnAsync("strategy", "stage"));

        // a locked active sibling refuses its step, so the activation and every other supersede are undone
        var locked = await CreateAsync(h, "Locked");
        Assert.True((await ActivateAsync(h, locked)).Ok);   // supersedes the second
        var third = await CreateAsync(h, "Third");
        Assert.False((await ActivateAsync(h, third)).Ok);
        Assert.Equal(new[] { "superseded", "superseded", "active", "draft" }, await h.ColumnAsync("strategy", "stage"));
    }
}
