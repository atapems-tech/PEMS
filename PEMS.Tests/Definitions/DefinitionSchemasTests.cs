using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using PEMS.UI.Manifest;
using PEMS.UI.Rendering;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1199: the schema of a kind at a pointer, declared, inferred from published definitions, or from the manifest of a component instance. Synthetic payloads only.</summary>
public sealed class DefinitionSchemasTests
{
    private const string User = "tester";

    private static JsonNode P(string json) => JsonNode.Parse(json)!;

    [Theory]
    [InlineData("""{"en":"Save","fa":"ذخیره"}""", DefinitionValueTypes.Texts)]
    [InlineData("""{"en":"Save"}""", DefinitionValueTypes.Texts)]
    [InlineData("""{"en":"Save","size":2}""", DefinitionValueTypes.Object)]
    [InlineData("""{"name":"tag"}""", DefinitionValueTypes.Object)]
    [InlineData("""[1,2]""", DefinitionValueTypes.List)]
    [InlineData("\"text\"", DefinitionValueTypes.Text)]
    [InlineData("12", DefinitionValueTypes.Number)]
    [InlineData("true", DefinitionValueTypes.YesNo)]
    public void A_value_has_one_editor_type(string json, string type) => Assert.Equal(type, DefinitionValueTypes.Of(JsonNode.Parse(json)));

    [Fact]
    public void A_pointer_escapes_appends_and_climbs()
    {
        Assert.Equal("/a~1b/c~0d", JsonPointer.Append(JsonPointer.Append("/", "a/b"), "c~d"));
        Assert.Equal(new[] { "a/b", "c~d" }, JsonPointer.Segments("/a~1b/c~0d"));
        Assert.Equal("/fields", JsonPointer.Parent("/fields/0"));
        Assert.Equal("/", JsonPointer.Parent("/fields"));
        Assert.Equal("/", JsonPointer.Parent("/"));
        Assert.Equal("x", (string)JsonPointer.Resolve(P("""{"a":[{"b":"x"}]}"""), "/a/0/b")!);
        Assert.Null(JsonPointer.Resolve(P("""{"a":[]}"""), "/a/3"));
    }

    [Fact]
    public void Properties_are_inferred_across_every_item_of_every_example_with_required_type_and_examples()
    {
        var examples = new[]
        {
            P("""{"fields":[{"name":"a","label":{"en":"A","fa":"آ"},"kind":"text"},{"name":"b","label":{"en":"B","fa":"ب"},"kind":"number","required":true}]}"""),
            P("""{"fields":[{"name":"c","label":{"en":"C","fa":"ج"},"kind":"text"}],"columns":2}""")
        };

        var items = DefinitionSchemas.Infer(examples, "/fields/7");    // any item of fields: the index does not matter
        var name = items.Single(p => p.Name == "name");
        Assert.True(name.Required);
        Assert.Equal((3, 3), (name.Present, name.Seen));
        Assert.Equal(DefinitionValueTypes.Texts, items.Single(p => p.Name == "label").Type);
        var required = items.Single(p => p.Name == "required");
        Assert.False(required.Required);
        Assert.Equal((1, DefinitionValueTypes.YesNo), (required.Present, required.Type));
        Assert.Equal(new[] { "text", "number" }, items.Single(p => p.Name == "kind").Examples);
        Assert.All(items, p => Assert.Equal("inferred", p.Source));

        Assert.Equal(items.Select(p => p.Name), DefinitionSchemas.Infer(examples, "/fields").Select(p => p.Name));   // a list stands for its items

        var root = DefinitionSchemas.Infer(examples, "/");
        Assert.True(root.Single(p => p.Name == "fields").Required);
        Assert.Equal((false, DefinitionValueTypes.Number), (root.Single(p => p.Name == "columns").Required, root.Single(p => p.Name == "columns").Type));
    }

    [Fact]
    public void One_example_never_makes_a_property_required_and_a_language_map_has_no_properties()
    {
        Assert.All(DefinitionSchemas.Infer([P("""{"a":1,"b":2}""")], "/"), p => Assert.False(p.Required));
        Assert.Empty(DefinitionSchemas.Infer([P("""{"title":{"en":"T","fa":"ت"}}""")], "/title"));
    }

