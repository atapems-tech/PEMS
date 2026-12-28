using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1358: the definition catalog is the one place of the sections of the four kinds (the engines read their section table from it) and the definition editor shows every section and
/// input from it: the parts waves 2 and 3 added are declared with a description in fa and en, a keyed place is learned across its entries, the examples of a part are narrowed to the same
/// handler, provider or type, and a container is shown and changed as it is stored under the reference mark <c>@stored</c>.
/// </summary>
public sealed class DefinitionCatalogTests
{
    private const string User = HeldMemberWorld.User;

    // declared, and read by the engines, but used by no shipped definition yet (they have a default)
    private static readonly HashSet<string> Unused = new(StringComparer.Ordinal) { "model/access/of", "model/access/derivedOff", "model/import/*/review", "model/import/*/back", "module/module/license", "model/storage/changed", "screen/screen/form", "screen/screen/openIn", "screen/screen/origin", "module/module/origin", "model/model/origin", "model/list/*/buttons/0/group", "model/list/*/buttons/0/inDialog" };   // SCRUM-1424: the product ships its forms in the model, a screen stored at a customer still has them; access.derivedOff: the word of customer definitions before access.derived; storage.changed: the editor writes it when a user changes a type (SCRUM-1418)

    private static IReadOnlyList<JsonObject> Shipped(string kind)
        => Directory.EnumerateFiles(Path.Combine(ShippedDefinitions.Folder, kind), "*.json", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal)
            .Select(f => JsonNode.Parse(File.ReadAllText(f))?["payload"] as JsonObject).OfType<JsonObject>().Where(p => DefinitionSections.IsSectioned(kind, p)).ToList();

