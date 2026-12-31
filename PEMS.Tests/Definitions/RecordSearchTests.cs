using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1014 (ADR-0017): a model declares how its rows are found by the global search: the definition check of <c>search</c>, its parsed form, the address of a hit, and the provider's contract.</summary>
public sealed class RecordSearchTests
{
    private static string Payload(string search) => $$"""
        { "titleField": "title",
          "fields": [
            { "slug": "code", "type": "text", "maxLength": 30, "title": { "fa": "کد", "en": "Code" } },
            { "slug": "title", "type": "text", "maxLength": 200, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "title-fa", "type": "text", "maxLength": 200, "title": { "fa": "عنوان (فارسی)", "en": "Title (Persian)" } },
            { "slug": "keywords", "type": "text", "maxLength": 400, "title": { "fa": "کلیدواژه‌ها", "en": "Keywords" } },
            { "slug": "item-status", "type": "text", "maxLength": 40, "title": { "fa": "وضعیت", "en": "Status" } },
            { "slug": "rank", "type": "number", "title": { "fa": "رتبه", "en": "Rank" } } ],
          "search": {{search}} }
        """;

    private const string Search = """
        { "fields": ["title", "title-fa", "keywords"], "subLabel": "code", "where": { "item-status": "Published" }, "url": "/p/x-bank-view?id={id}",
          "title": { "fa": "بانک دانش", "en": "Knowledge bank" } }
        """;

    private static IReadOnlyList<DefinitionFieldError> Validate(string search) => new ModelDefinitionKind().Validate(Payload(search), new DefinitionLimits());

    [Fact]
    public void A_record_type_may_declare_how_its_rows_are_searched()
    {
        Assert.Empty(Validate(Search));
        var spec = ModelRecords.Parse("x", "bank-item", Payload(Search)).Search!;
        Assert.Equal(new[] { "title", "title-fa", "keywords" }, spec.Fields);
        Assert.Equal("title", spec.Label);   // the title field when no label is named
        Assert.Equal("code", spec.SubLabel);
        Assert.Equal("Published", spec.Where!["item-status"]!.GetValue<string>());
        Assert.Equal("/p/x-bank-view?id=42", RecordSearch.Url(spec, 42));
        Assert.Null(ModelRecords.Parse("x", "bank-item", Payload("null")).Search);
    }

    [Theory]
    [InlineData("[]", "/search")]
    [InlineData("{ \"fields\": [], \"url\": \"/p/x?id={id}\" }", "/search/fields")]
    [InlineData("{ \"fields\": [\"rank\"], \"url\": \"/p/x?id={id}\" }", "/search/fields/0")]
    [InlineData("{ \"fields\": [\"secret\"], \"url\": \"/p/x?id={id}\" }", "/search/fields/0")]
    [InlineData("{ \"fields\": [\"title\"], \"url\": \"https://example.org/{id}\" }", "/search/url")]
    [InlineData("{ \"fields\": [\"title\"], \"url\": \"//evil/{id}\" }", "/search/url")]
    [InlineData("{ \"fields\": [\"title\"], \"url\": \"/p/x-view\" }", "/search/url")]
    [InlineData("{ \"fields\": [\"title\"], \"url\": \"/p/x?id={id}\", \"label\": \"nope\" }", "/search/label")]
    [InlineData("{ \"fields\": [\"title\"], \"url\": \"/p/x?id={id}\", \"where\": { \"nope\": 1 } }", "/search/where/nope")]
    [InlineData("{ \"fields\": [\"title\"], \"url\": \"/p/x?id={id}\", \"where\": { \"rank\": \"high\" } }", "/search/where/rank")]
    [InlineData("{ \"fields\": [\"title\"], \"url\": \"/p/x?id={id}\", \"where\": { \"item-status\": { \"in\": [\"A\"] } } }", "/search/where/item-status")]
    [InlineData("{ \"fields\": [\"title\"], \"url\": \"/p/x?id={id}\", \"sql\": \"1=1\" }", "/search/sql")]
    public void A_bad_search_input_is_refused_at_its_pointer(string search, string pointer)
        => Assert.Contains(Validate(search), e => e.Pointer == pointer);

    /// <summary>SCRUM-1469: fifty newer rows that hold the word somewhere do not hide the row whose number is the word.</summary>
    [Fact]
    public void The_rows_that_are_the_word_come_first_then_those_that_start_with_it()
    {
        var asked = new List<object?>();
        var order = RecordSearch.Closest(["[code]", "[title]"], "P_1", v => { asked.Add(v); return "@p" + (asked.Count - 1); });
        Assert.Equal(@"CASE WHEN [code] = @p0 OR [title] = @p0 THEN 0 WHEN [code] LIKE @p1 ESCAPE '\' OR [title] LIKE @p1 ESCAPE '\' THEN 1 ELSE 2 END ASC", order);
        Assert.Equal(new object?[] { "P_1", @"P\_1%" }, asked);
    }

    [Theory]
    [InlineData("maintenance.failure-mode")]
    [InlineData("maintenance.strategy")]
    public async Task The_name_of_a_looked_up_row_is_found_in_both_languages(string model)
    {
        using var services = new ServiceCollection().AddSingleton<IDefinitionStore>(TestSupport.ShippedFiles.Store).AddSingleton<RecordModelRegistry>().BuildServiceProvider();
        var registry = services.GetRequiredService<RecordModelRegistry>();
        var type = (await registry.GetAsync(model, default))!;
        using var db = TestSupport.PemsDbContextFactory.CreateInMemory("search-names-" + Guid.NewGuid());
        foreach (var bound in new[] { type, (await registry.GetAsync("assets.equipment-class", default))! }) Assert.Empty(ModelAdoptions.Register(bound, db.Model));   // as at the start
        var searched = await RecordGridProvider.SearchViaSqlAsync(services, type, "equipment-class", "name", ["Reader"], default);
        Assert.Equal(2, searched.Distinct().Count());   // the name and its Persian twin, as a Persian reader sees it
    }

    [Fact]
    public void The_provider_lets_any_signed_in_user_ask_and_filters_inside_and_is_registered()
    {
        var provider = (RecordSearchProvider)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(RecordSearchProvider));
        Assert.Equal("Record", provider.EntityType);
        Assert.Equal(SearchAccessKind.AnyUser, provider.Access.Kind);
        Assert.Contains("rowAccess", provider.Access.RowScope);

        var services = new ServiceCollection();
        services.AddModelEngineSearch();
        Assert.Contains(services, d => d.ServiceType == typeof(PEMS.Application.Interfaces.ISearchableEntityProvider) && d.ImplementationType == typeof(RecordSearchProvider));
    }
}
