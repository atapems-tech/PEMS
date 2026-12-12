using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1302 (E1-A6 part b of SCRUM-1250, A9): a model's numbering pattern may hold lookup tokens (<c>{field:space.key}</c>), which give a sequence per value, and an active admin
/// numbering scheme for the model key wins over the pattern. Synthetic data only.
/// </summary>
public sealed class ModelNumberingTokenTests
{
    private const string Space = """{ "fields": [ { "slug": "key", "type": "text", "maxLength": 10, "title": { "fa": "کلید", "en": "Key" } } ] }""";

    private const string TaskModel = """
        { "fields": [
            { "slug": "space", "type": "lookup", "target": "desk.space", "title": { "fa": "فضا", "en": "Space" } },
            { "slug": "code", "type": "text", "maxLength": 30, "numbering": "{field:space.key}-{seq:1}", "title": { "fa": "کد", "en": "Code" } } ] }
        """;

    private sealed class Store(params PublishedDefinition[] definitions) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => System.Threading.Tasks.Task.FromResult(definitions.FirstOrDefault(d => d.Kind == kind && d.Key == key));
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => System.Threading.Tasks.Task.FromResult<IReadOnlyList<PublishedDefinition>>(definitions.Where(d => d.Kind == kind).ToList());
    }

    private sealed class Scheme(string number) : INumberingService
    {
        public Task<string> GetNextNumberAsync(string documentType, string? scopeKey = null) => System.Threading.Tasks.Task.FromResult(number);
        public Task<string> ResolveNumberAsync(string documentType, string? enteredNumber, int? projectId = null, int? disciplineId = null)
            => System.Threading.Tasks.Task.FromResult(documentType == "desk.task" ? number : "");
    }

    private static ServiceProvider Services(INumberingService? scheme = null)
    {
        var services = new ServiceCollection()
            .AddSingleton<IDefinitionStore>(new Store(new PublishedDefinition(SlugKinds.Model, "desk.space", "core", 1, Space, "h-space")))
            .AddScoped<RecordTypeRegistry>();
        if (scheme is not null) services.AddSingleton(scheme);
        return services.BuildServiceProvider();
    }

    private static RecordType Type() => ModelRecords.Parse("desk", "task", TaskModel);

    [Fact]
    public void Prefix_fills_lookup_tokens()
    {
        Assert.Equal(["space.key"], RecordNumbering.Tokens("{field:space.key}-{seq:1}"));
        Assert.Equal("WEB-", RecordNumbering.Prefix("{field:space.key}-{seq:1}", new DateTime(2026, 12, 12), new Dictionary<string, string> { ["space.key"] = "WEB" }));
        Assert.Equal("{field:space.key}-{seq:1}", Type().Field("code")!.Numbering);
        Assert.Empty(new ModelDefinitionKind().Validate(TaskModel, new DefinitionLimits()));
    }

    [Fact]
    public void A_token_path_must_be_a_lookup_of_the_model()
    {
        var onText = TaskModel.Replace("{field:space.key}", "{field:code.key}", StringComparison.Ordinal);
        Assert.Contains(new ModelDefinitionKind().Validate(onText, new DefinitionLimits()), e => e.Pointer == "/fields/1/numbering" && e.Code == "unknown-field");
        // a record type keeps its own pattern: no tokens
        Assert.DoesNotMatch(RecordNumbering.Pattern, "{field:space.key}-{seq:1}");
    }

    [Fact]
    public async Task An_empty_token_value_refuses_the_save()
    {
        await using var services = Services();
        var row = new Dictionary<string, object?>(StringComparer.Ordinal) { ["space"] = null };
        var (refusal, tokens) = await RecordWrites.NumberingAsync(services, null!, Type(), new System.Text.Json.Nodes.JsonObject { ["map"] = new System.Text.Json.Nodes.JsonObject { ["space"] = "space" } }, row, CancellationToken.None);
        Assert.Null(tokens);
        Assert.Equal("space", Assert.Single(refusal!.FieldErrors!).Key);
    }

    [Fact]
    public async Task An_active_scheme_wins_over_the_pattern()
    {
        await using var services = Services(new Scheme("TSK-0042"));
        var row = new Dictionary<string, object?>(StringComparer.Ordinal) { ["space"] = null };
        var (refusal, tokens) = await RecordWrites.NumberingAsync(services, null!, Type(), null, row, CancellationToken.None);
        Assert.Null(refusal);
        Assert.Null(tokens);
        Assert.Equal("TSK-0042", row["code"]);
    }
}
