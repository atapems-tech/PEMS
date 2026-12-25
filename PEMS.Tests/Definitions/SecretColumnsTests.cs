using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1398: no definition reads or writes a column marked as a secret, whatever it says and whichever way it asks.</summary>
public sealed class SecretColumnsTests
{
    private static PEMSDbContext Context(OneRowConnection? connection = null) => new(new DbContextOptionsBuilder<PEMSDbContext>().UseSqlServer(connection ?? new OneRowConnection()).Options);
    private static readonly IModel Database = Context().Model;

    // ---------------------------------------------------------------- the marks

    [Theory]
    [InlineData("AspNetUsers", "PasswordHash")]
    [InlineData("AspNetUsers", "SecurityStamp")]
    [InlineData("AspNetUserTokens", "Value")]
    [InlineData("AspNetUserLogins", "ProviderKey")]
    [InlineData("Users", "PasswordHash")]
    [InlineData("PasswordHistory", "PasswordHash")]
    public void The_secrets_of_an_account_are_marked_and_found_in_any_case(string table, string column)
    {
        Assert.True(SecretColumns.Contains(Database, "dbo", table, column));
        Assert.True(SecretColumns.Contains(Database, "DBO", table.ToUpperInvariant(), column.ToLowerInvariant()));
        Assert.False(SecretColumns.Contains(Database, "dbo", table, "UserName"));
    }

    // a hash of a file or a definition, a time and a flag are no secrets
    private static readonly HashSet<string> Open = new(StringComparer.Ordinal)
    {
        "ConcurrencyStamp", "Timestamp", "MustChangePassword", "TemporaryPasswordExpiresAt", "PackageHash", "ContentHash", "FileHash", "SnapshotFileHash", "DataHash", "PrevHash", "EntryHash", "ShippedHash",
    };

    [Fact]
    public void A_property_that_sounds_like_a_secret_is_marked_or_named_here_as_open()
    {
        var secret = new Regex("password|secret|token|salt|credential|stamp|hash|publickey|privatekey|apikey", RegexOptions.IgnoreCase);
        var unmarked = Database.GetEntityTypes().SelectMany(t => t.GetProperties()).Where(p => !p.IsKey() && !p.IsForeignKey() && secret.IsMatch(p.Name) && !Open.Contains(p.Name) && !p.IsSecret());
        Assert.Empty(unmarked.Select(p => $"{p.DeclaringType.ClrType.Name}.{p.Name}"));
    }

    // ---------------------------------------------------------------- a model cannot adopt one

    /// <summary>A model over the users with <paramref name="column"/> as its field "note".</summary>
    private static string Model(string column, string key = "Id", string createdAt = "CreatedDate", string table = "AspNetUsers") => $$"""
        { "adopt": { "table": { "name": "{{table}}", "key": "{{key}}" }, "write": false, "columns": { "name": "FullName", "note": {{column}} },
                     "system": { "is-active": "IsActive", "created-at": "{{createdAt}}" } },
          "titleField": "name", "search": { "fields": ["note"], "url": "/p/x?id={id}" },
          "fields": [ { "slug": "name", "type": "text", "maxLength": 200, "title": { "fa": "نام", "en": "Name" } },
                      { "slug": "note", "type": "text", "maxLength": 200, "title": { "fa": "یادداشت", "en": "Note" } } ] }
        """;

    public static TheoryData<string> Ways => new()
    {
        Model("\"PasswordHash\""),
        Model("\"passwordhash\""),
        Model("\"UserName\"", key: "SecurityStamp"),
        Model("\"UserName\"", createdAt: "PasswordHash"),
        Model("\"PasswordHash\"", table: "ASPNETUSERS"),
        Model("""{ "column": "PasswordHash", "values": { "a": "b" } }"""),
        Model("""{ "id": "EmployeeId", "type": "PasswordHash", "types": { "x": "y" } }"""),
        Model("""{ "child": "Token", "table": "AspNetUserTokens", "key": "UserId", "column": "Value" }"""),
        Model("""{ "child": "Token", "table": "AspNetUserTokens", "key": "UserId", "column": "Name", "where": { "Value": "x" } }"""),
        Model("""{ "child": "PasswordHistoryEntry", "key": "UserId", "column": "PasswordHash" }"""),
        Model("""{ "links": "Token", "table": "AspNetUserTokens", "key": "UserId", "value": "UserId", "text": "Value" }"""),
        Model("""{ "links": "Token", "table": "AspNetUserTokens", "key": "UserId", "value": "UserId", "order": "Value" }"""),
        Model("\"PasswordHash\"", table: "Employees").Replace("\"key\": \"Id\"", "\"key\": \"Id\", \"base\": { \"name\": \"AspNetUsers\", \"key\": \"Id\", \"columns\": [\"PasswordHash\"] }", StringComparison.Ordinal),
    };

    [Theory]
    [MemberData(nameof(Ways))]
    public void A_secret_column_is_refused_when_the_definition_is_checked_and_when_its_table_is_registered(string payload)
    {
        var errors = new List<DefinitionFieldError>();
        AdoptedSecrets.Check(JsonNode.Parse(payload)!["adopt"], new EntityCatalog(), Database, errors);
        var error = Assert.Single(errors);
        Assert.Equal(("/adopt", "secret-column"), (error.Pointer, error.Code));
        Assert.Contains("cannot adopt a secret column", error.Message, StringComparison.Ordinal);
        Assert.Contains("ستونِ محرمانه", error.MessageFa, StringComparison.Ordinal);

        var type = ModelRecords.Parse("secretqa", "refused", payload);
        Assert.Contains("a secret column is never adopted", Assert.Single(ModelAdoptions.Register(type, new EntityCatalog(), Database)), StringComparison.Ordinal);
        Assert.Null(ModelAdoptions.TableOf(type.Key));
    }

