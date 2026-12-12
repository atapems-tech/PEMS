using System.Text.Json.Nodes;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1302 (A9 of SCRUM-1250), heavy: a lookup token in a model's numbering counts each value on its own on SQL Server. Run after R17.</summary>
public sealed class ModelNumberingTokenSqlTests
{
    private const string Space = """{ "fields": [ { "slug": "key", "type": "text", "maxLength": 10, "title": { "fa": "کلید", "en": "Key" } } ] }""";

    private const string TaskModel = """
        { "fields": [
            { "slug": "space", "type": "lookup", "target": "@module.space", "title": { "fa": "فضا", "en": "Space" } },
            { "slug": "code", "type": "text", "maxLength": 30, "numbering": "{field:space.key}-{seq:1}", "title": { "fa": "کد", "en": "Code" } } ] }
        """;

    private static Dictionary<string, string?> Values(params (string Key, string? Value)[] values) => values.ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);

    [Fact]
    public async System.Threading.Tasks.Task Two_spaces_count_separately()
    {
        await using var h = await ModelSqlHarness.StartAsync(("space", Space), ("task", TaskModel));
        var web = (await h.CreateAsync("space", new JsonObject { ["key"] = "key" }, Values(("key", "WEB")))).Returned!["id"];
        var app = (await h.CreateAsync("space", new JsonObject { ["key"] = "key" }, Values(("key", "APP")))).Returned!["id"];
        var map = new JsonObject { ["space"] = "space" };
        foreach (var space in new[] { web, web, app }) Assert.True((await h.CreateAsync("task", map, Values(("space", space)))).Ok);
        Assert.Equal(["WEB-1", "WEB-2", "APP-1"], await h.ColumnAsync("task", "code"));
    }
}
