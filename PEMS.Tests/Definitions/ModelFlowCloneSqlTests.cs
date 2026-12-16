using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1304 (E1-B9 of SCRUM-1250), heavy: clone-record copies the record and its child rows under the copy in the step's transaction (<see cref="ModelSqlHarness"/>). Written now, run with
/// the heavy tier after R17. Synthetic slugs only.
/// </summary>
public sealed class ModelFlowCloneSqlTests
{
    private const string Strategy = """
        { "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "version", "type": "number", "title": { "fa": "نسخه", "en": "Version" } },
            { "slug": "previous-version", "type": "lookup", "target": "@module.strategy", "title": { "fa": "نسخه‌ی قبل", "en": "Previous version" } },
            { "slug": "stage", "type": "status", "title": { "fa": "مرحله", "en": "Stage" } } ] }
        """;

    private const string Task_ = """
        { "fields": [
            { "slug": "strategy", "type": "lookup", "target": "@module.strategy", "title": { "fa": "راهبرد", "en": "Strategy" } },
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } } ] }
        """;

    private const string Flow = """
        { "slug": "strategy",
          "statuses": [
            { "slug": "approved", "title": { "en": "Approved", "fa": "تأییدشده" }, "initial": true },
            { "slug": "revised", "title": { "en": "Revised", "fa": "بازنگری‌شده" }, "final": true } ],
          "transitions": [
            { "slug": "revise", "title": { "en": "Revise", "fa": "بازنگری" }, "from": [ "approved" ], "to": "revised",
              "effects": [ { "kind": "clone-record", "children": [ { "model": "@module.task", "parent": "strategy" } ], "link": "previous-version", "set": { "version": "record.version + 1" } } ] } ] }
        """;

    [Fact]
    public async Task Children_are_copied_under_the_new_row()
    {
        await using var h = await ModelSqlHarness.StartAsync(("strategy", Strategy), ("task", Task_));
        h.Workflow("strategy", Flow);
        var created = await h.CreateAsync("strategy", new JsonObject { ["title"] = "title", ["version"] = "version" },
            new Dictionary<string, string?>(StringComparer.Ordinal) { ["title"] = "Grow exports", ["version"] = "1" });
        Assert.True(created.Ok);
        var id = created.Returned!["id"]!;
        foreach (var title in new[] { "Open an office", "Hire two agents" })
            Assert.True((await h.CreateAsync("task", new JsonObject { ["strategy"] = "strategy", ["title"] = "title" },
                new Dictionary<string, string?>(StringComparer.Ordinal) { ["strategy"] = id, ["title"] = title })).Ok);

        var moved = await h.RunAsync(new WorkflowTransitionAction(h.Scopes), new JsonObject { ["recordType"] = h.Key("strategy") },
            new Dictionary<string, string?>(StringComparer.Ordinal) { ["id"] = id, ["transition"] = "revise" });
        Assert.True(moved.Ok);

        Assert.Equal(new[] { "revised", "approved" }, await h.ColumnAsync("strategy", "stage"));   // the copy starts in the initial status
        Assert.Equal(new[] { "1", "2" }, await h.ColumnAsync("strategy", "version"));
        Assert.Equal(new[] { null, id }, await h.ColumnAsync("strategy", "previous-version"));
        var parents = await h.ColumnAsync("task", "strategy");
        Assert.Equal(4, parents.Count);
        Assert.Equal(2, parents.Count(p => p != id));   // two copies under the new row
        Assert.Equal(new[] { "Open an office", "Hire two agents", "Open an office", "Hire two agents" }, await h.ColumnAsync("task", "title"));
    }
}
