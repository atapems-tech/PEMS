using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Tests.TestSupport;
using Xunit;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 3, model basis): spec tests of the engine inputs that move what belongs to a model into the model's definition. E1: the model <c>import</c> section gives the six actions of the
/// staged import; each input has a shipped definition that uses it (documents.item, vdr.item). Pure: no database, no server.
/// </summary>
public sealed class ModelBasisTests
{
    private static JsonObject Model(string import) => (JsonObject)JsonNode.Parse("""{ "model": { "module": "desk", "slug": "ticket" }, "import": """ + import + " }")!;

    private const string Good = """
        { "reg-import": { "label": { "fa": "ثبت", "en": "Register" }, "stage": { "file": "file", "folder": "reg/imports", "maxRows": 100 },
          "success": { "fa": "انجام شد", "en": "Done" } } }
        """;

    [Fact]
    public void The_import_section_gives_the_six_actions_of_the_staged_import_from_the_key_and_the_model()
    {
        var container = DefinitionSections.Expand("model", "", Model(Good));
        Assert.Empty(container.Problems);
        var actions = container.Definitions.Where(d => d.Kind == "action").ToDictionary(d => d.Key);
        Assert.Equal(["reg-import-stage", "reg-import-commit", "reg-import-discard", "reg-import-reject", "reg-import-template", "reg-import-errors"], actions.Keys.ToArray());
        var stage = JsonNode.Parse(actions["reg-import-stage"].PayloadJson)!.AsObject();
        Assert.Equal("record.import.stage", (string?)stage["handler"]);
        Assert.Equal("reg-import-stage", (string?)stage["parameters"]!["profile"]);   // the profile a staged batch is stored under
        Assert.Equal("desk.ticket", (string?)stage["parameters"]!["recordType"]);
        Assert.Equal("reg/imports", (string?)stage["parameters"]!["folder"]);
        Assert.Equal("/p/staged-import-review?batchId={id}&import=reg-import", (string?)stage["parameters"]!["redirect"]);
        Assert.Equal("Done", (string?)stage["success"]!["en"]);
        Assert.Equal("/p/staged-import-review?batchId={id}&import=reg-import", (string?)JsonNode.Parse(actions["reg-import-commit"].PayloadJson)!["parameters"]!["redirect"]);
        Assert.Equal("/p/reg-import", (string?)JsonNode.Parse(actions["reg-import-discard"].PayloadJson)!["parameters"]!["redirect"]);
        var template = JsonNode.Parse(actions["reg-import-template"].PayloadJson)!["parameters"]!;
        Assert.True((bool)template["get"]!);
        Assert.Null(template["batchField"]);
        Assert.Equal("id", (string?)JsonNode.Parse(actions["reg-import-errors"].PayloadJson)!["parameters"]!["batchField"]);
        foreach (var action in actions.Values)
        {
            var title = JsonNode.Parse(action.TitleJson!)!;
            Assert.Contains("Register", (string?)title["en"]);
            Assert.Contains("ثبت", (string?)title["fa"]);
            Assert.Equal(action.TitleJson, action.DescriptionJson);
        }
        Assert.Contains("import", DefinitionSections.Sections["model"]);
    }

    [Fact]
    public void An_import_states_its_label_and_stage_and_leaves_the_profile_record_type_and_redirect_to_the_engine()
    {
        Assert.Contains(DefinitionSections.Expand("model", "", Model("""{ "reg-import": { "stage": { "file": "file" } } }""")).Problems, p => p.Pointer == "/import/reg-import/label");
        Assert.Contains(DefinitionSections.Expand("model", "", Model("""{ "reg-import": { "label": { "fa": "ا", "en": "A" } } }""")).Problems, p => p.Pointer == "/import/reg-import/stage");
        Assert.Contains(DefinitionSections.Expand("model", "", Model("""{ "reg-import": { "label": { "fa": "ا", "en": "A" }, "stage": { "profile": "x" } } }""")).Problems, p => p.Code == "overlap");
        Assert.Contains(DefinitionSections.Expand("model", "", Model("""{ "Bad Key": { "label": { "fa": "ا", "en": "A" }, "stage": { "file": "f" } } }""")).Problems, p => p.Code == "invalid-key");
        Assert.Contains(DefinitionSections.Expand("model", "", Model("""{ "reg-import": { "label": { "fa": "ا", "en": "A" }, "stage": { "file": "f" }, "other": 1 } }""")).Problems, p => p.Code == "unknown-property");
    }

    [Fact]
    public void The_import_section_is_read_by_the_engine_and_never_reported_as_unread()
    {
        Assert.Empty(DefinitionSections.Unread("model", Model(Good)));
    }

