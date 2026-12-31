using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Application.Grids;
using PEMS.Application.Interfaces;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1342: who finds a record in the semantic search, without a database: the input <c>index.parents</c>, the models behind the entries, and the rights of the pages (the rows: RecordFindableSqlTests).</summary>
public sealed class RecordFindableTests
{
    private static RecordModel Type(string payload) => ModelRecords.Parse("shop", "note", (JsonObject)JsonNode.Parse(payload)!);

    private static List<RecordModel> ShippedModels()
        => ShippedDefinitions.All("model").Select(m => ModelRecords.Parse(m.Key.Split('.')[0], m.Key.Split('.')[1], ShippedDefinitions.Payload("model", m.Key))).ToList();

    private const string Fields = """ "fields": [ { "slug": "name", "type": "text", "maxLength": 50 }, { "slug": "order", "type": "lookup", "target": "shop.order" }, { "slug": "target-id", "type": "number" }, { "slug": "kind", "type": "text", "maxLength": 20 } ] """;

    [Theory]
    [InlineData("""[ { "field": "order" } ]""", true)]
    [InlineData("""[ { "field": "target-id", "model": "shop.offer", "where": { "kind": "Offer" } } ]""", true)]
    [InlineData("""[]""", false)]
    [InlineData("""[ { "field": "name", "model": "shop.offer" } ]""", false)]     // not an id
    [InlineData("""[ { "field": "nothing", "model": "shop.offer" } ]""", false)]
    [InlineData("""[ { "field": "target-id" } ]""", false)]                       // a number of no model
    [InlineData("""[ { "field": "order", "colour": "red" } ]""", false)]
    public void A_parent_is_a_field_with_the_id_of_a_record(string parents, bool valid)
    {
        var errors = new List<DefinitionFieldError>();
        RecordIndex.Validate(JsonNode.Parse($$"""{ "target": "knowledge-base", "type": "Note", "text": ["name"], "parents": {{parents}} }"""), Type("{" + Fields + "}"), errors);
        Assert.Equal(valid, errors.Count == 0);
    }

    [Fact]
    public async Task A_model_without_a_rule_about_its_readers_gives_nothing()
    {
        var type = Type("""{ "everyone": ["read"],""" + Fields + "}");
        Assert.EndsWith("WHERE 1 = 0", await RecordFindable.IdsAsync(new ServiceCollection().BuildServiceProvider(), type, new RecordFinder(["SystemAdmin"], "x"), [], default));
    }

    [Fact]
    public void Every_kind_of_entry_has_a_model_that_says_who_reads_it()
    {
        var keepers = KnowledgeBaseService.Keepers(ShippedModels());
        Assert.Superset(new HashSet<string> { "Attachment", "EngineeringDocument", "Letter" }, keepers.Select(k => k.Key).ToHashSet());
        Assert.All(keepers.SelectMany(k => k), t => Assert.True(t.ReadPermission is not null || t.RowAccess is not null, t.Key));
    }

    [Fact]
    public void A_file_follows_the_document_the_letter_and_the_vendor_document_it_belongs_to()
    {
        var parents = ModelRecords.Parse("ai", "file", ShippedDefinitions.Payload("model", "ai.file")).Index!.Parents;
        Assert.Equal([("document", "documents.item"), ("letter", "correspondence.letter"), ("routed-id", "vdr.item")], parents.Select(p => (p.Field, p.Model)));
        Assert.Equal("VDR", (string?)parents[2].Where!["routed-module"]);
    }

    [Fact]
    public async Task The_global_search_too_finds_a_file_only_with_the_record_it_belongs_to()   // SCRUM-1386
    {
        const string order = """{ "rowAccess": { "default": "none", "rules": [ { "permission": "Shop.View" } ] }, "fields": [ { "slug": "name", "type": "text", "maxLength": 50 } ] }""";
        const string file = """
            { "rowAccess": { "default": "none", "rules": [ { "everyone": true } ] },
              "fields": [ { "slug": "name", "type": "text", "maxLength": 50 }, { "slug": "order", "type": "lookup", "target": "shop.order" } ],
              "index": { "target": "knowledge-base", "type": "File", "text": ["name"], "parents": [ { "field": "order" } ] } }
            """;
        var services = new ServiceCollection().AddSingleton<IDefinitionStore>(new StubDefinitionStore(new PublishedDefinition("model", "shop.order", "core", 1, order, "o")))
            .AddSingleton<RecordModelRegistry>().AddSingleton<IDefinitionAccess>(new NoRight()).BuildServiceProvider();
        var type = ModelRecords.Parse("shop", "file", file);
        async Task<string> Sql(bool open)
        {
            var filter = new RecordFilter(type, []);
            await RecordFindable.NarrowAsync(services, filter, type, new RecordFinder(["Guest"], "sara"), open, default);
            return filter.Sql;
        }

        // the file itself is open to everybody; the order it belongs to is not: the search gives neither its name nor its text
        var sql = await Sql(open: false);
        Assert.Contains("[order] NOT IN (SELECT ", sql);
        Assert.Contains("1 = 0", sql);
        Assert.DoesNotContain("NOT IN (SELECT ", await Sql(open: true));   // a picker is not narrowed
    }

