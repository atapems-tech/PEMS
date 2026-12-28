using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2f, Help): light spec tests over the shipped help articles (reference data of the model help.article, visuals of help.visual) and the seed inputs they use, in place of the deleted
/// help-article kind and applier. The checks of the old kind (both languages, a known type, stable codes, related codes that exist, a complete standard, visuals) are made here on the shipped data. No database.
/// </summary>
public sealed class HelpSeedTests
{
    private static readonly string[] Types = ["Module", "Page", "Field", "Action", "Workflow", "Faq", "Glossary", "Troubleshooting", "RoleGuide", "Concept", "DisciplineGuide", "StandardReference"];

    private static IReadOnlyList<(string Key, JsonObject Payload)> Lists(string recordType)
        => ShippedDefinitions.All("reference-data").Select(d => (d.Key, Payload: (JsonObject)JsonNode.Parse(d.PayloadJson)!))
            .SelectMany(d => d.Payload["lists"] is JsonArray inner ? inner.OfType<JsonObject>().Select(l => ((string)l["key"]!, l)) : [(d.Key, d.Payload)])
            .Where(l => (string?)l.Item2["recordType"] == recordType).ToList();

    private static string? Text(JsonObject values, string name) => values[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    [Fact]
    public void Every_shipped_help_list_passes_the_reference_data_check()
    {
        var lists = Lists("help.article").Concat(Lists("help.visual")).ToList();
        Assert.True(lists.Count >= 12);
        foreach (var (key, payload) in lists)
            Assert.Empty(new ReferenceDataKind().Validate(payload.ToJsonString(), new DefinitionLimits()));
    }

    [Fact]
    public void The_shipped_articles_keep_the_checks_the_old_kind_made()
    {
        var articles = Lists("help.article").SelectMany(l => ((JsonArray)l.Payload["rows"]!).OfType<JsonObject>().Select(r => (List: l.Key, Row: r, Ensure: ((JsonArray)l.Payload["ensure"]!)[0]!.AsObject()))).ToList();
        Assert.True(articles.Count >= 130);
        var codes = articles.Select(a => (string)a.Row["key"]!).ToList();
        Assert.Equal(codes.Count, codes.Distinct(StringComparer.OrdinalIgnoreCase).Count());   // a code is used by one article only
        foreach (var (list, row, ensure) in articles)
        {
            var code = (string)row["key"]!;
            var values = (JsonObject)row["values"]!;
            Assert.True(code.Length <= 80, code);
            Assert.Contains(Text(values, "article-type"), Types);
            Assert.Equal((string)ensure["key"]!, Text(values, "category"));   // the category of a row is the one the list ensures
            foreach (var text in new[] { "title", "summary", "content" })
                foreach (var suffix in new[] { "", "-fa" })
                    Assert.False(string.IsNullOrWhiteSpace(Text(values, text + suffix)), $"{code}: {text}{suffix} is shipped in both languages");
            Assert.True(values["display-order"] is JsonValue o && o.TryGetValue<int>(out _), code);
            if (row["fill"] is JsonObject standard)   // a standard reference: the six texts its row needs
                foreach (var name in new[] { "std-identifier", "std-issuer", "std-edition", "std-module", "std-applicability", "std-verification", "std-implementation" })
                    Assert.False(string.IsNullOrWhiteSpace(Text(standard, name)), $"{code}: {name}");
        }
        var known = codes.ToHashSet(StringComparer.Ordinal);
        foreach (var (_, row, _) in articles)
            foreach (var related in (row["links"]?["related"] as JsonArray ?? []).Select(k => (string)k!))
                Assert.Contains(related, known);   // a related article exists
    }

    [Fact]
    public void The_visuals_belong_to_shipped_articles_and_are_bilingual()
    {
        var known = Lists("help.article").SelectMany(l => ((JsonArray)l.Payload["rows"]!).OfType<JsonObject>().Select(r => (string)r["key"]!)).ToHashSet(StringComparer.Ordinal);
        var visuals = Lists("help.visual").Single();
        Assert.Equal("help-visuals", visuals.Key);
        Assert.Equal(new[] { "article", "visual-type", "caption" }, visuals.Payload["addMissing"]!.AsArray().Select(f => (string)f!));
        var rows = ((JsonArray)visuals.Payload["rows"]!).OfType<JsonObject>().ToList();
        Assert.True(rows.Count >= 12);
        foreach (var row in rows)
        {
            var values = (JsonObject)row["values"]!;
            Assert.Contains(Text(values, "article"), known);
            foreach (var name in new[] { "visual-type", "caption", "caption-fa", "accessibility", "accessibility-fa" }) Assert.False(string.IsNullOrWhiteSpace(Text(values, name)), $"{row["key"]}: {name}");
            if (Text(values, "definition") is { } definition) Assert.NotNull(JsonNode.Parse(definition)!["Nodes"]);   // the diagram is a JSON object with Nodes and Edges
        }
        // the visuals list is applied after the article lists: its key sorts after every own list of the help module (the applier orders lists by key)
        foreach (var (key, _) in Lists("help.article").Where(l => l.Key.StartsWith("help-", StringComparison.Ordinal))) Assert.True(string.CompareOrdinal(key, visuals.Key) < 0, key);
    }

    [Fact]
    public void A_list_that_moved_from_the_old_kind_names_the_values_the_old_fingerprint_held()
    {
        foreach (var (_, payload) in Lists("help.article"))
        {
            var legacy = ReferenceDataKind.Options(payload.ToJsonString()).Legacy!;
            Assert.Equal("help-article", legacy.List);
            Assert.Equal(new[] { "body.en", "body.fa", "category", "helpKey", "keywords.en", "keywords.fa", "order", "roles", "summary.en", "summary.fa", "title.en", "title.fa", "type" },
                legacy.Names.Values.Select(v => v!).Order(StringComparer.Ordinal));
            Assert.Equal(new[] { "category" }, legacy.Keys);
        }
    }

    [Fact]
    public void The_old_shape_of_a_stored_article_is_rebuilt_from_its_values()
    {
        var legacy = ReferenceDataKind.Options(Lists("help.article").First().Payload.ToJsonString()).Legacy!;
        var stored = new Dictionary<string, string?>
        {
            ["category"] = "7", ["article-type"] = "Concept", ["help-key"] = null, ["display-order"] = "3", ["relevant-roles"] = "",
            ["title"] = "T", ["title-fa"] = "ت", ["summary"] = "S", ["summary-fa"] = "", ["content"] = "<p>B</p>", ["content-fa"] = "<p>ب</p>", ["keywords"] = null, ["keywords-fa"] = "k",
        };
        var shape = RecordReferenceDataApplier.LegacyShape(legacy, slug => stored[slug], new Dictionary<string, IReadOnlyDictionary<string, string>> { ["category"] = new Dictionary<string, string> { ["7"] = "concepts" } });
        // what HelpArticleKind.Values gave for an article with no help key and no roles: the code of the category, empty texts as nothing
        var old = new SortedDictionary<string, string?>(StringComparer.Ordinal)
        {
            ["category"] = "concepts", ["type"] = "Concept", ["helpKey"] = null, ["order"] = "3", ["roles"] = null, ["title.fa"] = "ت", ["title.en"] = "T", ["summary.fa"] = null, ["summary.en"] = "S",
            ["body.fa"] = "<p>ب</p>", ["body.en"] = "<p>B</p>", ["keywords.fa"] = "k", ["keywords.en"] = null,
        };
        Assert.Equal(ReferenceDataSync.Fingerprint(old), ReferenceDataSync.Fingerprint(shape));
    }

    [Fact]
    public void The_seed_inputs_are_checked_and_only_for_a_model()
    {
        static IReadOnlyList<DefinitionFieldError> Check(string json) => new ReferenceDataKind().Validate(json, new DefinitionLimits());
        const string row = """ "rows": [ { "key": "a", "values": { "x": "1" } } ] """;
        Assert.Empty(Check("{ \"list\": \"l\", \"owner\": \"platform\", \"recordType\": \"m.x\", \"retire\": { \"field\": \"is-published\", \"value\": \"false\" }, \"defaults\": { \"on\": \"true\" }, \"addMissing\": [\"x\"]," + row + "}"));
        Assert.Contains(Check("{ \"list\": \"l\", \"owner\": \"platform\", \"recordType\": \"m-x\", \"retire\": { \"field\": \"a\", \"value\": \"b\" }," + row + "}"), e => e.Pointer == "/retire");
        Assert.Contains(Check("{ \"list\": \"l\", \"owner\": \"platform\", \"recordType\": \"m.x\", \"retire\": { \"field\": \"Bad Slug\", \"value\": \"b\" }," + row + "}"), e => e.Pointer == "/retire");
        Assert.Contains(Check("{ \"list\": \"l\", \"owner\": \"platform\", \"recordType\": \"m.x\", \"ensure\": [ { \"recordType\": \"m.y\", \"key\": \"k\" } ]," + row + "}"), e => e.Pointer == "/ensure/0");
        Assert.Contains(Check("{ \"list\": \"l\", \"owner\": \"platform\", \"recordType\": \"m.x\", \"addMissing\": []," + row + "}"), e => e.Pointer == "/addMissing");
        Assert.Contains(Check("{ \"list\": \"l\", \"owner\": \"platform\", \"recordType\": \"m.x\", \"rows\": [ { \"key\": \"a\", \"values\": { \"x\": \"1\" }, \"links\": { \"related\": \"b\" } } ] }"), e => e.Pointer == "/rows/0/links");
        Assert.Contains(Check("{ \"list\": \"l\", \"owner\": \"platform\", \"recordType\": \"m.x\", \"rows\": [ { \"key\": \"a\", \"values\": { \"x\": \"1\" }, \"fill\": { \"y\": { } } } ] }"), e => e.Pointer == "/rows/0/fill");

        var options = ReferenceDataKind.Options("{ \"retire\": { \"field\": \"f\", \"value\": \"false\" }, \"defaults\": { \"on\": true }, \"ensure\": [ { \"recordType\": \"m.c\", \"key\": \"k\", \"values\": { \"n\": \"N\" } } ] }");
        Assert.Equal(("f", "false"), (options.RetireField, options.RetireValue));
        Assert.Equal("true", options.Defaults["on"]);
        Assert.Equal("k", Assert.Single(options.Ensure).Key);
        Assert.Null(options.AddMissing);
    }

    [Fact]
    public void The_help_models_name_their_side_tables_and_no_entity_class()
    {
        var article = ModelAdoption.Parse(ShippedDefinitions.Payload("model", "help.article")["adopt"])!;
        Assert.Equal("HelpArticles", article.Store!.Name);
        Assert.Equal("HelpArticleTranslations", article.Children["title"].Table);
        Assert.Equal("HelpArticleTranslationId", article.Children["title"].RowKeyColumn);
        Assert.Equal("HelpStandardReferences", article.Children["std-identifier"].Table);
        Assert.Equal("{now}", article.Children["std-identifier"].New["CreatedDate"]);
        Assert.Equal("HelpRelatedArticles", article.Links["related"].Table);
        Assert.Equal("HelpCategories", ModelAdoption.Parse(ShippedDefinitions.Payload("model", "help.category")["adopt"])!.Store!.Name);
        Assert.Equal("HelpVisuals", ModelAdoption.Parse(ShippedDefinitions.Payload("model", "help.visual")["adopt"])!.Store!.Name);
    }

    // ---- the module settings the shell reads (context drawer, topbar links)

    private static JsonObject Head(string settings) => JsonNode.Parse("{ \"enabled\": true, \"settings\": " + settings + " }")!.AsObject();

    private static bool Valid(string settings) => new ModuleDefinitionKind().Validate(Head(settings).ToJsonString(), new DefinitionLimits()).Count == 0;

    [Fact]
    public void The_help_module_supplies_the_context_drawer_and_the_topbar_link_in_both_languages()
    {
        var module = ShippedDefinitions.Payload("module", "help");
        Assert.Empty(new ModuleDefinitionKind().Validate(module.ToJsonString(), new DefinitionLimits()));
        var settings = (JsonObject)module["settings"]!;
        var context = (JsonObject)settings[ModuleSettings.Context]!;
        Assert.Equal("/x/help-context", (string?)context["contextUrl"]);
        Assert.Contains("{code}", (string?)context["articleUrl"]);
        foreach (var (name, text) in (JsonObject)context["texts"]!)
            Assert.False(string.IsNullOrWhiteSpace(ModuleSettings.Text(text, "fa")) || string.IsNullOrWhiteSpace(ModuleSettings.Text(text, "en")), name);
        var link = Assert.Single(((JsonArray)settings[ModuleSettings.TopbarLinks]!).OfType<JsonObject>());
        Assert.Equal("/p/help", (string?)link["url"]);
        Assert.Equal("Help Center", ModuleSettings.Text(link["title"], "en"));
    }

    [Theory]
    [InlineData("{ \"topbarLinks\": [ { \"url\": \"/p/x\", \"icon\": \"bi-x\", \"title\": { \"fa\": \"ا\", \"en\": \"A\" } } ] }", true)]
    [InlineData("{ \"topbarLinks\": [ { \"url\": \"https://evil.example/\", \"icon\": \"bi-x\", \"title\": { \"fa\": \"ا\", \"en\": \"A\" } } ] }", false)]   // an address leaves the site
    [InlineData("{ \"topbarLinks\": [ { \"url\": \"//evil.example/\", \"icon\": \"bi-x\", \"title\": { \"fa\": \"ا\", \"en\": \"A\" } } ] }", false)]
    [InlineData("{ \"topbarLinks\": [ { \"url\": \"/p/x\", \"icon\": \"x\", \"title\": { \"fa\": \"ا\", \"en\": \"A\" } } ] }", false)]        // not a bootstrap icon
    [InlineData("{ \"topbarLinks\": [ { \"url\": \"/p/x\", \"icon\": \"bi-x\", \"title\": { \"en\": \"A\" } } ] }", false)]                          // one language
    [InlineData("{ \"context\": { \"contextUrl\": \"/x/c\", \"articleUrl\": \"/p/a\", \"indexUrl\": \"/p/i\" } }", false)]                              // no {code}
    [InlineData("{ \"context\": { \"contextUrl\": \"/x/c\", \"articleUrl\": \"/p/a?c={code}\", \"indexUrl\": \"/p/i\", \"texts\": { \"nope\": { \"fa\": \"ا\", \"en\": \"A\" } } } }", false)]
    [InlineData("{ \"colour\": 1 }", false)]
    [InlineData("{ \"texts\": { \"engine.required\": { \"en\": \"Fill {0}.\", \"fa\": \"«{0}» را پر کنید.\" } } }", true)]
    [InlineData("{ \"texts\": { \"engine.required\": { \"fa\": \"پر کنید.\" }, \"no.longer.known\": { \"en\": \"x\" } } }", true)]   // one language, an old key
    [InlineData("{ \"texts\": { \"engine.required\": { \"en\": \"Fill {3}.\" } } }", false)]   // a value the text does not have
    [InlineData("{ \"texts\": { \"engine.required\": \"Fill it.\" } }", false)]
    public void The_settings_groups_are_checked(string settings, bool valid) => Assert.Equal(valid, Valid(settings));

    [Fact]
    public void The_layout_and_the_options_name_no_help_address_or_text()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        foreach (var file in new[] { "PEMS.Web/Views/Shared/_Layout.cshtml", "PEMS.Web/Views/Shared/_Shell.cshtml", "PEMS.UI/Components/ContextOptions.cs", "PEMS.Web/Navigation/CommandPaletteService.cs" })
            foreach (var literal in new[] { "/p/help", "/x/help-context", "help-article-view", "Help Center", "مرکز راهنما", "bi-life-preserver", "bi-question-circle" })
                Assert.DoesNotContain(literal, File.ReadAllText(Path.Combine(root, file)), StringComparison.Ordinal);
    }
}
