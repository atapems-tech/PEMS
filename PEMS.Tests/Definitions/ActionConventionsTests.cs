using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1236: the standard actions of a record type come from the record type and the form that uses them; a stored action of kind convention holds only what differs.</summary>
public sealed class ActionConventionsTests
{
    private sealed class Store(params PublishedDefinition[] items) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(items.FirstOrDefault(i => i.Kind == kind && i.Key == key));
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(items.Where(i => i.Kind == kind).ToList());
    }

    private sealed class Allow : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
    }

    private sealed class Handler(string key) : IActionHandler
    {
        public ActionInvocation? Last;
        public string Key => key;
        public IReadOnlyCollection<string>? AllowedRoles => null;
        public Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct) { Last = invocation; return Task.FromResult(ActionOutcome.Done()); }
    }

    private static PublishedDefinition Def(string kind, string key, string payload, string? title = null) => new(kind, key, "core", 1, payload, key + ":" + payload.GetHashCode(), title);

    private static readonly PublishedDefinition Type = Def("model", "test.conv-item",
        """{"titleField":"name","listPage":"/p/test-conv-items","legacy":{"recordType":"test-conv-item"},"fields":[{"slug":"name","type":"text","title":"Name","required":true},{"slug":"note","type":"text","title":"Note"}],"permissions":{"read":"A","create":"A","edit":"A","delete":"A"}}""",
        """{"en":"Item","fa":"قلم"}""");

    private static readonly PublishedDefinition Form = Def("form", "test-conv-item",
        """{"id":"test-conv-item","fields":[{"name":"name","type":"text"},{"name":"note","type":"text"},{"name":"preview","type":"text"}],"modes":{"create":{"actionKey":"test-conv-item-create"},"edit":{"actionKey":"test-conv-item-edit","fields":{"note":null}}}}""");

    private static readonly PublishedDefinition List = Def("page", "test-conv-items", """{"rowActions":[{"url":"/a/test-conv-item-toggle","method":"post"}]}""");

    [Fact]
    public async Task An_action_of_a_module_that_is_switched_off_is_a_note_and_of_an_unknown_type_a_problem()   // SCRUM-1420
    {
        var store = new Store(Def("action", "off-create", """{"handler":"record.create","parameters":{"recordType":"off-item"}}"""), Def("action", "wrong-create", """{"handler":"record.create","parameters":{"recordType":"wrong-item"}}"""));
        var found = await RecordSchemaApplier.CheckUsagesAsync(store, [], default, () => Task.FromResult<IReadOnlySet<string>>(new HashSet<string> { "off-item" }));
        Assert.Equal(2, found.Count);
        Assert.True(PEMS.Persistence.Initialization.InstallNote.Is(found[0]));
        Assert.False(PEMS.Persistence.Initialization.InstallNote.Is(found[1]));
        Assert.Contains("'wrong-item' does not exist", found[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_used_key_is_derived_from_the_model_and_its_form()
    {
        var conventions = new ActionConventions(new Store(Type, Form, List));

        var create = await conventions.ResolveAsync("test-conv-item-create", null);
        Assert.NotNull(create);
        Assert.Equal("record.create", create!["handler"]!.GetValue<string>());
        Assert.Equal("test.conv-item", create["parameters"]!["recordType"]!.GetValue<string>());
        Assert.Equal(["name", "note"], ((JsonObject)create["parameters"]!["map"]!).Select(p => p.Key));   // the form's fields the record type has; "preview" is not one
        Assert.Equal("Item saved.", create["success"]!["en"]!.GetValue<string>());
        Assert.Equal("قلم ثبت شد.", create["success"]!["fa"]!.GetValue<string>());
        Assert.Equal("/p/test-conv-items", create["redirect"]!.GetValue<string>());

        var edit = await conventions.ResolveAsync("test-conv-item-edit", null);
        Assert.Equal("record.update", edit!["handler"]!.GetValue<string>());
        Assert.Equal(["name"], ((JsonObject)edit["parameters"]!["map"]!).Select(p => p.Key));   // the edit mode has no note
        Assert.Equal("Saved.", edit["success"]!["en"]!.GetValue<string>());

        var toggle = await conventions.ResolveAsync("test-conv-item-toggle", null);
        Assert.Equal("record.toggle", toggle!["handler"]!.GetValue<string>());
        Assert.Null(toggle["parameters"]!["map"]);
    }

    [Fact]
    public async Task The_keys_of_a_record_type_stay_conventional_when_it_becomes_a_model()   // SCRUM-1420
    {
        var model = Def("model", "test.conv-item", """
            { "titleField": "name", "listPage": "/p/test-conv-items", "legacy": { "recordType": "test-conv-item", "columns": { "extraNote": "extra-note" } },
              "fields": [ { "slug": "name", "type": "text", "title": { "en": "Name", "fa": "نام" }, "required": true }, { "slug": "extra-note", "type": "text", "title": { "en": "Note", "fa": "یادداشت" } } ] }
            """, Type.TitleJson);
        var form = Def("form", "test-conv-item", """{"id":"test-conv-item","fields":[{"name":"name","type":"text"},{"name":"extra-note","type":"text"}],"modes":{"create":{"actionKey":"test-conv-item-create"}}}""");
        var conventions = new ActionConventions(new Store(model, form, List));

        var create = await conventions.ResolveAsync("test-conv-item-create", null);
        Assert.Equal(("test.conv-item", "/p/test-conv-items"), ((string?)create!["parameters"]!["recordType"], (string?)create["redirect"]));
        Assert.Equal(["name", "extra-note"], ((JsonObject)create["parameters"]!["map"]!).Select(p => p.Key));
        Assert.Equal("test.conv-item", (string?)(await conventions.ResolveAsync("test-conv-item-toggle", null))!["parameters"]!["recordType"]);
        Assert.Null(await conventions.ResolveAsync("test-conv-item-delete", null));   // no page offers it
    }

    [Fact]
    public async Task A_key_no_screen_uses_or_of_an_unknown_record_type_is_not_derived()
    {
        var conventions = new ActionConventions(new Store(Type, Form, List));
        Assert.Null(await conventions.ResolveAsync("test-conv-item-delete", null));   // no page offers a delete
        Assert.Null(await conventions.ResolveAsync("ghost-thing-create", null));
        Assert.Null(await conventions.ResolveAsync("test-conv-item-approve", null));
    }

    [Fact]
    public async Task An_override_keeps_only_what_differs_and_a_full_action_wins()
    {
        var conventions = new ActionConventions(new Store(Type, Form, List));
        var stored = JsonNode.Parse("""{"kind":"convention","parameters":{"deny":[{"when":"row.locked","message":{"en":"Locked.","fa":"قفل است."}}]},"redirectBack":true}""") as JsonObject;
        var merged = await conventions.ResolveAsync("test-conv-item-edit", stored);
        Assert.Equal("record.update", merged!["handler"]!.GetValue<string>());
        Assert.NotNull(merged["parameters"]!["map"]);
        Assert.NotNull(merged["parameters"]!["deny"]);
        Assert.True(merged["redirectBack"]!.GetValue<bool>());
        Assert.Equal("handler", merged["kind"]!.GetValue<string>());

        var full = JsonNode.Parse("""{"kind":"handler","handler":"operation.invoke","parameters":{"model":"X","action":"Y"}}""") as JsonObject;
        Assert.Same(full, await conventions.ResolveAsync("test-conv-item-edit", full));
    }

    [Fact]
    public async Task The_executor_runs_the_derived_action_and_gives_its_parameters_to_the_edit_form()
    {
        var store = new Store(Type, Form, List);
        var handler = new Handler("record.create");
        var executor = new ActionExecutor(store, new Allow(), [handler, new Handler("record.update"), new Handler("record.toggle"), new Handler("record.delete")]);
        var result = await executor.RunAsync("test-conv-item-create", new ActionInvocation(new Dictionary<string, string?> { ["name"] = "a" }, "fa", ["A"], "u"));
        Assert.Equal(ActionStatus.Ok, result.Status);
        Assert.Equal("test.conv-item", handler.Last!.Parameters!["recordType"]!.GetValue<string>());
        Assert.Equal("/p/test-conv-items", result.Redirect);
        Assert.Equal("test.conv-item", (await executor.ParametersAsync("test-conv-item-edit"))!["recordType"]!.GetValue<string>());
        Assert.Equal(ActionStatus.NotFound, (await executor.RunAsync("test-conv-item-delete", new ActionInvocation(new Dictionary<string, string?>(), "fa", ["A"], "u"))).Status);
    }

    [Fact]
    public void An_override_names_no_handler_and_no_record_type_and_is_retired_only_when_the_convention_says_the_same()
    {
        var kind = new ActionDefinitionKind([new Handler("record.create")]);
        var limits = new DefinitionLimits();
        Assert.Empty(kind.Validate("""{"kind":"convention","redirectBack":true}""", limits));
        Assert.Contains("unknown-property", kind.Validate("""{"kind":"convention","handler":"record.create"}""", limits).Select(e => e.Code));
        Assert.Contains("unknown-property", kind.Validate("""{"kind":"convention","parameters":{"recordType":"x"}}""", limits).Select(e => e.Code));

        Assert.True(kind.SupersededByConvention("test-conv-item-toggle", """{"kind":"handler","handler":"record.toggle","parameters":{"recordType":"test-conv-item"}}"""));
        Assert.True(kind.SupersededByConvention("test-conv-item-create", """{"kind":"handler","handler":"action.steps","parameters":{"steps":[{"handler":"record.create","parameters":{"recordType":"test-conv-item"}}]}}"""));
        Assert.False(kind.SupersededByConvention("test-conv-item-create", """{"kind":"handler","handler":"operation.invoke","parameters":{"model":"X","action":"Create"}}"""));
        Assert.False(kind.SupersededByConvention("test-conv-item-toggle", """{"kind":"handler","handler":"record.toggle","parameters":{"recordType":"other-type"}}"""));
        Assert.False(kind.SupersededByConvention("test-conv-item-approve", """{"kind":"handler","handler":"record.update","parameters":{"recordType":"test-conv-item"}}"""));
    }
}
