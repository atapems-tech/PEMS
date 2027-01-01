using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1398: a shipped model with a fixed access (<c>access.fixed</c>) keeps its access and its table as the package gives them, whatever is stored, and no other definition opens it or takes one of its tables. SCRUM-1455: everything else of it is edited and served.</summary>
public sealed class FixedAccessTests
{
    private static PEMSDbContext Context(OneRowConnection connection) => new(new DbContextOptionsBuilder<PEMSDbContext>().UseSqlServer(connection).Options);
    private static readonly IModel Database = Context(new OneRowConnection()).Model;

    /// <summary>A model over <paramref name="table"/>; <paramref name="more"/> is what stands beside its fields.</summary>
    private static string Model(string table, string more = "") => $$"""
        { "adopt": { "table": { "name": "{{table}}", "key": "Id" }, "write": false, "columns": { "name": "Name" }, "system": { "is-active": "IsActive", "created-at": "CreatedDate" } },
          "titleField": "name", "fields": [ { "slug": "name", "type": "text", "maxLength": 200, "title": { "fa": "نام", "en": "Name" } } ]{{more}} }
        """;

    private const string Fixed = """, "fixed": { "read": ["SystemAdmin"], "owns": ["VaultKeys"] }""";
    private static readonly string Vault = Model("Vaults", Fixed);
    private static readonly FixedModels Package = new([KeyValuePair.Create("safe.vault", (JsonObject)JsonNode.Parse(Vault)!), KeyValuePair.Create("safe.open", (JsonObject)JsonNode.Parse(Model("Doors"))!)]);

    // ---------------------------------------------------------------- the package decides, not the store

    [Fact]
    public void A_stored_version_of_a_fixed_model_is_served_with_the_access_and_the_table_of_the_package()
    {
        Assert.Equal(["safe.vault"], Package.Keys);
        var opened = new PublishedDefinition("model", "safe.vault", "core", 7, Model("Doors", """, "everyone": ["read"], "grants": [{ "roles": ["Viewer"] }], "search": { "fields": ["name"] }, "reminders": [] """), "stored");
        var served = Package.Over(opened);
        Assert.True(JsonNode.DeepEquals(Package.Of("safe.vault"), JsonNode.Parse(served.PayloadJson)), served.PayloadJson);
        Assert.NotEqual("stored", served.ContentHash);   // what is cached under the stored hash is not used for it
        foreach (var other in new[] { opened with { Key = "safe.open" }, opened with { Kind = "page" } }) Assert.Same(other, Package.Over(other));
    }

    [Fact]
    public void A_table_of_the_definitions_themselves_keeps_its_columns_and_takes_a_new_field()
    {
        var shipped = Assert.Single(AdminModule.ShippedModels(), m => m.Key == "admin.change-set");
        var edited = (JsonObject)JsonNode.Parse(shipped.PayloadJson)!;
        edited["fields"]!.AsArray().RemoveAt(0);
        edited["fields"]!.AsArray().Add(JsonNode.Parse("""{ "slug": "note", "type": "text", "maxLength": 50, "title": { "fa": "یادداشت", "en": "Note" } }"""));
        var served = ModelTable.From(FixedModels.Shipped.Over(shipped with { PayloadJson = edited.ToJsonString() }))!.Fields.Select(f => f.Slug).ToList();
        Assert.Empty(ModelTable.From(shipped)!.Fields.Select(f => f.Slug).Append("note").Except(served));
    }

    /// <summary>What an administrator may do with it: other texts, a new field, a unique rule.</summary>
    private static JsonObject Edited()
    {
        var model = (JsonObject)JsonNode.Parse(Vault)!;
        model["fields"]![0]!["title"]!["en"] = "Label";
        model["fields"]!.AsArray().Add(JsonNode.Parse("""{ "slug": "note", "type": "text", "maxLength": 50, "title": { "fa": "یادداشت", "en": "Note" } }"""));
        model["unique"] = JsonNode.Parse("""[{ "fields": ["name"] }]""");
        return model;
    }

