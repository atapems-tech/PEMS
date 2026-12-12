using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1014 (ADR-0017): a record type declares how its rows are found by the global search: the definition check of <c>search</c>, its parsed form, the address of a hit, and the provider's contract.</summary>
public sealed class RecordSearchTests
{
    private static string Payload(string search) => $$"""
        { "titleField": "title",
          "fields": [
            { "name": "code", "type": "text", "maxLength": 30, "title": { "fa": "کد", "en": "Code" } },
            { "name": "title", "type": "text", "maxLength": 200, "title": { "fa": "عنوان", "en": "Title" } },
            { "name": "titleFa", "type": "text", "maxLength": 200, "title": { "fa": "عنوان (فارسی)", "en": "Title (Persian)" } },
            { "name": "keywords", "type": "text", "maxLength": 400, "title": { "fa": "کلیدواژه‌ها", "en": "Keywords" } },
            { "name": "itemStatus", "type": "text", "maxLength": 40, "title": { "fa": "وضعیت", "en": "Status" } },
            { "name": "rank", "type": "number", "title": { "fa": "رتبه", "en": "Rank" } } ],
          "search": {{search}} }
        """;

    private const string Search = """
        { "fields": ["title", "titleFa", "keywords"], "subLabel": "code", "where": { "itemStatus": "Published" }, "url": "/p/x-bank-view?id={id}",
          "title": { "fa": "بانک دانش", "en": "Knowledge bank" } }
        """;

    private static IReadOnlyList<DefinitionFieldError> Validate(string search) => new RecordTypeKind().Validate(Payload(search), new DefinitionLimits());

    [Fact]
    public void A_record_type_may_declare_how_its_rows_are_searched()
    {
        Assert.Empty(Validate(Search));
        var spec = RecordTypeKind.Parse("x-bank-item", Payload(Search)).Search!;
        Assert.Equal(new[] { "title", "titleFa", "keywords" }, spec.Fields);
        Assert.Equal("title", spec.Label);   // the title field when no label is named
        Assert.Equal("code", spec.SubLabel);
        Assert.Equal("Published", spec.Where!["itemStatus"]!.GetValue<string>());
        Assert.Equal("/p/x-bank-view?id=42", RecordSearch.Url(spec, 42));
        Assert.Null(RecordTypeKind.Parse("x-bank-item", Payload("null")).Search);
    }

    [Theory]
    [InlineData("[]", "/search")]
    [InlineData("{ \"fields\": [], \"url\": \"/p/x?id={id}\" }", "/search/fields")]
    [InlineData("{ \"fields\": [\"rank\"], \"url\": \"/p/x?id={id}\" }", "/search/fields/0")]
    [InlineData("{ \"fields\": [\"secret\"], \"url\": \"/p/x?id={id}\" }", "/search/fields/0")]
    [InlineData("{ \"fields\": [\"title\"] }", "/search/url")]
    [InlineData("{ \"fields\": [\"title\"], \"url\": \"https://example.org/{id}\" }", "/search/url")]
    [InlineData("{ \"fields\": [\"title\"], \"url\": \"//evil/{id}\" }", "/search/url")]
    [InlineData("{ \"fields\": [\"title\"], \"url\": \"/p/x-view\" }", "/search/url")]
    [InlineData("{ \"fields\": [\"title\"], \"url\": \"/p/x?id={id}\", \"label\": \"nope\" }", "/search/label")]
    [InlineData("{ \"fields\": [\"title\"], \"url\": \"/p/x?id={id}\", \"where\": { \"nope\": 1 } }", "/search/where/nope")]
    [InlineData("{ \"fields\": [\"title\"], \"url\": \"/p/x?id={id}\", \"where\": { \"rank\": \"high\" } }", "/search/where/rank")]
    [InlineData("{ \"fields\": [\"title\"], \"url\": \"/p/x?id={id}\", \"where\": { \"itemStatus\": { \"in\": [\"A\"] } } }", "/search/where/itemStatus")]
    [InlineData("{ \"fields\": [\"title\"], \"url\": \"/p/x?id={id}\", \"sql\": \"1=1\" }", "/search/sql")]
    public void A_bad_search_input_is_refused_at_its_pointer(string search, string pointer)
        => Assert.Contains(Validate(search), e => e.Pointer == pointer);

    [Fact]
    public void The_provider_lets_any_signed_in_user_ask_and_filters_inside_and_is_registered()
    {
        var provider = (RecordSearchProvider)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(RecordSearchProvider));
        Assert.Equal("Record", provider.EntityType);
        Assert.Equal(SearchAccessKind.AnyUser, provider.Access.Kind);
        Assert.Contains("rowAccess", provider.Access.RowScope);
        Assert.True(provider.Access.Navigable);

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PEMS.Web", "Program.cs"))) dir = dir.Parent;
        Assert.NotNull(dir);
        Assert.Contains("AddScoped<ISearchableEntityProvider, PEMS.Web.Definitions.RecordSearchProvider>", File.ReadAllText(Path.Combine(dir!.FullName, "PEMS.Web", "Definitions", "EngineRegistrations.Model.cs")));   // SCRUM-1286: moved from Program.cs into the seam, which Program.cs calls in the same place (EngineRegistrationsTests)
    }
}
