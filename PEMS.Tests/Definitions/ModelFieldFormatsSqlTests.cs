using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Persistence.Context;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1302 (A13 of SCRUM-1250), heavy: the field formats through the write pipeline on SQL Server. A new row goes last in its rank scope, rich text is stored clean, and an update that
/// carries an old row version (the stale check of view.move) is refused and writes nothing. Run after R17 (the runner leaves SQL classes out of the light tiers).
/// </summary>
public sealed class ModelFieldFormatsSqlTests
{
    private const string Ticket = """
        { "titleField": "subject",
          "fields": [
            { "slug": "subject", "type": "text", "maxLength": 200, "title": { "fa": "موضوع", "en": "Subject" } },
            { "slug": "body", "type": "text", "multiline": true, "format": "html", "title": { "fa": "متن", "en": "Body" } },
            { "slug": "space", "type": "number", "title": { "fa": "فضا", "en": "Space" } },
            { "slug": "rank", "type": "decimal", "scale": 3, "rank": { "scope": ["space"], "active": "is-active" }, "title": { "fa": "رتبه", "en": "Rank" } } ] }
        """;

    private static readonly JsonObject Map = new() { ["subject"] = "subject", ["body"] = "body", ["space"] = "space" };

    private static Dictionary<string, string?> Values(params (string Key, string? Value)[] values) => values.ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);

    [Fact]
    public async Task A_new_row_goes_last_in_its_scope_and_rich_text_is_stored_clean()
    {
        await using var h = await ModelSqlHarness.StartAsync(("ticket", Ticket));
        Assert.True((await h.CreateAsync("ticket", Map, Values(("subject", "a"), ("space", "1"), ("body", "<p>Hi<script>alert(1)</script></p>")))).Ok);
        Assert.True((await h.CreateAsync("ticket", Map, Values(("subject", "b"), ("space", "1"), ("body", "<p><br></p>")))).Ok);
        Assert.True((await h.CreateAsync("ticket", Map, Values(("subject", "c"), ("space", "2")))).Ok);
        Assert.Equal(["1.000", "2.000", "1.000"], await h.ColumnAsync("ticket", "rank"));
        var bodies = await h.ColumnAsync("ticket", "body");
        Assert.DoesNotContain("script", bodies[0], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Hi", bodies[0], StringComparison.Ordinal);
        Assert.True(string.IsNullOrEmpty(bodies[1]));   // an empty editor is empty
    }

    [Fact]
    public async Task A_view_move_with_an_old_version_is_refused_and_writes_nothing()
    {
        await using var h = await ModelSqlHarness.StartAsync(("ticket", Ticket));
        var created = await h.CreateAsync("ticket", Map, Values(("subject", "before"), ("space", "1")));
        var id = int.Parse(created.Returned!["id"]!, CultureInfo.InvariantCulture);
        using var scope = h.Scopes.CreateScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<PEMSDbContext>();
        var type = (await services.GetRequiredService<RecordModelRegistry>().GetAsync(h.Key("ticket"), CancellationToken.None))!;
        var current = new Dictionary<string, object?>(StringComparer.Ordinal) { ["id"] = id, ["subject"] = "before", ["body"] = null, ["space"] = 1, ["rank"] = 1m, ["is-active"] = true };

        var stale = await RecordWrites.UpdateAsync(services, db, type, id, current, new() { ["subject"] = "after" }, "tester", CancellationToken.None, null, "0000000000000001");
        Assert.False(stale!.Ok);
        Assert.Equal(["before"], await h.ColumnAsync("ticket", "subject"));

        var version = (await ModelViews.VersionsAsync(db, type, [id], CancellationToken.None))[id];
        Assert.Null(await RecordWrites.UpdateAsync(services, db, type, id, current, new() { ["subject"] = "after" }, "tester", CancellationToken.None, null, version));
        Assert.Equal(["after"], await h.ColumnAsync("ticket", "subject"));
    }
}
