using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1225: one form with a create and an edit mode; old -create / -edit keys open the merged form in their mode.</summary>
public sealed class FormModesTests
{
    private const string Merged = """
        {"id":"asset","columns":2,"title":{"en":"Asset","fa":"دارایی"},"submitLabel":{"en":"Save","fa":"ذخیره"},
         "fields":[{"name":"equipmentId","kind":"select","required":true},{"name":"assetNumber","kind":"text"}],
         "modes":{"create":{"title":{"en":"New asset","fa":"دارایی جدید"},"actionKey":"asset-create","submitLabel":{"en":"Create","fa":"ایجاد"}},
                  "edit":{"title":{"en":"Edit asset","fa":"ویرایش دارایی"},"actionKey":"asset-edit","fields":{"equipmentId":null,"assetNumber":{"readOnly":true}}}}}
        """;

    [Fact]
    public void The_mode_is_explicit_else_edit_with_an_id_else_create()
    {
        Assert.Equal("create", FormModes.ModeOf(null));
        Assert.Equal("edit", FormModes.ModeOf(new Dictionary<string, string> { ["id"] = "5" }));
        Assert.Equal("create", FormModes.ModeOf(new Dictionary<string, string> { ["id"] = "5", ["formMode"] = "create" }));
        Assert.Equal("edit", FormModes.ModeOf(null, "edit"));
    }

    [Fact]
    public void A_mode_patches_the_form_and_its_fields_and_leaves_the_payload_alone()
    {
        var payload = JsonNode.Parse(Merged)!;
        var edit = FormModes.Apply(payload, "edit").AsObject();
        Assert.False(edit.ContainsKey("modes"));
        Assert.Equal("asset-edit", (string?)edit["actionKey"]);
        Assert.Equal("Save", (string?)edit["submitLabel"]!["en"]);
        var fields = edit["fields"]!.AsArray();
        Assert.Single(fields);
        Assert.True((bool)fields[0]!["readOnly"]!);

        var create = FormModes.Apply(payload, "create").AsObject();
        Assert.Equal(2, create["fields"]!.AsArray().Count);
        Assert.Equal("Create", (string?)create["submitLabel"]!["en"]);
        Assert.True(FormModes.HasModes(payload));   // unchanged
    }

    [Fact]
    public void A_form_without_modes_is_returned_as_it_is()
    {
        var plain = JsonNode.Parse("""{"id":"x","fields":[]}""")!;
        Assert.Same(plain, FormModes.Apply(plain, "edit"));
    }

    [Fact]
    public void The_shape_of_the_modes_is_checked()
    {
        var bad = JsonNode.Parse("""{"fields":[{"name":"a"}],"modes":{"view":{},"edit":{"permission":"X.Y","fields":{"b":null,"a":{"name":"c"}}}}}""");
        var errors = FormModes.CheckShape(bad).Select(e => e.Pointer).ToList();
        Assert.Contains("/modes/view", errors);
        Assert.Contains("/modes/edit/permission", errors);
        Assert.Contains("/modes/edit/fields/b", errors);
        Assert.Contains("/modes/edit/fields/a/name", errors);
        Assert.Empty(FormModes.CheckShape(JsonNode.Parse(Merged)));
    }

    [Theory]
    [InlineData("asset-edit", "asset", "edit")]
    [InlineData("corp-strategy-action-create", "corp-strategy-action", "create")]
    public void An_old_key_names_the_merged_form_and_its_mode(string key, string merged, string mode)
    {
        Assert.True(FormModes.TryModeKey(key, out var k, out var m));
        Assert.Equal((merged, mode), (k, m));
        Assert.False(FormModes.TryModeKey("asset-details", out _, out _));
    }

    private sealed class Store(params PublishedDefinition[] all) : IDefinitionStore
    {
        public string Name => "test";
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(all.FirstOrDefault(d => d.Kind == kind && d.Key == key));
    }

    private sealed class AllowAll : IDefinitionAccess
    {
        public string? AskedKey;
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> CanOpenAsync(string kind, string key, string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) { AskedKey = key; return Task.FromResult(true); }
    }