    [Theory]
    [InlineData("documents.item", "mdr-import", "MDR")]
    [InlineData("vdr.item", "vdr-import", "VDR")]
    public void The_shipped_register_imports_are_sections_of_their_models_and_their_actions_are_not_written_twice(string model, string import, string label)
    {
        var payload = (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(ShippedDefinitions.Folder, "model", "core", model + ".json")))!["payload"]!;   // the container, as the file holds it
        Assert.Equal(label, (string?)payload["import"]![import]!["label"]!["en"]);
        var written = (payload["actions"] as JsonObject)?.Select(a => a.Key) ?? [];
        Assert.DoesNotContain(written, k => k.StartsWith(import + "-", StringComparison.Ordinal));
        foreach (var verb in new[] { "stage", "commit", "discard", "reject", "template", "errors" })
        {
            var action = ShippedDefinitions.Payload("action", import + "-" + verb);
            Assert.Equal(model, (string?)action["parameters"]!["recordType"]);
            Assert.Equal(import + "-stage", (string?)action["parameters"]!["profile"]);
        }
    }

    // ---- E6: link

    [Theory]
    [InlineData("""{ "VDRItem": { "address": "/VDR/Details/{id}" } }""", true)]
    [InlineData("""{ "kind:Vendor": [ { "model": "vdr.item", "id": "A", "when": "B" }, { "address": "/a/{id}" } ] }""", true)]
    [InlineData("""{ "X": { "address": "/a/{id}", "model": "vdr.item" } }""", false)]
    [InlineData("""{ "X": { "address": "//evil/{id}" } }""", false)]
    [InlineData("""{ "X": { "address": "/a" } }""", false)]
    [InlineData("""{ "bad name": { "address": "/a/{id}" } }""", false)]
    public void The_link_section_of_a_model_is_checked_as_the_document_targets_of_a_module_are(string link, bool ok)
    {
        var errors = new List<DefinitionFieldError>();
        PEMS.Web.Definitions.ModelLinks.Validate(JsonNode.Parse(link), "/link", errors);
        Assert.Equal(ok, errors.Count == 0);
    }

    [Fact]
    public async Task The_page_of_a_document_type_is_the_link_of_its_model_first_then_the_module_settings()
    {
        var store = new StubDefinitionStore(
            new PublishedDefinition("model", "b.item", "core", 1, """{ "link": { "A": { "address": "/model/{id}" }, "B": { "address": "/b/{id}" } } }""", "h1"),
            new PublishedDefinition("module", "core", "core", 1, """{ "settings": { "documentTargets": { "A": { "address": "/module/{id}" }, "C": { "address": "/c/{id}" } } } }""", "h2"));
        var targets = await PEMS.Web.Definitions.ModelLinks.TargetsAsync(store);
        Assert.Equal("/model/{id}", (string?)targets["A"]["address"]);
        Assert.Equal("/c/{id}", (string?)targets["C"]["address"]);
        Assert.Equal(3, targets.Count);
    }

    [Fact]
    public void The_shipped_models_hold_the_page_of_their_records_and_the_module_no_longer_names_them()
    {
        Assert.Equal("/EngineeringDocuments/Details/{id}", (string?)ShippedDefinitions.Payload("model", "documents.item")["link"]!["EngineeringDocument"]!["address"]);
        Assert.Equal("/VDR/Details/{id}", (string?)ShippedDefinitions.Payload("model", "vdr.item")["link"]!["kind:Vendor"]!["address"]);
        var rest = ShippedDefinitions.Payload("module", "core")["settings"]!["documentTargets"]!.AsObject();
        Assert.False(rest.ContainsKey("EngineeringDocument"));
        Assert.False(rest.ContainsKey("kind:Vendor"));
    }

    [Theory]
    [InlineData("""[ { "url": "/p/a", "icon": "bi-x", "title": { "fa": "ا", "en": "A" }, "permission": "VDR.Create" } ]""", true)]
    [InlineData("""[ { "url": "/p/a", "icon": "bi-x", "title": { "fa": "ا", "en": "A" } } ]""", true)]
    [InlineData("""[ { "url": "https://x", "icon": "bi-x", "title": { "fa": "ا", "en": "A" } } ]""", false)]
    [InlineData("""[ { "url": "/p/a", "icon": "x", "title": { "fa": "ا", "en": "A" } } ]""", false)]
    [InlineData("""[ { "url": "/p/a", "icon": "bi-x", "title": { "fa": "ا", "en": "A" }, "permission": "bad" } ]""", false)]
    public void The_palette_of_a_model_is_checked_as_the_palette_actions_of_a_module_are(string palette, bool ok)
    {
        var errors = new List<DefinitionFieldError>();
        PEMS.Web.Definitions.ModelLinks.ValidatePalette(JsonNode.Parse(palette), "/palette", errors);
        Assert.Equal(ok, errors.Count == 0);
    }

    [Fact]
    public async Task The_palette_actions_are_the_models_first_then_the_module_settings()
    {
        var store = new StubDefinitionStore(
            new PublishedDefinition("model", "a.item", "core", 1, """{ "palette": [ { "url": "/m", "icon": "bi-x", "title": { "fa": "ا", "en": "A" } } ] }""", "h1"),
            new PublishedDefinition("module", "core", "core", 1, """{ "settings": { "paletteActions": [ { "url": "/s", "icon": "bi-y", "title": { "fa": "ب", "en": "B" } } ] } }""", "h2"));
        Assert.Equal(["/m", "/s"], (await PEMS.Web.Definitions.ModelLinks.PaletteAsync(store)).Select(a => (string?)a["url"]));
    }

    [Fact]
    public void The_shipped_vdr_model_holds_its_palette_action_and_the_module_settings_hold_none()
    {
        Assert.Equal("VDR.Create", (string?)ShippedDefinitions.Payload("model", "vdr.item")["palette"]![0]!["permission"]);
        Assert.Null(ShippedDefinitions.Payload("module", "vdr")["settings"]!["paletteActions"]);
    }
}
