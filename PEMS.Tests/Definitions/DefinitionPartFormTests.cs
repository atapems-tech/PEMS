using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Common;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1268: any part of a definition is edited with the inputs the catalog and the other definitions give it, not as JSON.</summary>
public sealed class DefinitionPartFormTests
{
    private const string User = "tester";
    private const string Stored = "core:model:desk.task" + ServedDefinitions.StoredMark;

    private static JsonObject P(string json) => (JsonObject)JsonNode.Parse(json)!;
    private static string Texts(JsonNode? node) => node?.ToJsonString() ?? "";

    private static OperationAnswer? Write(JsonObject root, string pointer, string shape, string? shortName, params (string Field, string? Value)[] posted)
        => DefinitionParts.Write(root, pointer, posted.Append((DefinitionParts.ShapeField, shape)).ToDictionary(p => p.Item1, p => p.Item2), shortName);

    [Fact]
    public void A_part_keeps_what_was_not_changed_and_a_blank_input_takes_its_value_away()
    {
        var root = P("""{"list":{"a":{"title":{"en":"A","fa":"آ"},"width":120.0,"note":"n","rows":{"provider":"record"}}}}""");
        Assert.Null(Write(root, "/list/a", DefinitionParts.Whole, null,
            ("part-en-title", "A"), ("part-fa-title", "ب"), ("part-number-width", "120.0"), ("part-text-note", " "), ("part-yes-no-open", "true"), ("part-number-size", "2.5"), ("part-lines-tags", "x\r\n\r\ny")));
        var part = root["list"]!["a"]!;
        Assert.Equal("ب", (string?)part["title"]!["fa"]);
        Assert.Equal("120.0", part["width"]!.ToJsonString());                      // not touched, so not rewritten
        Assert.False(((JsonObject)part).ContainsKey("note"));
        Assert.True((bool)part["open"]!);
        Assert.Equal(2.5m, part["size"]!.GetValue<decimal>());
        Assert.Equal("""["x","y"]""", part["tags"]!.ToJsonString());
        Assert.Equal("record", (string?)part["rows"]!["provider"]);                // a part of its own stays
    }

    [Fact]
    public void A_list_item_with_nothing_but_its_name_is_written_short_and_grows_when_it_gets_more()
    {
        var root = P("""{"list":{"a":{"columns":["code",{"key":"name","width":200}]}}}""");
        Assert.Null(Write(root, "/list/a/columns/0", DefinitionParts.Whole, "key", ("part-text-key", "code"), ("part-number-width", "90")));
        Assert.Null(Write(root, "/list/a/columns/1", DefinitionParts.Whole, "key", ("part-text-key", "name"), ("part-number-width", "")));
        Assert.Null(Write(root, "/list/a/columns", DefinitionParts.Item, "key", ("part-text-key", "due"), ("part-number-width", "")));
        Assert.Equal("""[{"key":"code","width":90},"name","due"]""", Texts(root["list"]!["a"]!["columns"]));
    }

    [Fact]
    public void A_new_entry_takes_a_name_and_the_objects_on_the_way_are_made()
    {
        var root = P("""{"fields":[]}""");
        Assert.Null(Write(root, "/list", DefinitionParts.Entry, null, (DefinitionParts.NameField, "orders"), ("part-en-title", "Orders"), ("part-fa-title", "سفارش‌ها")));
        Assert.Equal("Orders", (string?)root["list"]!["orders"]!["title"]!["en"]);
        Assert.Contains("already", Write(root, "/list", DefinitionParts.Entry, null, (DefinitionParts.NameField, "orders"), ("part-text-x", "1"))!.Error);
        Assert.Null(Write(root, "/access/everyone", DefinitionParts.Values, null, ("part-lines-", "Read\nExport")));
        Assert.Equal("""["Read","Export"]""", Texts(root["access"]!["everyone"]));
        Assert.Null(Write(root, "/access/everyone", DefinitionParts.Values, null, ("part-lines-", "")));
        Assert.False(((JsonObject)root["access"]!).ContainsKey("everyone"));
    }

    [Theory]
    [InlineData("part-number-width", "wide", "number")]
    [InlineData("part-en-title", "Only English", "Persian")]
    public void A_wrong_value_is_refused_in_both_languages_and_nothing_else_is_said(string field, string value, string word)
    {
        var refused = Write(P("""{"a":{}}"""), "/a", DefinitionParts.Whole, null, (field, value));
        Assert.False(refused!.Success);
        Assert.Contains(word, refused.Error);
        Assert.False(string.IsNullOrWhiteSpace(refused.MessageFa));
        Assert.False(Write(P("""{"a":{}}"""), "/a", "", null)!.Success);             // a form without its shape writes nothing
        Assert.False(Write(P("""{"a":{}}"""), "/", DefinitionParts.Entry, null, (DefinitionParts.NameField, ""), ("part-text-x", "1"))!.Success);
    }