    [Fact]
    public async Task An_old_edit_key_opens_the_merged_form_in_edit_mode()
    {
        var access = new AllowAll();
        var pipeline = new DefinitionPipeline(new Store(new PublishedDefinition("form", "asset", "core", 1, Merged, "h")), access, []);
        var result = await pipeline.RunAsync(new PipelineRequest("form", "asset-edit", "core", "en", ["Admin"]));
        Assert.Equal(PipelineStatus.Ok, result.Status);
        Assert.Equal("asset-edit", (string?)result.Resolved!.Payload["actionKey"]);
        Assert.Equal("edit", result.Resolved.Hydrated[FormModes.Property]);
        Assert.Equal("asset", access.AskedKey);

        var create = await pipeline.RunAsync(new PipelineRequest("form", "asset", "core", "en", ["Admin"]));
        Assert.Equal("asset-create", (string?)create.Resolved!.Payload["actionKey"]);
        var missing = await pipeline.RunAsync(new PipelineRequest("form", "other-edit", "core", "en", ["Admin"]));
        Assert.Equal(PipelineStatus.NotFound, missing.Status);
    }

    /// <summary>Keeps the keys the pipeline asked the grants of.</summary>
    private sealed class AskedKeys : IDefinitionAccess
    {
        public IReadOnlyList<string> Keys = [];
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> CanOpenAsync(string kind, IReadOnlyList<string> keys, string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) { Keys = keys; return Task.FromResult(true); }
    }

    [Fact]
    public async Task A_mode_also_answers_to_the_grants_of_its_old_key()   // SCRUM-1226
    {
        var access = new AskedKeys();
        var merged = new PublishedDefinition("form", "asset", "core", 1, Merged, "h");
        var pipeline = new DefinitionPipeline(new Store(merged), access, []);
        await pipeline.RunAsync(new PipelineRequest("form", "asset-edit", "core", "en", ["Admin"]));
        Assert.Equal(new[] { "asset", "asset-edit" }, access.Keys);
        await pipeline.RunAsync(new PipelineRequest("form", "asset", "core", "en", ["Admin"]));
        Assert.Equal(new[] { "asset", "asset-create" }, access.Keys);

        var other = new PublishedDefinition("form", "asset-create", "core", 1, "{}", "h");   // a form of its own under the old key keeps its own grants
        await new DefinitionPipeline(new Store(merged, other), access, []).RunAsync(new PipelineRequest("form", "asset", "core", "en", ["Admin"]));
        Assert.Equal(new[] { "asset" }, access.Keys);
    }

    [Fact]
    public async Task A_mode_set_to_false_is_not_offered_and_its_address_is_not_found()   // SCRUM-1270
    {
        const string editOnly = """
            {"id":"asset","title":{"en":"Asset","fa":"دارایی"},"actionKey":"asset-save","fields":[{"name":"assetNumber","kind":"text"}],"modes":{"create":false}}
            """;
        var payload = JsonNode.Parse(editOnly)!;
        Assert.False(FormModes.Offers(payload, FormModes.Create));
        Assert.True(FormModes.Offers(payload, FormModes.Edit));
        Assert.Equal(new[] { "edit" }, FormModes.Offered(payload));
        Assert.True(FormModes.Offers(JsonNode.Parse("""{"fields":[]}"""), FormModes.Create));   // a form without modes offers both
        Assert.Empty(FormModes.CheckShape(payload));
        Assert.Contains(FormModes.CheckShape(JsonNode.Parse("""{"fields":[],"modes":{"create":false,"edit":false}}""")), e => e.Pointer == "/modes");
        Assert.Contains(FormModes.CheckShape(JsonNode.Parse("""{"fields":[],"modes":{"create":true}}""")), e => e.Pointer == "/modes/create");

        var pipeline = new DefinitionPipeline(new Store(new PublishedDefinition("form", "asset", "core", 1, editOnly, "h")), new AllowAll(), []);
        Assert.Equal(PipelineStatus.NotFound, (await pipeline.RunAsync(new PipelineRequest("form", "asset", "core", "en", ["Admin"]))).Status);   // the new address
        var edit = await pipeline.RunAsync(new PipelineRequest("form", "asset", "core", "en", ["Admin"], Parameters: new Dictionary<string, string> { ["id"] = "5" }));
        Assert.Equal(PipelineStatus.Ok, edit.Status);
        Assert.Equal("asset-save", (string?)edit.Resolved!.Payload["actionKey"]);
    }
}