    [Fact]
    public async Task Everything_else_of_a_fixed_model_is_edited_and_served_as_it_was_published()
    {
        var edited = Edited().ToJsonString();
        Assert.Empty(await DraftAsync("safe.vault", edited));
        var stored = new PublishedDefinition("model", "safe.vault", "core", 8, edited, "stored");
        Assert.Same(stored, Package.Over(stored));

        // a row that was written past the check keeps the edit and loses only what is read-only
        var opened = Edited();
        opened["fixed"] = JsonNode.Parse("""{ "read": ["Viewer"] }""");
        opened["fields"]![0]!["type"] = "number";
        Assert.True(JsonNode.DeepEquals(Edited(), JsonNode.Parse(Package.Over(stored with { PayloadJson = opened.ToJsonString() }).PayloadJson)));
        opened["fields"]!.AsArray().RemoveAt(0);   // a field of the platform that is gone comes back
        Assert.Contains("\"name\"", Package.Over(stored with { PayloadJson = opened.ToJsonString() }).PayloadJson, StringComparison.Ordinal);
    }

    [Fact]
    public void A_model_with_a_fixed_access_takes_its_roles_from_it_and_a_side_without_roles_is_closed()
    {
        var type = ModelRecords.Parse("safe", "vault", Vault);
        Assert.True(type.Fixed);
        Assert.Equal(["SystemAdmin"], type.ReadRoles!);
        Assert.Empty(type.WriteRoles!);
        Assert.False(ModelRecords.Parse("safe", "open", Model("Doors")).Fixed);
    }

    // ---------------------------------------------------------------- a draft

    private static Task<IReadOnlyList<DefinitionFieldError>> DraftAsync(string key, string payload) => new FixedModelCheck(Package).CheckAsync("core", key, payload);

