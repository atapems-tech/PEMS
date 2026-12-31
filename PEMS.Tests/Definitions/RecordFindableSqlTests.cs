using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PEMS.AI.Interfaces;
using PEMS.AI.Models;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Persistence.Context;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1342, heavy: the semantic search on SQL Server finds only the records the asking user may open: by the read right, the row access and the search filter of their model, a file through the
/// letter it belongs to, and nothing of a type no model answers for.
/// </summary>
public sealed class RecordFindableSqlTests
{
    private const string Letter = """
        { "fields": [
            { "slug": "subject", "type": "text", "maxLength": 200, "title": { "fa": "موضوع", "en": "Subject" } },
            { "slug": "area", "type": "text", "maxLength": 50, "title": { "fa": "ناحیه", "en": "Area" } },
            { "slug": "owner", "type": "text", "maxLength": 50, "title": { "fa": "مالک", "en": "Owner" } },
            { "slug": "confidential", "type": "bool", "title": { "fa": "محرمانه", "en": "Confidential" } } ],
          "rowAccess": { "default": "none", "rules": [ { "roles": ["Reader"], "where": { "confidential": false } }, { "roles": ["Reader"], "where": { "owner": "$user" } } ] },
          "search": { "fields": ["subject"], "label": "subject", "url": "/x/{id}", "title": { "fa": "نامه", "en": "Letters" }, "where": { "area": "open" } },
          "index": { "target": "knowledge-base", "type": "@moduleL", "text": ["subject"] } }
        """;

    private const string File = """
        { "fields": [
            { "slug": "name", "type": "text", "maxLength": 200, "title": { "fa": "نام", "en": "Name" } },
            { "slug": "letter", "type": "lookup", "target": "@module.letter", "title": { "fa": "نامه", "en": "Letter" } },
            { "slug": "place", "type": "text", "maxLength": 50, "title": { "fa": "محل", "en": "Place" } },
            { "slug": "place-id", "type": "number", "title": { "fa": "شناسه محل", "en": "Place id" } } ],
          "rowAccess": { "default": "none", "rules": [ { "roles": ["Reader"] } ] },
          "index": { "target": "knowledge-base", "type": "@moduleF", "text": ["name"],
                     "parents": [ { "field": "letter" }, { "field": "place-id", "model": "@module.letter", "where": { "place": "Letter" } } ] } }
        """;

    /// <summary>A model that says nothing about its readers.</summary>
    private const string Open = """
        { "everyone": ["read"],
          "fields": [ { "slug": "name", "type": "text", "maxLength": 200, "title": { "fa": "نام", "en": "Name" } } ],
          "index": { "target": "knowledge-base", "type": "@moduleO", "text": ["name"] } }
        """;

    /// <summary>A text with "hidden" is the nearest to every question, any other is less near.</summary>
    private sealed class Model : IOllamaService
    {
        public Task<string> GenerateAsync(string prompt) => Task.FromResult("");
        public Task<string> GenerateAsync(string prompt, OllamaGenerateOptions options) => Task.FromResult("");
        public Task<float[]> GenerateEmbeddingAsync(string text) => Task.FromResult(text.Contains("hidden") ? new[] { 1f, 0f } : [0.8f, 0.6f]);
    }

    private sealed class Services(IServiceProvider inner) : IServiceProvider, IDefinitionAccess
    {
        public object? GetService(Type type) => type == typeof(IDefinitionAccess) ? this : inner.GetService(type);
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(permission is null || !roles.Contains("NoRight"));
    }

    private static async Task<int> MakeAsync(ModelSqlHarness h, KnowledgeBaseService search, string model, string type, params (string Field, string? Value)[] values)
    {
        var made = await h.CreateAsync(model, new JsonObject(values.Select(v => KeyValuePair.Create(v.Field, (JsonNode?)v.Field))), values.ToDictionary(v => v.Field, v => v.Value, StringComparer.Ordinal));
        Assert.True(made.Ok, made.FormError?.ToString());
        var id = int.Parse(made.Returned!["id"]!, System.Globalization.CultureInfo.InvariantCulture);
        await search.IndexAsync(h.Module + type, id, values[0].Value!);
        return id;
    }

    [Fact]
    public async Task Only_what_the_user_may_open_is_found_and_counted()
    {
        await using var h = await ModelSqlHarness.StartAsync(("letter", Letter), ("file", File), ("open", Open));
        using var scope = h.Scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PEMSDbContext>();
        var search = new KnowledgeBaseService(new Services(scope.ServiceProvider), db, new Model(), NullLogger<KnowledgeBaseService>.Instance) { Part = 2 };   // the entries are read in parts
        try
        {
            var plain = (await MakeAsync(h, search, "letter", "L", ("subject", "plain letter"), ("area", "open"), ("owner", "x"), ("confidential", "false"))).ToString();
            var secret = (await MakeAsync(h, search, "letter", "L", ("subject", "hidden letter"), ("area", "open"), ("owner", "boss"), ("confidential", "true"))).ToString();
            await MakeAsync(h, search, "letter", "L", ("subject", "hidden: another area"), ("area", "closed"), ("owner", "boss"), ("confidential", "false"));
            await MakeAsync(h, search, "file", "F", ("name", "file of the plain letter"), ("letter", plain));
            await MakeAsync(h, search, "file", "F", ("name", "hidden file"), ("letter", secret));
            await MakeAsync(h, search, "file", "F", ("name", "hidden file by place"), ("place", "Letter"), ("place-id", secret));
            await MakeAsync(h, search, "file", "F", ("name", "hidden file of two letters"), ("letter", plain), ("place", "Letter"), ("place-id", secret));
            await MakeAsync(h, search, "file", "F", ("name", "file of no letter"));
            await MakeAsync(h, search, "file", "F", ("name", "file of another place"), ("place", "Shelf"), ("place-id", secret));
            await MakeAsync(h, search, "open", "O", ("name", "hidden: a model without a rule"));
            await search.IndexAsync(h.Module + "X", 1, "hidden: an entry of no model");

            async Task<string[]> Find(string role, string user, int top = 50, double least = -1, params string[] types)
                => (await search.SearchAsync(new KnowledgeBaseQuestion("hidden", top, [role], user) { Types = types.Select(t => h.Module + t).ToList(), Least = least }))!.Select(f => f.Content).Order(StringComparer.Ordinal).ToArray();

            string[] everyone = ["file of another place", "file of no letter", "file of the plain letter", "plain letter"];
            string[] boss = [.. everyone.Take(3), "hidden file", "hidden file by place", "hidden file of two letters", "hidden letter", "plain letter"];
            Assert.Equal(everyone, await Find("Reader", "sara"));
            Assert.Equal(boss, await Find("Reader", "boss"));
            Assert.Empty(await Find("NoRight", "boss"));
            Assert.Empty(await Find("Guest", "sara"));
            Assert.Single(await Find("Reader", "sara", top: 1));                     // a hidden record that is nearer takes no place
            Assert.Empty(await Find("Reader", "sara", least: 0.9));
            Assert.Equal(everyone[3..], await Find("Reader", "sara", types: "L"));
            Assert.Empty(await Find("Reader", "boss", types: "X"));
        }
        finally { await db.KnowledgeBaseEntries.Where(e => e.SourceType.StartsWith(h.Module)).ExecuteDeleteAsync(); }
    }
}