    [Fact]
    public void Names_are_posted_with_commas_and_a_list_that_no_name_fits_is_typed()
    {
        SchemaProperty[] names = [new("fields", DefinitionValueTypes.List, false, 0, 0, [], null, "schema") { Of = "fields", ItemType = DefinitionValueTypes.Text }];
        var part = P("""{"fields":["code","due"]}""").AsObject();
        Assert.Equal(DefinitionParts.Names, Assert.Single(DefinitionParts.Inputs(part, names)).Type);
        Assert.Equal(DefinitionParts.Lines, Assert.Single(DefinitionParts.Inputs(P("""{"fields":["a, b"]}""").AsObject(), names)).Type);
        var root = P("""{"a":{"fields":["code","due"]}}""");
        Assert.Null(Write(root, "/a", DefinitionParts.Whole, null, ("part-names-fields", "due,code")));
        Assert.Equal("""["due","code"]""", Texts(root["a"]!["fields"]));
        Assert.Null(Write(root, "/a", DefinitionParts.Whole, null, ("part-names-fields", "")));
        Assert.Null(root["a"]!["fields"]);
    }

    private static readonly FormFieldsFrom From = new() { Source = "definition-part", Names = new Dictionary<string, string> { ["fields"] = "field-choices" }, NameArgs = new Dictionary<string, string> { ["ref"] = "ref" } };

    private static Task<IReadOnlyList<FieldDescriptor>> FieldsAsync(HeldMemberWorld.Request r, string pointer, string? add = null)
        => new DefinitionPartFields(r.Services().GetRequiredService<IServiceScopeFactory>()).FieldsAsync(From,
            new PipelineRequest("form", "designer-part", "core", "en", ["SystemAdmin"], User, new Dictionary<string, string?> { ["ref"] = Stored, ["pointer"] = pointer, ["add"] = add }), CancellationToken.None);

    [Fact]
    public async Task The_inputs_of_a_new_column_come_from_the_catalog_and_the_column_is_written_in_the_draft()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        var r = world.New();
        var fields = (await FieldsAsync(r, "/list/desk-tasks/columns")).ToDictionary(f => f.Name);
        Assert.Equal(DefinitionParts.Item, fields[DefinitionParts.ShapeField].Default);
        Assert.Equal(("field-choices", FieldKind.Text), (fields["part-text-key"].OptionsFrom, fields["part-text-key"].Kind));
        Assert.Equal("ref", fields["part-text-key"].OptionsArgs!["ref"]);
        Assert.Equal(FieldKind.Number, fields["part-number-width"].Kind);
        Assert.Equal("rtl", fields["part-fa-header"].Dir);
        Assert.Equal(["true", "false"], fields["part-yes-no-sortable"].Options!.Select(o => o.Value));
        Assert.NotNull(fields["part-number-width"].HelpText);

        string Posted(params (string, string)[] values) => JsonSerializer.Serialize(values.Append((DefinitionParts.ShapeField, DefinitionParts.Item)).ToDictionary(v => v.Item1, v => v.Item2));
        var saved = await r.Designer.SavePartAsync(Stored, "/list/desk-tasks/columns", Posted(("part-text-key", "name")), User);
        Assert.True(saved.Success, saved.Error);
        r = world.New();
        Assert.True((await r.Designer.SavePartAsync(Stored, "/list/desk-tasks/columns", Posted(("part-text-key", "name"), ("part-number-width", "140")), User)).Success);
        Assert.Equal("""["name",{"key":"name","width":140}]""", Texts((await world.New().DraftAsync("model", "desk.task"))!["list"]!["desk-tasks"]!["columns"]));