    private static HashSet<string> Names(IEnumerable<SchemaProperty> properties) => properties.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);

    /// <summary>The members of a section: whole ones, or (SCRUM-1429) a page, form, source or action that may stand in the short form.</summary>
    private static bool IsMembers(string? reference) => reference is "#/definitions/members" or "#/definitions/pageMembers" or "#/definitions/formMembers" or "#/definitions/sourceMembers" or "#/definitions/actionMembers";

    [Fact]
    public void The_engines_read_their_sections_from_the_catalog()
    {
        Assert.Same(DefinitionCatalog.Sections, DefinitionSections.Sections);
        Assert.Equal(DefinitionSections.ContainerKinds.OrderBy(k => k, StringComparer.Ordinal), DefinitionCatalog.Sections.Keys.OrderBy(k => k, StringComparer.Ordinal));
        foreach (var kind in DefinitionSections.ContainerKinds)
        {
            Assert.Equal(kind, DefinitionCatalog.Sections[kind][0]);   // the head section comes first
            foreach (var (name, section) in DefinitionCatalog.Schema(kind)!["properties"]!.AsObject())
            {
                Assert.False(string.IsNullOrWhiteSpace((string?)section!["description"]?["en"]), $"{kind}/{name}: en");
                Assert.False(string.IsNullOrWhiteSpace((string?)section["description"]?["fa"]), $"{kind}/{name}: fa");
                if (name != "permissions" || kind == DefinitionSections.Module)
                    Assert.Equal(DefinitionSections.Contained.ContainsKey(name), IsMembers((string?)section["$ref"]));   // a member section is declared as one (a model's access has its own permissions)
            }
        }
        Assert.Superset(new HashSet<string> { "import", "link", "palette", "index" }, DefinitionCatalog.Sections[DefinitionSections.Model].ToHashSet());
        Assert.Contains("rows", DefinitionCatalog.Sections[DefinitionSections.Flow]);
    }

    [Fact]
    public void Every_shipped_container_uses_sections_of_the_catalog()
    {
        foreach (var kind in DefinitionSections.ContainerKinds)
        {
            var known = DefinitionCatalog.Sections[kind].ToHashSet(StringComparer.Ordinal);
            var containers = Shipped(kind);
            Assert.NotEmpty(containers);
            Assert.All(containers, c => Assert.All(c.Select(p => p.Key).Where(n => n != "$schema"), n => Assert.Contains(n, known)));
        }
    }

    [Fact]
    public void The_inputs_of_waves_2_and_3_are_declared_with_a_description_in_both_languages()
    {
        IReadOnlyList<SchemaProperty> At(string kind, string pointer, string culture = "en") => DefinitionSchemas.FromSchema(DefinitionCatalog.Root, DefinitionCatalog.Schema(kind), pointer, culture);

        // a model as it is stored: the import of any key, a field, the gates, the links and the palette
        Assert.Equal(DefinitionCatalog.Sections["model"], At("model", "/").Select(p => p.Name));
        Assert.Superset(new HashSet<string> { "label", "stage", "success", "review", "back" }, Names(At("model", "/import/any-key")));
        Assert.Contains(At("model", "/import/any-key"), p => p is { Name: "label", Required: true, Type: DefinitionValueTypes.Texts });
        Assert.Superset(new HashSet<string> { "file", "folder", "sheets", "columns", "identityKey" }, Names(At("model", "/import/any-key/stage")));
        Assert.Superset(new HashSet<string> { "numbering", "numberingScope", "normalize", "sanitize", "codec", "twin", "mustExist", "labelWith" }, Names(At("model", "/fields/0")));
        Assert.Superset(new HashSet<string> { "permission", "any", "where", "message" }, Names(At("model", "/access/gates/edit")));
        Assert.Contains("address", Names(At("model", "/link/SomeDocument")));
        Assert.Superset(new HashSet<string> { "url", "title", "permission" }, Names(At("model", "/palette")));
        Assert.Superset(new HashSet<string> { "adopt", "attachments" }, Names(At("model", "/storage")));
        // a module, a screen and a flow
        Assert.Superset(new HashSet<string> { "context", "topbarLinks", "linkTargets", "documentTargets", "codeMatchers", "numberingTypes", "permissionMatrix" }, Names(At("module", "/settings")));
        Assert.Contains("replaces", Names(At("screen", "/screen")));
        Assert.Superset(new HashSet<string> { "effects", "gate", "forbidInitiator" }, Names(At("flow", "/transitions/0")));
        Assert.Superset(new HashSet<string> { "kind", "field", "model" }, Names(At("flow", "/transitions/0/effects/0")));
        Assert.Superset(new HashSet<string> { "mirror", "onFinal", "onReopen", "scope" }, Names(At("flow", "/rows")));
        // a held definition of a member section
        Assert.Superset(new HashSet<string> { "title", "payload", "version" }, Names(At("screen", "/forms/any.form")));

        // the description comes in the language asked
        var en = At("model", "/fields/0").Single(p => p.Name == "numberingScope").Description;
        var fa = At("model", "/fields/0", "fa").Single(p => p.Name == "numberingScope").Description;
        Assert.False(string.IsNullOrWhiteSpace(en));
        Assert.False(string.IsNullOrWhiteSpace(fa));
        Assert.NotEqual(en, fa);
        Assert.Equal("schema", At("model", "/fields/0")[0].Source);
    }

    [Fact]
    public void The_old_document_of_a_head_is_described_from_the_same_places()
    {
        IReadOnlyList<SchemaProperty> At(string oldKind, string pointer) => DefinitionSchemas.FromSchema(DefinitionCatalog.Root, DefinitionCatalog.HeadSchema(oldKind), pointer, "en");

        Assert.Equal(DefinitionSections.Heads["model"]!.Keys.ToHashSet(), Names(At("model", "/")));
        Assert.Contains("numberingScope", Names(At("model", "/fields/2")));
        Assert.Contains("address", Names(At("model", "/link/SomeDocument")));
        Assert.False(string.IsNullOrWhiteSpace(At("model", "/").Single(p => p.Name == "gates").Description));
        Assert.Contains("numberingScope", Names(At("record-type", "/fields/0")));
        Assert.Contains("effects", Names(At("workflow", "/transitions/0")));
        Assert.Contains("vote", Names(At("workflow", "/stages/0")));
        Assert.Contains("numberingTypes", Names(At("module", "/settings")));
        Assert.Contains("replaces", Names(At("screen", "/")));
        Assert.Null(DefinitionCatalog.HeadSchema("form"));

        // which schema the editor takes for a document: the sections of a stored container, else the old document of the kind
        Assert.Same(DefinitionCatalog.Schema("model"), DefinitionCatalog.SchemaFor("model", HeldMemberWorld.SameRowModel()));
        Assert.Same(DefinitionCatalog.HeadSchema("model"), DefinitionCatalog.SchemaFor("model", new JsonObject { ["fields"] = new JsonArray() }));
        Assert.Same(DefinitionCatalog.Schema("flow"), DefinitionCatalog.SchemaFor("flow", HeldMemberWorld.Flow()));
        Assert.Null(DefinitionCatalog.SchemaFor("form", new JsonObject { ["fields"] = new JsonArray() }));   // SCRUM-1362: an action, a data source and a page are declared now (documents)
    }

    [Fact]
    public void Every_declared_input_is_used_by_a_shipped_definition()
    {
        var missing = new List<string>();
        JsonNode? Deref(JsonNode? node)
        {
            for (var hop = 0; hop < 8 && node is JsonObject o && o["$ref"]?.ToString() is { } reference; hop++) node = JsonPointer.Resolve(DefinitionCatalog.Root, reference[1..]);
            return node;
        }
        void Visit(JsonNode? schema, IReadOnlyList<JsonNode> values, string path, int depth)
        {
            if (schema is JsonObject raw && IsMembers(raw["$ref"]?.ToString())) return;   // held definitions are described by their own kind
            if (schema is JsonObject input && input["$ref"]?.ToString().StartsWith("#/inputs/", StringComparison.Ordinal) == true) return;   // SCRUM-1362: an engine's own inputs; DefinitionCatalogInputsTests asks that an engine reads each
            if (Deref(schema) is not JsonObject s) return;
            if (s["properties"] is JsonObject properties)
                foreach (var (name, sub) in properties)
                {
                    var under = values.OfType<JsonObject>().Select(o => o[name]).OfType<JsonNode>().ToList();
                    if (depth > 0 && under.Count == 0 && !Unused.Contains($"{path}/{name}")) missing.Add($"{path}/{name}");   // depth 0: a section (reserved ones are empty)
                    Visit(sub, under, $"{path}/{name}", depth + 1);
                }
            if (s["items"] is { } items) Visit(items, values.OfType<JsonArray>().SelectMany(a => a).OfType<JsonNode>().ToList(), path + "/0", depth + 1);
            if (s["additionalProperties"] is JsonObject extra) Visit(extra, values.OfType<JsonObject>().SelectMany(o => o.Select(p => p.Value)).OfType<JsonNode>().ToList(), path + "/*", depth + 1);
        }
        foreach (var kind in DefinitionSections.ContainerKinds) Visit(DefinitionCatalog.Schema(kind), Shipped(kind), kind, 0);
        Assert.True(missing.Count == 0, "The catalog declares inputs no shipped definition uses (a wrong name, or an input without its definition): " + string.Join(", ", missing));
    }

    [Fact]
    public void A_keyed_place_is_learned_across_its_entries_and_examples_are_narrowed_to_the_same_handler()
    {
        // the imports of a model by key: the stage of one import is learned from every import of every model
        JsonNode Model(string key, string input) => new JsonObject { ["model"] = new JsonObject { ["slug"] = key }, ["fields"] = new JsonArray(), ["import"] = new JsonObject { [key] = new JsonObject { ["stage"] = new JsonObject { ["file"] = "file", [input] = 1 } } } };
        var models = new[] { Model("a-import", "maxRows"), Model("b-import", "lenient") };
        var options = new InferOptions(DefinitionCatalog.Schema("model"), DefinitionCatalog.Root);
        Assert.Equal(new HashSet<string> { "file", "maxRows" }, Names(DefinitionSchemas.Infer(models, "/import/a-import/stage")));
        Assert.Equal(new HashSet<string> { "file", "maxRows", "lenient" }, Names(DefinitionSchemas.Infer(models, "/import/a-import/stage", options)));
        Assert.True(DefinitionSchemas.Infer(models, "/import/a-import/stage", options).Single(p => p.Name == "file").Required);

        // the parameters of an action: from the actions of the same handler only; alone of its handler, from every action
        JsonNode Action(string handler, string parameter) => new JsonObject { ["kind"] = "handler", ["handler"] = handler, ["parameters"] = new JsonObject { [parameter] = true } };
        var actions = new[] { Action("record.create", "effects"), Action("record.export", "get"), Action("record.create", "steps") };
        JsonNode[] With(JsonNode edited) => [.. actions, edited];
        var mine = Action("record.create", "recordType");
        Assert.Equal(new HashSet<string> { "effects", "steps", "recordType" }, Names(DefinitionSchemas.Infer(With(mine), "/parameters", new InferOptions(Like: mine, Discriminators: DefinitionCatalog.Discriminators))));
        Assert.Equal(new HashSet<string> { "effects", "steps", "recordType", "get" }, Names(DefinitionSchemas.Infer(With(mine), "/parameters")));
        var alone = Action("record.other", "x");
        Assert.Equal(new HashSet<string> { "effects", "steps", "get", "x" }, Names(DefinitionSchemas.Infer(With(alone), "/parameters", new InferOptions(Like: alone, Discriminators: DefinitionCatalog.Discriminators))));

        // the items of a list: an item is compared with the items of its own type
        JsonNode Fields(params (string Type, string Input)[] fields) => new JsonObject { ["fields"] = new JsonArray(fields.Select(f => (JsonNode)new JsonObject { ["type"] = f.Type, [f.Input] = 1 }).ToArray()) };
        var edited = Fields(("text", "maxLength"), ("lookup", "target"));
        var others = new[] { Fields(("text", "numbering"), ("lookup", "targetLabel")), edited };
        Assert.Equal(new HashSet<string> { "type", "maxLength", "numbering" }, Names(DefinitionSchemas.Infer(others, "/fields/0", new InferOptions(Like: edited, Discriminators: DefinitionCatalog.Discriminators))));
        Assert.Equal(new HashSet<string> { "type", "target", "targetLabel" }, Names(DefinitionSchemas.Infer(others, "/fields/1", new InferOptions(Like: edited, Discriminators: DefinitionCatalog.Discriminators))));
    }

    [Fact]
    public async Task A_container_is_shown_and_changed_as_it_is_stored_under_the_stored_mark()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        var r = world.New();
        var stored = "core:screen:desk.board" + ServedDefinitions.StoredMark;
        Assert.Equal("core:screen:desk.board@stored", stored);
        Assert.Equal("core:screen:desk.board", ServedDefinitions.Plain(stored + ServedDefinitions.StoredMark));

        // the value form opens a place of the head section that no old document has, and gives the marked reference back
        var slug = Assert.Single(await r.Designer.ValueAsync(stored, "/screen/slug"));
        Assert.Equal((stored, DefinitionValueTypes.Text, "board"), (slug.Ref, slug.Type, slug.Text));

        // the designer operations change the sections themselves; everything else of the container stays
        var before = await r.PublishedAsync("screen", "desk.board");
        var set = await r.Designer.SetValueAsync(stored, "/screen/purpose", "\"custom\"", User);
        Assert.True(set.Success, set.Error);
        var draft = (await world.New().DraftAsync("screen", "desk.board"))!;
        Assert.Equal("custom", (string)draft["screen"]!["purpose"]!);
        Assert.True(JsonNode.DeepEquals(before["pages"], draft["pages"]));
        Assert.True(JsonNode.DeepEquals(before["forms"], draft["forms"]));

        // what a published screen replaces is a basic of the engines: it is read, and a change of it is refused with the reason
        var refused = await world.New().Designer.SetValueAsync(stored, "/screen/replaces", """["old-board"]""", User);
        Assert.False(refused.Success);
        Assert.Contains("This part cannot be changed: ", refused.Error);
        draft["screen"]!["replaces"] = new JsonArray("old-board");
        Assert.Equal(new[] { ("screen", "desk.old-board"), ("page", "old-board") }, DefinitionSections.Replaced("screen", "desk.board", draft));

        // SCRUM-88: a flow is opened with all its sections by the name of the workflow it holds
        var flow = await ServedDefinitions.FindAsync(world.New().Definitions, "core:workflow:desk-item-flow" + ServedDefinitions.StoredMark);
        Assert.Equal(("flow", null), (flow!.Row.Kind, flow.Held));

        // a reference that names nothing is refused with the plain name
        var none = await world.New().Designer.SetValueAsync("core:screen:desk.none@stored", "/screen/purpose", "\"custom\"", User);
        Assert.False(none.Success);
        Assert.Contains("screen/desk.none", none.Error);
    }

    [Fact]
    public async Task The_editor_grids_show_the_sections_of_a_stored_container_with_their_descriptions()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        var r = world.New();
        const string plain = "core:model:desk.task";
        var stored = plain + ServedDefinitions.StoredMark;

        // the parts: the sections as they are stored, each opened under the marked reference
        var parts = await r.GridAsync(s => new DefinitionPayloadGridProvider(s), null, ("ref", stored), ("pointer", "/"));
        Assert.Equal(new[] { "model", "fields", "forms" }, parts.Select(p => (string)p["index"]!));
        Assert.All(parts, p => Assert.Contains(Uri.EscapeDataString(stored), (string)p["openUrl"]!));

        // the properties this part can have: every section of the kind from the catalog, the missing ones offered with their description
        var sections = (await r.GridAsync(s => new DefinitionSchemaGridProvider(s), null, ("ref", stored), ("pointer", "/"))).ToDictionary(p => (string)p["name"]!);
        Assert.Equal(DefinitionCatalog.Sections["model"], sections.Keys.Take(DefinitionCatalog.Sections["model"].Count));
        Assert.True((bool)sections["fields"]["present"]!);
        Assert.False((bool)sections["import"]["present"]!);
        Assert.Equal("schema", sections["import"]["source"]);
        Assert.Contains("staged imports", (string)sections["import"]["description"]!);
        Assert.Contains(Uri.EscapeDataString(stored), (string)sections["import"]["editUrl"]!);
        Assert.Contains("designer-part", (string)sections["import"]["editUrl"]!);

        // the same model by its plain reference is its old document: the properties the mapping table gives, described from the same catalog
        var old = (await world.New().GridAsync(s => new DefinitionSchemaGridProvider(s), null, ("ref", plain), ("pointer", "/"))).ToDictionary(p => (string)p["name"]!);
        Assert.Contains("palette", old.Keys);
        Assert.DoesNotContain("import", old.Keys);
        Assert.False(string.IsNullOrWhiteSpace((string)old["link"]["description"]!));

        // the list of the workbench and the history know the definition of a marked reference
        var listed = await world.New().GridAsync(s => new DefinitionsGridProvider(s), null, ("ref", stored));
        Assert.Equal(plain, Assert.Single(listed)["ref"]);
    }
}
