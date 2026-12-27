using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (E6, E6b, E6c of the MOC pilot): a model may open verbs to every signed-in user (<c>everyone</c>), turn derived verbs off (<c>derivedOff</c>) and read the label of a
/// lookup with its own read right (<c>labelWith</c>). Synthetic data only.
/// </summary>
public sealed class ModelOpenAccessTests
{
    private const string Open = """
        { "titleField": "title", "everyone": ["read", "create", "edit", "steps"], "derivedOff": ["edit", "delete", "export", "toggle"],
          "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "required": true, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "project", "type": "lookup", "target": "core.project", "targetLabel": "project-name", "labelWith": "model", "title": { "fa": "پروژه", "en": "Project" } } ] }
        """;

    private const string Closed = """
        { "titleField": "title",
          "fields": [ { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } } ] }
        """;

    private static PublishedDefinition Model(string payload) => new("model", "desk.change", "core", 1, payload, "h-" + payload.Length, """{ "fa": "تغییر", "en": "Change" }""");

    private sealed class Store(params PublishedDefinition[] definitions) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(definitions.FirstOrDefault(d => d.Kind == kind && d.Key == key));
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(definitions.Where(d => d.Kind == kind).ToList());
    }

    private static async Task<JsonObject?> Derived(string kind, string key, string payload)
        => await new DerivedModelStore(new Store(Model(payload))).GetPublishedAsync(kind, key) is { } d ? JsonNode.Parse(d.PayloadJson)!.AsObject() : null;

    [Fact]
    public void The_inputs_are_valid_and_a_wrong_list_is_refused()
    {
        var kind = new ModelDefinitionKind();
        Assert.Empty(kind.Validate(Open, new DefinitionLimits()));
        Assert.Contains(kind.Validate(Open.Replace("\"steps\"]", "\"bogus\"]", StringComparison.Ordinal), new DefinitionLimits()), e => e.Pointer == "/everyone");
        Assert.Contains(kind.Validate(Open.Replace("\"toggle\"]", "\"toggle\", \"toggle\"]", StringComparison.Ordinal), new DefinitionLimits()), e => e.Pointer == "/derivedOff");
        Assert.Contains(kind.Validate(Open.Replace("\"maxLength\": 120, \"required\": true,", "\"maxLength\": 120, \"labelWith\": \"model\",", StringComparison.Ordinal), new DefinitionLimits()),
            e => e.Pointer == "/fields/0/labelWith");
    }

    [Fact]
    public void Everyone_needs_no_permission_for_the_listed_verbs_but_delete_keeps_its_own()
    {
        var open = ModelRecords.Parse("desk", "change", Open);
        Assert.Equal((null, null, null, "desk.change.delete"), (open.ReadPermission, open.CreatePermission, open.EditPermission, open.DeletePermission));
        Assert.Null(ModelOpenAccess.StepPermission(open, "approve"));
        Assert.Equal("desk.change.approve", ModelOpenAccess.StepPermission(open, "approve", required: true));   // requirePermission keeps the step's permission

        var closed = ModelRecords.Parse("desk", "change", Closed);
        Assert.Equal(("desk.change.read", "desk.change.write", "desk.change.write"), (closed.ReadPermission, closed.CreatePermission, closed.EditPermission));
        Assert.Equal("desk.change.approve", ModelOpenAccess.StepPermission(closed, "approve"));

        var info = ModelInfo.From(Model(Open))!;
        Assert.Equal((null, null, null), (info.ReadPermission, info.CreatePermission, info.SavePermission));
        Assert.Equal("desk.change.read", ModelInfo.From(Model(Closed))!.ReadPermission);
    }

    [Fact]
    public async Task The_derived_parts_of_an_open_model_name_no_permission()
    {
        var page = (await Derived("page", "desk.change", Open))!;
        Assert.False(page.ContainsKey("permission"));
        Assert.False(page["args"]!.AsObject().ContainsKey("newPermission"));
        Assert.False((await Derived("form", "desk.change", Open))!.ContainsKey("permission"));
        Assert.False((await Derived("action", "desk.change.save", Open))!.ContainsKey("permission"));
        Assert.Equal("desk.change.read", (string?)(await Derived("page", "desk.change", Closed))!["permission"]);
    }

    [Fact]
    public async Task Derived_off_verbs_are_not_derived_whatever_the_screens_say()
    {
        Assert.Null(await Derived("action", "desk.change.delete", Open));
        Assert.Null(await Derived("action", "desk.change.export", Open));
        Assert.Null(await Derived("action", "desk.change." + ModelDefaults.ToggleSuffix, Open));
        Assert.NotNull(await Derived("action", "desk.change.delete", Closed));   // a model without derivedOff keeps the old rule (no screen: every button)

        var save = (await Derived("action", "desk.change.save", Open))!["parameters"]!;
        Assert.False((bool)save["update"]!);   // PUT /api/m/x is refused
        Assert.NotNull(save["create"]!["map"]);
        Assert.False((bool)(await Derived("form", "desk.change", Open))!["modes"]!["edit"]!);

        var list = (await Derived("page", "desk.change", Open))!["args"]!;
        Assert.Null(list["exportUrl"]);
        Assert.NotNull(list["newUrl"]);
        Assert.Equal(new[] { "open" }, list["columns"]!.AsArray().Last()!["actions"]!.AsArray().Select(a => (string?)a!["key"]));
        Assert.Null((await Derived("page", "desk.change._detail", Open))!["args"]!["editHref"]);
    }

    [Fact]
    public void Label_with_model_covers_only_the_target_label_of_its_model()
    {
        var type = ModelRecords.Parse("desk", "change", Open);
        var project = type.Field("project");
        Assert.True(project!.LabelByModel);
        var target = Target("core", "project");
        Assert.True(ModelLabelWith.Covers(project, target, ["project-name"]));
        Assert.False(ModelLabelWith.Covers(project, target, ["client-name"]));
        Assert.False(ModelLabelWith.Covers(project, Target("organization", "discipline"), ["project-name"]));
        Assert.False(ModelLabelWith.Covers(type.Field("title"), target, ["project-name"]));
        // a target with a fixed access gives only the fields it names for labels
        Assert.False(ModelLabelWith.Covers(project, target with { Fixed = true }, ["project-name"]));
        Assert.True(ModelLabelWith.Covers(project, target with { Fixed = true, FixedLabels = ["project-name"] }, ["project-name"]));

        var info = ModelInfo.From(Model(Open))!;
        var options = ModelDefaults.TargetOptions(info.Field("project")!, info)["parameters"]!;
        Assert.Equal(("core.project", "project-name"), ((string?)options["recordType"], (string?)options["label"]));
        Assert.Equal(("desk.change", "project"), ((string?)options[RecordChoicesOf.Model], (string?)options[RecordChoicesOf.Field]));
        var plain = ModelInfo.From(Model(Open.Replace(", \"labelWith\": \"model\"", "", StringComparison.Ordinal)))!;
        Assert.Null(ModelDefaults.TargetOptions(plain.Field("project")!, plain)["parameters"]![RecordChoicesOf.Model]);
    }

    private static RecordType Target(string module, string slug) => ModelRecords.Parse(module, slug, """
        { "fields": [ { "slug": "project-name", "type": "text", "title": { "fa": "نام", "en": "Name" } }, { "slug": "client-name", "type": "text", "title": { "fa": "کارفرما", "en": "Client" } } ] }
        """);

    [Fact]
    public void The_options_source_takes_model_and_field_together()
    {
        var provider = new RecordOptionsProvider(null!);
        JsonObject P(string extra) => JsonNode.Parse("""{ "recordType": "core.project", "label": "project-name" """ + extra + " }")!.AsObject();
        Assert.DoesNotContain(provider.ValidateParameters(P(""", "model": "desk.change", "field": "project" """)), e => e.Pointer == "/model");
        Assert.Contains(provider.ValidateParameters(P(""", "model": "desk.change" """)), e => e.Pointer == "/model");
        Assert.Contains(provider.ValidateParameters(P(""", "model": "change", "field": "project" """)), e => e.Pointer == "/model");
    }

    [Fact]
    public void The_sections_carry_the_new_model_inputs()
    {
        var payload = JsonNode.Parse("""
            { "model": { "titleField": "title" }, "fields": [ { "slug": "title", "type": "text", "title": { "fa": "عنوان", "en": "Title" } } ],
              "access": { "everyone": ["read"], "derivedOff": ["delete"] }, "search": { "fields": ["title"], "project": "title" } }
            """)!.AsObject();
        var head = JsonNode.Parse(DefinitionSections.Head("model", "desk.change", payload)!.PayloadJson)!.AsObject();
        Assert.Equal("read", (string?)head["everyone"]![0]);
        Assert.Equal("delete", (string?)head["derivedOff"]![0]);
        Assert.Equal("title", (string?)head["search"]!["project"]);
    }

    [Fact]
    public void The_catalog_lets_a_model_adopt_the_change_table_with_write()
    {
        var entity = EntityCatalog.Default().Get("MOC")!;
        Assert.Empty(entity.Writable);
        Assert.Equal((null, null, null), (entity.CreatePermission, entity.EditPermission, entity.DeletePermission));   // one writer per table: the model
    }
}
