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

/// <summary>SCRUM-1398: a shipped model with a fixed access (<c>access.fixed</c>) is read as the package gives it, and no stored definition opens it, changes it or takes one of its tables.</summary>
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
    public void A_stored_version_of_a_fixed_model_is_served_as_the_package_gives_it()
    {
        Assert.Equal(["safe.vault"], Package.Keys);
        var opened = new PublishedDefinition("model", "safe.vault", "core", 7, Model("Vaults", """, "read": "Anything.View" """), "stored");
        var served = Package.Over(opened);
        Assert.Equal(Package.PayloadOf("safe.vault"), served.PayloadJson);
        Assert.NotEqual("stored", served.ContentHash);   // what is cached under the stored hash is not used for it
        foreach (var other in new[] { opened with { Key = "safe.open" }, opened with { Kind = "page" } }) Assert.Same(other, Package.Over(other));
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

    private static async Task<DefinitionFieldError?> DraftAsync(string key, string payload)
        => (await new FixedModelCheck(new EntityCatalog(), Package).CheckAsync("core", key, payload)).SingleOrDefault();

    [Fact]
    public async Task A_draft_of_a_fixed_model_that_differs_from_the_package_is_refused_in_both_languages()
    {
        Assert.Null(await DraftAsync("safe.vault", Vault));
        foreach (var changed in new[] { Model("Vaults"), Model("Doors", Fixed), Model("Vaults", Fixed.Replace("SystemAdmin", "Viewer", StringComparison.Ordinal)), Vault.Replace("\"write\": false", "\"write\": true", StringComparison.Ordinal) })
        {
            var refused = await DraftAsync("safe.vault", changed);
            Assert.Equal("fixed-access", refused!.Code);
            Assert.Contains("is fixed", refused.Message, StringComparison.Ordinal);
            Assert.Contains("ثابت است", refused.MessageFa, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("Vaults", "", "/adopt", "owned-table")]
    [InlineData("VAULTS", "", "/adopt", "owned-table")]
    [InlineData("VaultKeys", "", "/adopt", "owned-table")]   // a table the fixed model only owns
    [InlineData("Doors", Fixed, "/fixed", "not-allowed")]     // no model fixes itself
    public async Task Another_model_takes_no_table_of_a_fixed_one_and_no_fixed_access(string table, string more, string pointer, string code)
    {
        var refused = await DraftAsync("shop.order", Model(table, more));
        Assert.Equal((pointer, code), (refused!.Pointer, refused.Code));
        Assert.False(string.IsNullOrEmpty(refused.MessageFa));
        Assert.Null(await DraftAsync("shop.order", Model("Doors")));
    }

    [Theory]
    [InlineData("""{ "parameters": { "recordType": "safe.vault", "permission": "Shop.View" } }""", "/parameters/permission")]
    [InlineData("""{ "parameters": { "recordType": "safe.vault", "openCounts": true } }""", "/parameters/openCounts")]
    [InlineData("""{ "parameters": { "steps": [ { "handler": "record.create", "parameters": { "recordType": "safe.vault", "permission": "Shop.Edit" } } ] } }""", "/parameters/steps/0/parameters/permission")]
    [InlineData("""{ "counts": [ { "name": "n", "recordType": "safe.vault", "allRows": true } ] }""", "/counts/0/allRows")]
    [InlineData("""{ "parameters": { "recordType": "safe.vault" } }""", null)]
    [InlineData("""{ "parameters": { "recordType": "safe.open", "permission": "Shop.View" } }""", null)]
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
        ModelAdoptions.Register(ModelRecords.Parse("safeqa", "vault", payload), new EntityCatalog(), Database);
        var connection = new OneRowConnection();
        await using var services = new ServiceCollection().AddSingleton<IDefinitionStore>(new Store("safeqa.vault", payload)).AddSingleton<RecordTypeRegistry>().AddSingleton<IDefinitionAccess, Everything>()
            .AddScoped(_ => Context(connection)).BuildServiceProvider();
        var scopes = services.GetRequiredService<IServiceScopeFactory>();
        var parameters = more.Append(("recordType", "safeqa.vault")).ToDictionary(p => p.Item1, p => (string?)p.Item2, StringComparer.Ordinal);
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
    }

    [Fact]
    public void Only_an_action_that_passed_the_write_roles_writes_a_fixed_model()
    {
        var type = ModelRecords.Parse("safe", "vault", Vault.Replace("\"write\": false", "\"write\": true", StringComparison.Ordinal));
        Assert.NotNull(RecordWrites.ReadOnly(type));
        Assert.Null(RecordWrites.ReadOnly(type with { Admitted = true }));
    }
}