    /// <summary>Nobody holds a right.</summary>
    private sealed class NoRight : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(permission is null);
    }

    private sealed class Asked : IKnowledgeBaseService
    {
        public KnowledgeBaseQuestion? Question;
        public bool Off;
        public Task IndexAsync(string sourceType, int sourceId, string content) => Task.CompletedTask;
        public Task<List<KnowledgeBaseSearchResultDto>?> SearchAsync(KnowledgeBaseQuestion question, CancellationToken ct = default)
        {
            Question = question;
            return Task.FromResult<List<KnowledgeBaseSearchResultDto>?>(Off ? null : [new() { SourceType = "Letter", SourceId = 4, Content = "c", SimilarityScore = 0.9 }]);
        }
    }

    [Fact]
    public async Task The_sources_of_the_assistant_are_asked_for_the_user_who_asks()
    {
        var asked = new Asked();
        var source = new SemanticSearchProvider(new ServiceCollection().AddSingleton<IKnowledgeBaseService>(asked).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>());
        var shipped = (JsonObject)ShippedDefinitions.Payload("data-source", "chat-alike")["parameters"]!;
        var parameters = shipped.ToDictionary(p => p.Key, p => (string?)(p.Value is JsonValue v && v.TryGetValue<string>(out var text) ? text : p.Value?.ToJsonString()));
        var (items, total) = await source.QueryAsync(new GridDataRequest(new GridRequest(1, 10, [], [new GridFilter("q", "eq", "pump")], null), "en", ["Viewer"], "sara", parameters), default);
        Assert.Equal((1, 1), (items.Count, total));
        Assert.Equal(("pump", 3, "Viewer", "sara"), (asked.Question!.Text, asked.Question.Top, Assert.Single(asked.Question.Roles), asked.Question.UserName));

        asked.Off = true;   // without the AI engine nothing is searched, and the user reads so
        var refused = await Assert.ThrowsAsync<GridQueryException>(() => source.QueryAsync(new GridDataRequest(new GridRequest(1, 10, [], [new GridFilter("q", "eq", "pump")], null), "en", ["Viewer"], "sara", parameters), default));
        Assert.True(refused.ForUser);
    }

    [Theory]
    [InlineData("ai.knowledge-base", "EngineeringDocuments.View|Correspondence.View")]
    [InlineData("ai.insights", "EngineeringDocuments.View|VDR.View|Inspection.View")]
    public void The_pages_of_the_search_and_their_sources_name_their_right(string screen, string right)
    {
        var payload = ShippedDefinitions.ContainerPayload("screen", screen);
        var parts = ((JsonObject)payload["pages"]!).Concat((JsonObject)payload["sources"]!).ToList();
        Assert.All(parts, p => Assert.Equal((p.Key, right), (p.Key, (string?)p.Value!["payload"]!["permission"])));
        Assert.Equal(right, (string?)payload["menu"]!["permission"]);
    }

    [Fact]
    public void The_page_of_the_ai_search_and_its_link_in_the_model_of_the_documents_name_their_right()
    {
        const string right = "EngineeringDocuments.View";
        Assert.Equal(right, (string?)ShippedDefinitions.Payload("page", "ai-search")["permission"]);
        Assert.Equal(right, (string?)ShippedDefinitions.Payload("data-source", "ai-search-file-hits")["permission"]);
        var link = Assert.Single(ShippedDefinitions.ContainerPayload("model", "documents.item")["menu"]!["links"]!.AsArray(), l => (string?)l!["page"] == "ai-search")!;
        Assert.Equal(right, (string?)link["permission"]);
    }
}
