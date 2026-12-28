using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1425: a form whose model was converted knows the name each of its fields had before, so an address written with it still fills the field. Synthetic data only.</summary>
public sealed class FormOldNamesTests
{
    private const string Line = """
        { "legacy": { "recordType": "shop-line", "columns": { "partId": "part" } },
          "fields": [ { "slug": "code", "type": "text", "title": { "fa": "کد", "en": "Code" } }, { "slug": "part", "type": "number", "title": { "fa": "قطعه", "en": "Part" } } ] }
        """;

    private static async Task<IReadOnlyDictionary<string, string>> AskAsync(string? parameters)
    {
        await using var services = new ServiceCollection().AddSingleton<IDefinitionStore>(new StubDefinitionStore(new PublishedDefinition("model", "shop.line", "core", 1, Line, "h"))).AddSingleton<RecordTypeRegistry>().BuildServiceProvider();
        return await new FormLoader(records: new RecordFormLoader(services.GetRequiredService<IServiceScopeFactory>())).OldNamesAsync(parameters is null ? null : JsonNode.Parse(parameters)!.AsObject(), CancellationToken.None);
    }

    [Fact]
    public async Task Only_a_field_that_had_another_name_is_given_by_the_name_the_form_uses()
    {
        var names = await AskAsync("""{ "recordType": "shop.line", "map": { "code": "code", "line-part": "part" } }""");
        Assert.Equal("line-part", Assert.Single(names).Key);
        Assert.Equal("partId", names["line-part"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("""{ "recordType": "shop.line" }""")]
    [InlineData("""{ "recordType": "shop.gone", "map": { "part": "part" } }""")]
    public async Task An_action_that_saves_no_such_record_has_none(string? parameters) => Assert.Empty(await AskAsync(parameters));

    [Theory]
    [InlineData(null, false)]
    [InlineData("""{ "model": "Users", "action": "ResetAdmin" }""", false)]
    [InlineData("""{ "steps": [ { "handler": "record.read" } ] }""", false)]
    [InlineData("""{ "recordType": "shop.line" }""", true)]
    [InlineData("""{ "load": { "operation": { "model": "Users", "action": "Get" } } }""", true)]
    public void Only_an_action_that_names_its_record_fills_the_form_from_it(string? parameters, bool names)
        => Assert.Equal(names, FormLoader.NamesRecord(parameters is null ? null : JsonNode.Parse(parameters)!.AsObject()));

    [Fact]
    public async Task A_loader_without_records_has_none() => Assert.Empty(await new FormLoader().OldNamesAsync(new JsonObject(), CancellationToken.None));
}