    [Fact]
    public void A_declared_schema_gives_properties_through_refs_items_and_a_text_choice()
    {
        var schema = P("""
        {"type":"object","required":["fields"],"properties":{
          "fields":{"type":"array","items":{"$ref":"#/$defs/field"}},
          "title":{"oneOf":[{"type":"string"},{"type":"object","additionalProperties":{"type":"string"}}]}},
         "$defs":{"field":{"type":"object","required":["name"],"properties":{
          "name":{"type":"string","description":"The name posted"},
          "kind":{"type":["string","null"],"enum":["text","number"]},
          "span":{"type":"integer"}}}}}
        """);

        var root = DefinitionSchemas.FromSchema(schema, "/");
        Assert.Equal(new[] { "fields", "title" }, root.Select(p => p.Name));
        Assert.Equal((true, DefinitionValueTypes.List), (root[0].Required, root[0].Type));
        Assert.Equal(DefinitionValueTypes.Texts, root[1].Type);

        var field = DefinitionSchemas.FromSchema(schema, "/fields/0");
        Assert.Equal(field.Select(p => p.Name), DefinitionSchemas.FromSchema(schema, "/fields").Select(p => p.Name));
        Assert.True(field.Single(p => p.Name == "name").Required);
        Assert.Equal("The name posted", field.Single(p => p.Name == "name").Description);
        Assert.Equal(new[] { "text", "number" }, field.Single(p => p.Name == "kind").Examples);
        Assert.Equal(DefinitionValueTypes.Number, field.Single(p => p.Name == "span").Type);
        Assert.All(field, p => Assert.Equal("schema", p.Source));
        Assert.Empty(DefinitionSchemas.FromSchema(schema, "/nowhere/1"));
    }

    [Fact]
    public void An_input_is_offered_where_it_says_something_and_shown_where_it_is_written()
    {
        var value = DefinitionSchemas.FromSchema(P("""{"properties":{"kind":{"type":"string"},"value":{"type":"string","for":{"kind":["set"]}}}}"""), "/")[1];
        Assert.True(value.Fits(P("""{"kind":"set"}""").AsObject()));
        Assert.True(value.Fits(P("{}").AsObject()));
        Assert.False(value.Fits(P("""{"kind":"tell"}""").AsObject()));
        Assert.True(value.Fits(P("""{"kind":"tell","value":"1"}""").AsObject()));
    }

    [Fact]
    public void Declared_properties_come_first_and_the_inferred_ones_fill_the_rest()
    {
        IReadOnlyList<SchemaProperty> declared = [new("name", DefinitionValueTypes.Text, true, 0, 0, [], "d", "schema"), new("hint", DefinitionValueTypes.Empty, false, 0, 0, [], null, "schema")];
        IReadOnlyList<SchemaProperty> inferred = [new("extra", DefinitionValueTypes.Number, false, 1, 2, ["3"], null, "inferred"), new("hint", DefinitionValueTypes.Texts, false, 2, 2, [], null, "inferred")];
        var merged = DefinitionSchemas.Merge(declared, inferred);
        Assert.Equal(new[] { "name", "hint", "extra" }, merged.Select(p => p.Name));
        Assert.Equal((DefinitionValueTypes.Texts, 2, "schema"), (merged[1].Type, merged[1].Present, merged[1].Source));
    }

    [Fact]
    public void The_options_of_a_component_instance_follow_the_component_manifest()
    {
        var registry = new PemsComponentRegistry();
        var catalog = new ComponentManifestCatalog(registry);
        var page = P("""{"regions":{"header":[{"id":"b","component":"button","inputs":{"label":{"en":"Go","fa":"برو"}}},{"id":"t","component":"def:entity-list","inputs":{}}]}}""");

        var options = PartSchemaReader.ComponentOptions(catalog, page, "/regions/header/0/inputs");
        Assert.NotNull(options);
        Assert.Equal("/", options.Value.Under);
        Assert.Contains(options.Value.Declared, p => p.Name == "href" && p.Type == DefinitionValueTypes.Text);
        Assert.DoesNotContain(options.Value.Declared, p => p.Name == "tone");   // SCRUM-1217: a setting is in the other group
        Assert.Contains(options.Value.Declared, p => p.Name == "label" && p.Type == DefinitionValueTypes.Texts);
        Assert.Null(PartSchemaReader.ComponentOptions(catalog, page, "/regions/header/1/inputs"));   // a component definition has no manifest here
        Assert.Null(PartSchemaReader.ComponentOptions(catalog, page, "/regions/header/0"));             // the instance itself is the page's
    }

