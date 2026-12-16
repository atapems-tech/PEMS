using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1302 (E1-A1 of SCRUM-1250), heavy: a lookup with <c>requireActive</c> on SQL Server. A deleted or deactivated parent is refused on the lookup's field for a new value; an edit that
/// leaves the value as it is still saves. Run after R17 (the runner leaves SQL classes out of the light tiers).
/// </summary>
public sealed class ModelLookupIntegritySqlTests
{
    private const string Group = """
        { "titleField": "name", "fields": [ { "slug": "name", "type": "text", "maxLength": 100, "title": { "fa": "نام", "en": "Name" } } ] }
        """;

    private const string Line = """
        { "fields": [
            { "slug": "note", "type": "text", "maxLength": 200, "title": { "fa": "یادداشت", "en": "Note" } },
            { "slug": "group", "type": "lookup", "target": "@module.group", "requireActive": true, "title": { "fa": "گروه", "en": "Group" } } ] }
        """;

    private static readonly JsonObject GroupMap = new() { ["name"] = "name" };
    private static readonly JsonObject LineMap = new() { ["note"] = "note", ["group"] = "group" };

    private static Dictionary<string, string?> Values(params (string Key, string? Value)[] values) => values.ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);

    private static string? Id(ActionOutcome o) => o.Returned!["id"];

    [Fact]
    public async Task Posting_a_deleted_parent_id_is_refused_on_its_field()
    {
        await using var h = await ModelSqlHarness.StartAsync(("group", Group), ("line", Line));
        var gone = Id(await h.CreateAsync("group", GroupMap, Values(("name", "Gone"))));
        var later = Id(await h.CreateAsync("group", GroupMap, Values(("name", "Later"))));
        var line = await h.CreateAsync("line", LineMap, Values(("note", "first"), ("group", later)));
        Assert.True(line.Ok);
        Assert.True((await h.RunAsync(new RecordDeleteAction(h.Scopes), new JsonObject { ["recordType"] = h.Key("group") }, Values(("id", gone)))).Ok);
        Assert.True((await h.RunAsync(new RecordDeleteAction(h.Scopes), new JsonObject { ["recordType"] = h.Key("group"), ["deactivate"] = true }, Values(("id", later)))).Ok);

        var refused = await h.CreateAsync("line", LineMap, Values(("note", "second"), ("group", gone)));
        Assert.False(refused.Ok);
        Assert.Equal("group", Assert.Single(refused.FieldErrors!).Key);
        Assert.False((await h.CreateAsync("line", LineMap, Values(("note", "third"), ("group", later)))).Ok);   // deactivated
        // the first line keeps its deactivated group when its note changes
        Assert.True((await h.UpdateAsync("line", LineMap, Values(("id", Id(line)), ("note", "edited"), ("group", later)))).Ok);
    }
}
