using System.Text.Json.Nodes;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1445: the helpers the record parts share: the posted values a row must hold, the address of a model and an ISO date in a column's format.</summary>
public sealed class RecordHelpersTests
{
    private const string Note = """
        { "fields": [
            { "slug": "name", "type": "text", "title": { "fa": "نام", "en": "Name" } },
            { "slug": "space", "type": "number", "title": { "fa": "فضا", "en": "Space" } } ] }
        """;

    private static readonly RecordModel Type = ModelRecords.Parse("wq", "note", Note);

    private static JsonObject Json(string text) => JsonNode.Parse(text)!.AsObject();

    [Fact]
    public void A_match_keeps_the_rows_that_hold_the_posted_values()
    {
        var parameters = new List<object?>();
        var filter = new RecordFilter(Type, parameters);
        Assert.True(filter.Match(Json("""{ "name": "typed" }"""), new Dictionary<string, string?> { ["typed"] = "A" }, null));
        Assert.Equal($" WHERE {RecordSql.Column(Type, "name")} = @p0", filter.Sql);
        Assert.Equal(["A"], parameters);
    }

    [Theory]
    [InlineData("""{ "other": "typed" }""")]    // not a field
    [InlineData("""{ "space": "typed" }""")]    // a value that does not fit
    public void A_match_that_cannot_be_asked_is_false(string match)
        => Assert.False(new RecordFilter(Type, []).Match(Json(match), new Dictionary<string, string?> { ["typed"] = "A" }, null));

    [Theory]
    [InlineData("wq.note", true)]
    [InlineData("note", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void The_address_of_a_model_has_a_module(string? key, bool expected) => Assert.Equal(expected, RecordSql.IsModel(key));

    [Fact]
    public void An_iso_date_is_shown_in_the_format_of_its_column()
    {
        Assert.Equal("26/12/2026", FileExportAction.FormattedDate("2026-12-26T10:30:00", "dd/MM/yyyy"));
        Assert.Null(FileExportAction.FormattedDate("no date", "dd/MM/yyyy"));
    }

    [Fact]
    public void A_file_step_that_is_not_set_up_is_refused()
        => Assert.NotEmpty(new FileUploadAction(null!, null!).ValidateParameters(Json("""{ "field": "not a name" }""")));
}
