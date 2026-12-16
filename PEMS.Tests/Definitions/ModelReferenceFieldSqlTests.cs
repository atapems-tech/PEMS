using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1302 (A8 of SCRUM-1250), heavy: a polymorphic reference is stored as <c>target/id</c> on SQL Server, and a value whose target the field does not list is refused on its field.
/// Run after R17 (the runner leaves SQL classes out of the light tiers).
/// </summary>
public sealed class ModelReferenceFieldSqlTests
{
    private const string Ticket = """{ "titleField": "subject", "fields": [ { "slug": "subject", "type": "text", "maxLength": 200, "title": { "fa": "موضوع", "en": "Subject" } } ] }""";

    private const string Note = """
        { "fields": [ { "slug": "owner", "type": "reference", "targets": ["@module.ticket"], "title": { "fa": "مالک", "en": "Owner" } } ] }
        """;

    private static Dictionary<string, string?> Values(params (string Key, string? Value)[] values) => values.ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);

    [Fact]
    public async Task A_reference_is_stored_as_target_and_id()
    {
        await using var h = await ModelSqlHarness.StartAsync(("ticket", Ticket), ("note", Note));
        var ticket = await h.CreateAsync("ticket", new JsonObject { ["subject"] = "subject" }, Values(("subject", "a")));
        var owner = h.Key("ticket") + "/" + ticket.Returned!["id"];
        Assert.True((await h.CreateAsync("note", new JsonObject { ["owner"] = "owner" }, Values(("owner", owner)))).Ok);
        Assert.Equal([owner], await h.ColumnAsync("note", "owner"));
        var refused = await h.CreateAsync("note", new JsonObject { ["owner"] = "owner" }, Values(("owner", "other.model/1")));
        Assert.False(refused.Ok);
        Assert.Equal("owner", Assert.Single(refused.FieldErrors!).Key);
    }
}