    [Fact]
    public void A_short_part_of_a_page_offers_the_inputs_of_its_component()   // SCRUM-1446
    {
        var catalog = new ComponentManifestCatalog(new PemsComponentRegistry());
        var page = P("""{"parts":{"content":[{"id":"a","grid":"/d/items","columns":[{"key":"code"}]},{"id":"b","grid":"/d/others","columns":["code"]},{"id":"t","table":"/d/lines","columns":[]}]}}""");

        foreach (var at in new[] { "/parts/content/0/columns/0", "/parts/content/1/columns/0" })
        {
            var options = PartSchemaReader.ComponentOptions(catalog, page, at);
            Assert.NotNull(options);
            Assert.Equal("/columns/0", options.Value.Under);
            Assert.Contains(options.Value.Declared, p => p.Name == "width");
        }
        Assert.NotNull(PartSchemaReader.ComponentOptions(catalog, page, "/parts/content/0/settings"));
        Assert.Null(PartSchemaReader.ComponentOptions(catalog, page, "/parts/content/0/id"));        // the part's own
        Assert.Null(PartSchemaReader.ComponentOptions(catalog, page, "/parts/content/2/columns"));   // a component definition has no manifest here
    }

    [Fact]
    public void Schema_rows_carry_the_pointer_and_the_form_for_the_type_and_a_list_has_no_links()
    {
        IReadOnlyList<SchemaProperty> props = [new("label", DefinitionValueTypes.Texts, true, 2, 2, [], null, "inferred"), new("span", DefinitionValueTypes.Number, false, 1, 2, ["2"], null, "inferred")];
        var rows = DefinitionSchemaGridProvider.Rows("core:form:x", "/fields/0", P("""{"label":{"en":"A"}}"""), props).Cast<Dictionary<string, object?>>().ToList();
        Assert.Equal("/fields/0/label", rows[0]["pointer"]);
        Assert.Equal(true, rows[0]["present"]);
        Assert.StartsWith("/f/designer-set-text?ref=core%3Aform%3Ax&pointer=%2Ffields%2F0%2Flabel&back=%2Ffields%2F0", (string)rows[0]["editUrl"]!);
        Assert.Equal(false, rows[1]["present"]);
        Assert.Equal("1/2", rows[1]["seen"]);
        Assert.Contains("/f/designer-set-scalar?", (string)rows[1]["editUrl"]!);
        Assert.EndsWith("&type=number", (string)rows[1]["editUrl"]!);

        var list = DefinitionSchemaGridProvider.Rows("core:form:x", "/fields", P("""[{"label":{"en":"A"}}]"""), props).Cast<Dictionary<string, object?>>();
        Assert.All(list, r => Assert.Equal("", r["editUrl"]));
    }

    [Fact]
    public async Task The_provider_reads_the_kind_schema_of_one_definition_from_the_published_definitions_of_its_kind()
    {
        var w = new DefinitionTestWorld();
        var (service, _, db) = w.NewService();
        foreach (var (key, help) in new[] { ("a.form", true), ("b.form", false) })
        {
            var payload = help
                ? """{"id":"a","title":{"en":"A","fa":"آ"},"action":"/a","fields":[{"name":"x","label":{"en":"X","fa":"ایکس"},"helpText":{"en":"H","fa":"ر"}}],"submitLabel":{"en":"Save","fa":"ذخیره"}}"""
                : null;
            var created = await service.CreateAsync(DefinitionTestWorld.CreateForm(key, payload), User);
            Assert.True(created.Success);
            var draft = await service.GetDraftAsync(created.Value!.Summary.Id);
            Assert.True((await service.PublishAsync(created.Value.Summary.Id, draft.Value!.Info.Revision, User)).Success);
        }

        var services = new ServiceCollection().AddSingleton<IDefinitionService>(service).AddSingleton<PEMSDbContext>(db).BuildServiceProvider();
        var provider = new DefinitionSchemaGridProvider(services.GetRequiredService<IServiceScopeFactory>());
        var request = new GridDataRequest(new GridRequest(1, 50, [], [new GridFilter("ref", "eq", "core:form:b.form"), new GridFilter("pointer", "eq", "/fields/0")], null), "en", ["SystemAdmin"], User,
            new Dictionary<string, string?>());

        var (items, total) = await provider.QueryAsync(request, CancellationToken.None);
        var rows = items.Cast<Dictionary<string, object?>>().ToDictionary(r => (string)r["name"]!);
        Assert.Equal(total, rows.Count);
        Assert.True((bool)rows["name"]["required"]!);
        Assert.True((bool)rows["name"]["present"]!);
        Assert.False((bool)rows["helpText"]["present"]!);                     // known from a.form, missing in b.form: the editor offers to add it
        Assert.Equal(DefinitionValueTypes.Texts, rows["helpText"]["type"]);
        Assert.Equal("/fields/0/helpText", rows["helpText"]["pointer"]);
    }
}