    [Theory]
    [InlineData("\"fixed\": {", "\"other\": {", "/fixed")]
    [InlineData("SystemAdmin", "Viewer", "/fixed")]
    [InlineData("\"Vaults\"", "\"Doors\"", "/adopt")]
    [InlineData("\"write\": false", "\"write\": true", "/adopt")]
    [InlineData("\"titleField\"", "\"grants\": [], \"titleField\"", "/grants")]
    [InlineData("\"titleField\"", "\"search\": { \"typed\": { \"pick\": true } }, \"titleField\"", "/search")]
    [InlineData("\"titleField\"", "\"index\": {}, \"titleField\"", "/index")]
    [InlineData("\"titleField\"", "\"reminders\": [], \"titleField\"", "/reminders")]
    [InlineData("\"type\": \"text\"", "\"type\": \"number\"", "/fields/0/type")]
    public async Task A_draft_that_changes_a_read_only_part_of_a_fixed_model_is_refused_with_the_reason_in_both_languages(string from, string to, string pointer)
    {
        Assert.Empty(await DraftAsync("safe.vault", Vault));
        var refused = Assert.Single(await DraftAsync("safe.vault", Vault.Replace(from, to, StringComparison.Ordinal)));
        Assert.Equal((pointer, "read-only"), (refused.Pointer, refused.Code));
        Assert.Contains("cannot be changed: ", refused.Message, StringComparison.Ordinal);
        Assert.Contains("تغییر نمی‌کند: ", refused.MessageFa, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("model", "/model/slug", "\"other\"")]
    [InlineData("model", "/storage/adopt/table/name", "\"Doors\"")]
    [InlineData("model", "/storage/adopt/system", "{}")]
    [InlineData("flow", "/flow/model", "\"safe.other\"")]
    [InlineData("screen", "/screen/module", "\"other\"")]
    [InlineData("module", "/module/slug", "\"other\"")]
    [InlineData("module", "/permissions/safe-entities/payload/entities/Vault", null)]
    [InlineData("model", "/model/titleField", null)]
    [InlineData("model", "/storage/adopt/columns/note", null)]
    [InlineData("module", "/permissions/safe-entities/title", null)]
    public void A_published_definition_keeps_the_basics_the_engines_find_it_by(string kind, string at, string? refusedValue)
    {
        var published = (JsonObject)JsonNode.Parse(kind switch
        {
            "model" => """{ "model": { "module": "safe", "slug": "vault", "titleField": "name" }, "storage": { "adopt": { "table": { "name": "Vaults", "key": "Id" }, "columns": {}, "system": { "is-active": null } } } }""",
            "flow" => """{ "flow": { "slug": "approval", "model": "safe.vault" } }""",
            "screen" => """{ "screen": { "module": "safe", "slug": "vaults" } }""",
            _ => """{ "module": { "slug": "safe" }, "permissions": { "safe-entities": { "title": "a", "payload": { "module": "safe", "entities": { "Vault": { "read": "x" } } } } } }""",
        })!;
        Assert.Empty(ReadOnlyParts.Changed(kind, published.ToJsonString(), published.ToJsonString()));
        var draft = (JsonObject)published.DeepClone();
        ((JsonObject)JsonPointer.Resolve(draft, JsonPointer.Parent(at))!)[JsonPointer.Segments(at)[^1]] = JsonNode.Parse(refusedValue ?? "\"other\"");
        var found = ReadOnlyParts.Changed(kind, published.ToJsonString(), draft.ToJsonString()).ToList();
        if (refusedValue is null) { Assert.Empty(found); return; }
        Assert.StartsWith(Assert.Single(found).Pointer, at, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_read_only_part_is_a_place_of_the_catalog_and_says_why()
    {
        Assert.True(ReadOnlyParts.All.Count > 20);
        Assert.All(ReadOnlyParts.All, part =>
        {
            Assert.Contains(part.At.Split('/')[1], DefinitionSections.Sections[part.Kind]);
            Assert.False(string.IsNullOrWhiteSpace(part.En) || string.IsNullOrWhiteSpace(part.Fa), part.At);
        });
    }

    [Theory]
    [InlineData("Vaults", "", "/adopt", "owned-table")]
    [InlineData("VAULTS", "", "/adopt", "owned-table")]
    [InlineData("VaultKeys", "", "/adopt", "owned-table")]   // a table the fixed model only owns
    [InlineData("Doors", Fixed, "/fixed", "not-allowed")]     // no model fixes itself
    public async Task Another_model_takes_no_table_of_a_fixed_one_and_no_fixed_access(string table, string more, string pointer, string code)
    {
        var refused = Assert.Single(await DraftAsync("shop.order", Model(table, more)));
        Assert.Equal((pointer, code), (refused.Pointer, refused.Code));
        Assert.False(string.IsNullOrEmpty(refused.MessageFa));
        Assert.Empty(await DraftAsync("shop.order", Model("Doors")));
    }

    [Theory]
    [InlineData("""{ "parameters": { "model": "safe.vault", "permission": "Shop.View" } }""", "/parameters/permission")]
    [InlineData("""{ "parameters": { "model": "safe.vault", "openCounts": true } }""", "/parameters/openCounts")]
    [InlineData("""{ "parameters": { "steps": [ { "handler": "record.create", "parameters": { "model": "safe.vault", "permission": "Shop.Edit" } } ] } }""", "/parameters/steps/0/parameters/permission")]
    [InlineData("""{ "counts": [ { "name": "n", "model": "safe.vault", "allRows": true } ] }""", "/counts/0/allRows")]
    [InlineData("""{ "parameters": { "model": "safe.vault" } }""", null)]
    [InlineData("""{ "parameters": { "model": "safe.open", "permission": "Shop.View" } }""", null)]
    public async Task A_part_of_another_definition_names_no_right_of_its_own_for_a_fixed_model(string payload, string? pointer)
    {
        var errors = await new FixedPartCheck("action", Package).CheckAsync("core", "x", payload);
        string[] expected = pointer is null ? [] : [pointer];
        Assert.Equal(expected, errors.Select(e => e.Pointer));
        Assert.All(errors, e => Assert.False(string.IsNullOrEmpty(e.MessageFa)));
    }

    [Theory]
    [InlineData("""{ "fixed": { "read": ["SystemAdmin"], "write": ["SystemAdmin"] }, "adopt": { "table": { "name": "Vaults", "key": "Id" } } }""", true)]
    [InlineData("""{ "fixed": { "write": ["SystemAdmin"] }, "adopt": { "table": { "name": "Vaults", "key": "Id" } } }""", false)]
    [InlineData("""{ "fixed": { "read": [] }, "adopt": { "table": { "name": "Vaults", "key": "Id" } } }""", false)]
    [InlineData("""{ "fixed": { "read": ["SystemAdmin"], "permission": "A.B" }, "adopt": { "table": { "name": "Vaults", "key": "Id" } } }""", false)]
    [InlineData("""{ "fixed": true, "adopt": { "table": { "name": "Vaults", "key": "Id" } } }""", false)]
    [InlineData("""{ "fixed": { "read": ["SystemAdmin"] }, "adopt": { "entity": "Vault" } }""", false)]
    public void The_section_names_its_readers_and_its_table(string payload, bool valid)
    {
        var errors = new List<DefinitionFieldError>();
        FixedAccess.Validate((JsonObject)JsonNode.Parse(payload)!, errors);
        Assert.Equal(valid, errors.Count == 0);
    }

    // ---------------------------------------------------------------- run time

    private sealed class Store(string key, string payload) : IDefinitionStore
    {
        private readonly PublishedDefinition _model = new("model", key, "core", 1, payload, "h");
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string asked, string appKey = "core", CancellationToken ct = default) => Task.FromResult(kind == "model" && asked == key ? _model : null);
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(kind == "model" ? [_model] : []);
    }

    private sealed class Everything : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
    }

    /// <summary>Whether a reader of this role, who holds every permission, gets the rows; a refused one asked the database nothing.</summary>
    private static async Task<bool> ReadsAsync(string payload, string role, string source, params (string Key, string Value)[] more)
    {
        ModelAdoptions.Register(ModelRecords.Parse("safeqa", "vault", payload), Database);
        var connection = new OneRowConnection();
        await using var services = new ServiceCollection().AddSingleton<IDefinitionStore>(new Store("safeqa.vault", payload)).AddSingleton<RecordModelRegistry>().AddSingleton<IDefinitionAccess, Everything>()
            .AddScoped(_ => Context(connection)).BuildServiceProvider();
        var scopes = services.GetRequiredService<IServiceScopeFactory>();
        var parameters = more.Append(("model", "safeqa.vault")).ToDictionary(p => p.Item1, p => (string?)p.Item2, StringComparer.Ordinal);
        IGridDataProvider provider = source == "list" ? new RecordGridProvider(scopes) : new RecordAggregateProvider(scopes);
        try { await provider.QueryAsync(new GridDataRequest(new GridRequest(1, 20, [], [], null), "en", [role], "sara", parameters), default); }
        catch (UnauthorizedAccessException) { Assert.Empty(connection.Asked); return false; }
        Assert.NotEmpty(connection.Asked);
        return true;
    }

    private const string Count = """[{ "name": "n", "fn": "count" }]""";

    [Fact]
    public async Task A_named_permission_or_open_counts_open_nothing_of_a_fixed_model()
    {
        (string, string) fields = ("fields", """["name"]"""), permission = ("permission", "Shop.View"), open = ("openCounts", "true"), measures = ("measures", Count);
        var secured = Model("Vaults", """, "fixed": { "read": ["SystemAdmin"] }""");
        Assert.True(await ReadsAsync(secured, "SystemAdmin", "list", fields));
        Assert.False(await ReadsAsync(secured, "Viewer", "list", fields));
        Assert.False(await ReadsAsync(secured, "Viewer", "list", fields, permission));
        Assert.False(await ReadsAsync(secured, "Viewer", "total", measures, permission));
        Assert.True(await ReadsAsync(Model("Vaults"), "Viewer", "total", measures, open));   // the same count of a model without it
        Assert.False(await ReadsAsync(secured, "Viewer", "total", measures, open));
    }

    [Fact]
    public async Task A_grant_of_fields_opens_a_count_only_to_a_holder()
    {
        (string, string) byGrant = ("byGrant", "true"), measures = ("measures", Count);
        static string Granted(string to) => Model("Vaults", $$""", "fixed": { "read": ["SystemAdmin"] }, "grants": [{ "roles": ["{{to}}"], "fields": ["id"] }]""");
        Assert.True(await ReadsAsync(Granted("Viewer"), "Viewer", "total", measures, byGrant));
        Assert.False(await ReadsAsync(Granted("Planner"), "Viewer", "total", measures, byGrant));   // a count reads no field: without a grant it is refused all the same
        Assert.False(await ReadsAsync(Granted("Viewer"), "Viewer", "list", ("fields", """["name"]"""), byGrant));
        // a joined list hands its own right on: the grant is still asked, and the right too
        Assert.True(await ReadsAsync(Granted("Viewer"), "Viewer", "total", measures, byGrant, ("permission", "Shop.View")));
        Assert.False(await ReadsAsync(Granted("Planner"), "Viewer", "total", measures, byGrant, ("permission", "Shop.View")));
    }

    [Fact]
    public void Only_an_action_that_passed_the_write_roles_writes_a_fixed_model()
    {
        var type = ModelRecords.Parse("safe", "vault", Vault.Replace("\"write\": false", "\"write\": true", StringComparison.Ordinal));
        Assert.NotNull(RecordWrites.ReadOnly(type));
        Assert.Null(RecordWrites.ReadOnly(type with { Admitted = true }));
    }
}