        // the form says what it edits
        TranslatableText? Title(params (string, string)[] asked) => new DefinitionPartFields(null!).Title(new("form", "designer-part", "core", "en", [], User, asked.ToDictionary(a => a.Item1, a => a.Item2)));
        Assert.Equal("Columns: new", Title(("pointer", "/list/desk-tasks/columns"), ("add", "yes"))!.Texts["en"]);
        Assert.Null(Title());
        // a column written short opens with its field
        var column = (await FieldsAsync(world.New(), "/list/desk-tasks/columns/0")).ToDictionary(f => f.Name);
        Assert.Equal((DefinitionParts.Whole, "name"), (column[DefinitionParts.ShapeField].Default, column["part-text-key"].Default));
    }

    [Fact]
    public async Task The_parts_of_a_form_and_its_child_rows_are_offered_with_their_choices()
    {
        var r = (await HeldMemberWorld.ShippedAsync()).New();
        var section = (await FieldsAsync(r, "/form/new-task/sections")).ToDictionary(f => f.Name);
        Assert.Equal(DefinitionParts.Item, section[DefinitionParts.ShapeField].Default);
        Assert.Superset(new HashSet<string> { "plain", "card", "tab" }, section["part-text-presentation"].Options!.Select(o => o.Value).ToHashSet());
        Assert.Superset(new HashSet<string> { "part-text-key", "part-en-title", "part-fa-title", "part-lines-fields" }, section.Keys.ToHashSet());
        Assert.Contains("part-text-openIn", (await FieldsAsync(r, "/form/new-task")).Select(f => f.Name));

        var column = (await FieldsAsync(r, "/form/new-task/fields/0/itemRows/columns")).ToDictionary(f => f.Name);
        Assert.Superset(new HashSet<string> { "text", "number", "lookup" }, column["part-text-kind"].Options!.Select(o => o.Value).ToHashSet());

        // a field written by its name alone grows when something is written under it
        var root = P("""{"form":{"new-task":{"fields":["lines"]}}}""");
        DefinitionParts.Grow("model", root, "/form/new-task/fields/0/itemRows/columns", stored: true);
        Assert.Equal("""[{"name":"lines"}]""", Texts(root["form"]!["new-task"]!["fields"]));
    }

    [Fact]
    public async Task A_place_of_free_names_asks_the_name_of_a_new_entry()
    {
        var r = (await HeldMemberWorld.ShippedAsync()).New();
        var fields = (await FieldsAsync(r, "/list", "yes")).ToDictionary(f => f.Name);
        Assert.Equal(DefinitionParts.Entry, fields[DefinitionParts.ShapeField].Default);
        Assert.True(fields[DefinitionParts.NameField].Required);
        Assert.Contains("part-en-title", fields.Keys);
        Assert.Empty(await new DefinitionPartFields(r.Services().GetRequiredService<IServiceScopeFactory>()).FieldsAsync(From,
            new PipelineRequest("form", "designer-part", "core", "en", [], User, new Dictionary<string, string?> { ["ref"] = "core:model:no.such" }), CancellationToken.None));
    }

    [Fact]
    public async Task A_region_begins_as_an_empty_list_that_takes_parts()
    {
        const string parts = "/list/desk-tasks/parts";
        var world = await HeldMemberWorld.ShippedAsync();
        foreach (var region in new[] { "content", "side" })
        {
            var fields = await FieldsAsync(world.New(), parts, "yes");
            Assert.Equal([DefinitionParts.ShapeField, DefinitionParts.NameField], fields.Select(f => f.Name));
            var saved = await world.New().Designer.SavePartAsync(Stored, parts, $$"""{ "part-shape": "{{fields[0].Default}}", "part-name": "{{region}}" }""", User);
            Assert.True(saved.Success, saved.Error);
        }
        Assert.Equal("""{"content":[],"side":[]}""", Texts((await world.New().DraftAsync("model", "desk.task"))!["list"]!["desk-tasks"]!["parts"]));
        Assert.Equal(DefinitionParts.Item, (await FieldsAsync(world.New(), parts + "/content"))[0].Default);
    }

    [Theory]
    [InlineData("order-list", null, "order-list")]
    [InlineData("Shop.Order list", null, "shop-order-list")]
    [InlineData("سفارش‌ها", "Open orders", "open-orders")]
    [InlineData("سفارش‌ها", "", null)]
    public void The_name_of_a_page_becomes_an_address(string name, string? title, string? expected) => Assert.Equal(expected, DefinitionParts.AddressOf(name, title));

    [Fact]
    public async Task A_new_list_gets_an_address_and_a_screen_is_checked_as_the_page_it_holds()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        var saved = await world.New().Designer.SavePartAsync(Stored, "/list", """{ "part-shape": "entry", "part-name": "Late tasks", "part-en-title": "Late", "part-fa-title": "دیر" }""", User);
        Assert.True(saved.Success, saved.Error);
        Assert.Contains("late-tasks", ((JsonObject)(await world.New().DraftAsync("model", "desk.task"))!["list"]!).Select(l => l.Key));

        var registry = new PEMS.UI.Rendering.PemsComponentRegistry();
        var check = new ScreenPartCheck([new PageDefinitionPart(registry, new PEMS.UI.Manifest.ComponentManifestCatalog(registry))], new DefinitionLimits());
        async Task<IEnumerable<string>> FoundAsync(string page) => (await check.CheckAsync("core", "desk.wall", $$"""{ "page": {{page}} }""")).Select(e => e.Pointer);
        Assert.Equal(["/page/regions", "/page/permission"], await FoundAsync("""{ "layout": "dashboard-page" }"""));
        Assert.Equal(["/page/regions"], await FoundAsync("""{ "layout": "dashboard-page", "permission": "desk.wall.read", "regions": { "main": [] } }"""));
        Assert.Equal(["/page/layout", "/page/regions/main/0/component"], await FoundAsync("""{ "permission": "desk.wall.read", "regions": { "main": [ { "id": "a", "component": "no-such" } ] } }"""));
    }

    private sealed class OneField : IFormFieldsSource
    {
        public string Key => "one";
        public Task<IReadOnlyList<FieldDescriptor>> FieldsAsync(FormFieldsFrom from, PipelineRequest request, CancellationToken ct)
            => Task.FromResult<IReadOnlyList<FieldDescriptor>>([new() { Name = "found", Label = "Found", Default = request.Parameters!["ref"] }]);
    }

    [Theory]
    [InlineData("one", 2)]
    [InlineData("other", 1)]
    public async Task A_form_gets_the_fields_of_its_source_after_its_own(string source, int count)
    {
        var payload = P("""{"id":"x","fields":[{"name":"ref","label":{"en":"R","fa":"ر"}}]}""");
        payload["fieldsFrom"] = new JsonObject { ["source"] = source };
        var definition = new ResolvedDefinition(new PublishedDefinition("form", "x", "core", 1, "{}", "h"), payload);
        await new FormFieldsHydrator([new OneField()]).HydrateAsync(definition, new PipelineRequest("form", "x", "core", "en", [], User, new Dictionary<string, string?> { ["ref"] = "r1" }));
        var fields = payload["fields"]!.Deserialize<List<FieldDescriptor>>(PemsJson.Options)!;
        Assert.Equal(count, fields.Count);
        if (count == 2) Assert.Equal(("found", "r1"), (fields[1].Name, fields[1].Default));
    }

    private sealed class Scheme(NextNumber? next) : INumberingService
    {
        public Task<NextNumber?> NextNumberAsync(string documentType) => Task.FromResult(documentType == "Order" ? next : null);
    }

    /// <summary>SCRUM-1540: an order asked for a number it then ignored. While a scheme gives the number, the field shows the next one and is not required.</summary>
    [Theory]
    [InlineData(null, true, false)]      // no active scheme: the number is typed
    [InlineData(false, false, true)]     // the scheme gives it
    [InlineData(true, false, false)]     // the scheme gives it, a typed one is kept
    public async Task A_numbered_field_asks_for_no_number_the_scheme_gives(bool? mayType, bool required, bool readOnly)
    {
        var payload = P("""{"id":"x","fields":[{"name":"no","label":"No","required":true,"numberedBy":"Order"},{"name":"title","label":"T","required":true}]}""");
        var definition = new ResolvedDefinition(new PublishedDefinition("form", "x", "core", 1, "{}", "h"), payload);
        await new NumberedFieldsHydrator(new Scheme(mayType is { } may ? new NextNumber("O-0007", may) : null))
            .HydrateAsync(definition, new PipelineRequest("form", "x", "core", "en", [], User, null));
        var fields = payload["fields"]!.Deserialize<List<FieldDescriptor>>(PemsJson.Options)!;
        Assert.Equal((required, readOnly), (fields[0].Required, fields[0].ReadOnly));
        Assert.Equal(mayType is null ? null : "O-0007", fields[0].Placeholder?.Resolve(new System.Globalization.CultureInfo("en")));
        Assert.True(fields[1].Required);
    }

    [Fact]
    public void A_source_of_fields_carries_every_posted_value_of_the_prefix()
    {
        var values = new Dictionary<string, string?> { ["part-text-a"] = "1", ["part-en-b"] = null, ["ref"] = "r" };
        var all = JsonSerializer.Deserialize<Dictionary<string, string?>>(OperationInvokeAction.SourceText("fields:part-", values, new Dictionary<string, object?>())!)!;
        Assert.Equal(new[] { "part-en-b", "part-text-a" }, all.Keys.Order());
        Assert.Equal("r", OperationInvokeAction.SourceText("field:ref", values, new Dictionary<string, object?>()));
        Assert.Equal("x", OperationInvokeAction.SourceText("literal:x", values, new Dictionary<string, object?>()));
    }
}