    [Fact]
    public void An_entity_of_the_catalog_and_every_shipped_model_adopt_no_secret()
    {
        var byEntity = JsonNode.Parse("""{ "entity": "ApplicationUser", "columns": { "note": "SecurityStamp" }, "system": {} }""");
        Assert.Equal(["ApplicationUser.SecurityStamp"], AdoptedSecrets.Of(ModelAdoption.Parse(byEntity)!, EntityCatalog.Default(), Database));
        var shipped = ShippedDefinitions.All("model").Select(m => ModelAdoption.Parse(m.Payload["adopt"])).OfType<ModelAdoption>().ToList();
        Assert.True(shipped.Count > 200);
        Assert.Empty(shipped.SelectMany(a => AdoptedSecrets.Of(a, EntityCatalog.Default(), Database)));
    }

    // ---------------------------------------------------------------- nor is one read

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

    /// <summary>The queries the database gets for one way of reading the field "note" of a stored model that adopts <paramref name="column"/>.</summary>
    private static async Task<string> AskedAsync(string way, string name, string column)
    {
        var (key, payload) = ("secretqa." + name, Model($"\"{column}\""));
        ModelAdoptions.Register(ModelRecords.Parse("secretqa", name, payload), new EntityCatalog(), Database);
        var connection = new OneRowConnection();
        await using var services = new ServiceCollection().AddSingleton<IDefinitionStore>(new Store(key, payload)).AddSingleton<RecordTypeRegistry>().AddSingleton<IDefinitionAccess, Everything>()
            .AddScoped(_ => Context(connection)).BuildServiceProvider();
        var scopes = services.GetRequiredService<IServiceScopeFactory>();
        using var scope = services.CreateScope();
        Dictionary<string, string?> With(params (string Key, string Value)[] more) => more.Append(("recordType", key)).ToDictionary(p => p.Key, p => (string?)p.Value, StringComparer.Ordinal);
        GridDataRequest Rows(Dictionary<string, string?> parameters, int size = 20, string? search = null) => new(new GridRequest(1, size, [], [], search), "en", ["Reader"], "sara", parameters);
        try
        {
            await (way switch
            {
                "list" => new RecordGridProvider(scopes).QueryAsync(Rows(With(("fields", """["note"]"""))), default),
                "list search" => new RecordGridProvider(scopes).QueryAsync(Rows(With(("fields", """["name","note"]"""), ("search", """["note"]""")), search: "abc"), default),
                "export" => new RecordGridProvider(scopes).QueryAsync(Rows(With(("fields", """["name","note"]""")), size: 5000), default),   // a file is the list with every row
                "lookup" => new RecordOptionsProvider(scopes).LoadAsync(new DataSourceRequest("en", ["Reader"], "sara", With(("value", "id"), ("label", "note"))), default),
                "aggregate" => new RecordAggregateProvider(scopes).QueryAsync(Rows(With(("groupBy", "note"), ("measures", """[{ "name": "n", "fn": "count" }]"""))), default),
                "search" => (Task)new RecordSearchProvider(scope.ServiceProvider, new FakeCurrentUserContext { UserId = 1, Roles = ["Reader"] }).SearchAsync("abc", 1, 20, null),
                _ => throw new ArgumentOutOfRangeException(nameof(way)),
            });
        }
        catch (ArgumentException) when (way != "search") { }   // refused before a query; the search of the whole site goes on without the model
        return string.Join("\n", connection.Asked);
    }

    [Theory]
    [InlineData("list")]
    [InlineData("list search")]
    [InlineData("export")]
    [InlineData("lookup")]
    [InlineData("aggregate")]
    [InlineData("search")]
    public async Task A_stored_model_with_a_secret_column_is_not_read_and_the_same_model_over_another_column_is(string way)
    {
        Assert.Contains("[NormalizedUserName]", await AskedAsync(way, "open", "NormalizedUserName"), StringComparison.Ordinal);
        Assert.DoesNotContain("PasswordHash", await AskedAsync(way, "closed", "PasswordHash"), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_condition_a_label_and_a_step_over_an_entity_do_not_know_the_secret_property()
    {
        var users = RecordRowAccess.EntityTable(Database, nameof(ApplicationUser))!;
        Assert.True(users.Columns.ContainsKey(nameof(ApplicationUser.FullName)));
        Assert.DoesNotContain(users.Columns.Keys, k => k is nameof(ApplicationUser.PasswordHash) or nameof(ApplicationUser.SecurityStamp));
        Assert.False(RecordRowAccess.EntityTable(Database, nameof(StorageProvider))!.Columns.ContainsKey(nameof(StorageProvider.EncryptedPassword)));
    }

    [Fact]
    public void The_catalog_takes_no_secret_to_read_or_to_write()
    {
        Assert.Throws<InvalidOperationException>(() => new EntityCatalog().Add<ApplicationUser>("Id", e => e.Readable("PasswordHash")));
        Assert.Throws<InvalidOperationException>(() => new EntityCatalog().Add<StorageProvider>("StorageProviderId", e => e.Writable("EncryptedPassword")));
        Assert.All(EntityCatalog.Default().Names, n => Assert.DoesNotContain(EntityCatalog.Default().Get(n)!.Readable, p => p is "PasswordHash" or "SecurityStamp" or "EncryptedPassword"));
    }

    [Fact]
    public void The_history_a_flow_takes_over_has_no_secret_column()
    {
        var (sql, problem) = EntityFlowCutover.HistorySelect(Database, new EntityHistoryMap("PasswordHistory", "UserId", null, "PasswordHash", null, "ReplacedAtUtc", null));
        Assert.Null(sql);
        Assert.Contains("PasswordHash", problem, StringComparison.Ordinal);
    }
}
