using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Domain.Common;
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

    [Fact]
    public void The_upgrade_of_the_audit_log_clears_every_secret_text_of_the_model()   // SCRUM-1416: what a new row does not hold, an old row loses
    {
        var sql = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(Assert.Single(new PEMS.Persistence.Migrations.Scrum1416AuditLogWithoutSecrets().UpOperations)).Sql;
        var secrets = Database.GetEntityTypes().SelectMany(t => t.GetProperties()).Where(p => p.IsSecret() && p.ClrType == typeof(string)).Select(p => $"(N'{p.DeclaringType.ClrType.Name}', N'{p.Name}')").ToList();
        Assert.NotEmpty(secrets);
        Assert.All(secrets, row => Assert.Contains(row, sql));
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
        Model("""{ "child": "Token", "table": "AspNetUserTokens", "key": "UserId", "column": "Value" }"""),
        Model("""{ "child": "Token", "table": "AspNetUserTokens", "key": "UserId", "column": "Name", "where": { "Value": "x" } }"""),
        Model("""{ "child": "PasswordHistoryEntry", "key": "UserId", "column": "PasswordHash" }"""),
        Model("""{ "links": "Token", "table": "AspNetUserTokens", "key": "UserId", "value": "UserId", "text": "Value" }"""),
        Model("""{ "links": "Token", "table": "AspNetUserTokens", "key": "UserId", "value": "UserId", "order": "Value" }"""),
        Model("\"PasswordHash\"", table: "Employees").Replace("\"key\": \"Id\"", "\"key\": \"Id\", \"base\": { \"name\": \"AspNetUsers\", \"key\": \"Id\", \"columns\": [\"PasswordHash\"] }", StringComparison.Ordinal),
    };

    [Fact]
    public void A_column_written_in_a_way_the_engine_does_not_know_is_refused_and_never_read()
    {
        var payload = Model("""{ "id": "EmployeeId", "type": "PasswordHash", "types": { "x": "y" } }""");
        Assert.Contains(new ModelDefinitionKind().Validate(payload, new DefinitionLimits()), e => e.Pointer.StartsWith("/adopt/columns/", StringComparison.Ordinal));
        Assert.DoesNotContain("PasswordHash", ModelRecords.Parse("secretqa", "unknown", payload).Adopt!.Columns.Values);
    }

    [Theory]
    [MemberData(nameof(Ways))]
    public void A_secret_column_is_refused_when_the_definition_is_checked_and_when_its_table_is_registered(string payload)
    {
        var errors = new List<DefinitionFieldError>();
        AdoptedSecrets.Check(JsonNode.Parse(payload)!["adopt"], Database, errors);
        var error = Assert.Single(errors);
        Assert.Equal(("/adopt", "secret-column"), (error.Pointer, error.Code));
        Assert.Contains("cannot adopt a secret column", error.Message, StringComparison.Ordinal);
        Assert.Contains("ستونِ محرمانه", error.MessageFa, StringComparison.Ordinal);

        var type = ModelRecords.Parse("secretqa", "refused", payload);
        Assert.Contains("a secret column is never adopted", Assert.Single(ModelAdoptions.Register(type, Database)), StringComparison.Ordinal);
        Assert.Null(ModelAdoptions.TableOf(type.Key));
    }

    // ---------------------------------------------------------------- the tables that may be adopted

    [Theory]
    [InlineData("\"name\": \"sql_logins\", \"schema\": \"sys\", \"key\": \"principal_id\"", "sys.sql_logins")]
    [InlineData("\"name\": \"sql_logins\", \"schema\": \"SYS\", \"key\": \"principal_id\"", "SYS.sql_logins")]
    [InlineData("\"name\": \"COLUMNS\", \"schema\": \"INFORMATION_SCHEMA\", \"key\": \"Id\"", "INFORMATION_SCHEMA.COLUMNS")]
    [InlineData("\"name\": \"models\", \"schema\": \"admin\", \"key\": \"Id\"", "admin.models")]   // a table of the engine
    [InlineData("\"name\": \"Employees\", \"key\": \"Id\", \"base\": { \"name\": \"sql_logins\", \"schema\": \"sys\", \"key\": \"principal_id\", \"columns\": [\"password_hash\"] }", "sys.sql_logins")]
    public void A_table_in_a_schema_without_tables_of_the_product_is_refused_at_the_check_and_at_the_start(string table, string name)
    {
        var payload = Model("\"password_hash\"").Replace("\"name\": \"AspNetUsers\", \"key\": \"Id\"", table, StringComparison.Ordinal);
        var errors = new List<DefinitionFieldError>();
        AdoptedTables.Check(JsonNode.Parse(payload)!["adopt"], Database, errors);
        var error = Assert.Single(errors);
        Assert.Equal(("/adopt", "foreign-schema"), (error.Pointer, error.Code));
        Assert.Contains(name, error.Message, StringComparison.Ordinal);
        Assert.Contains("جدولِ خودِ محصول", error.MessageFa, StringComparison.Ordinal);
        Assert.Contains("no table of the product: " + name, Assert.Single(ModelAdoptions.Register(ModelRecords.Parse("secretqa", "schema", payload), Database)), StringComparison.Ordinal);
    }

    /// <summary>dbo.sysusers and the like: SQL Server answers by a system view, and the EF model knows no such table. The test connection answers that the database has no table of these names.</summary>
    public static TheoryData<string> NoTables => new()
    {
        Model("\"password\"", table: "sysusers"),
        Model("""{ "child": "Login", "table": "sysusers", "key": "uid", "column": "password" }"""),
        Model("""{ "links": "Login", "table": "sysusers", "key": "uid", "value": "uid", "text": "password" }"""),
        Model("\"password\"", table: "Employees").Replace("\"key\": \"Id\"", "\"key\": \"Id\", \"base\": { \"name\": \"sysusers\", \"key\": \"uid\", \"columns\": [\"password\"] }", StringComparison.Ordinal),
    };

    [Theory]
    [MemberData(nameof(NoTables))]
    public async Task A_name_that_is_no_user_table_of_the_database_is_refused_at_the_start_and_an_earlier_adoption_is_forgotten(string payload)
    {
        const string key = "secretqa.system-view";
        ModelAdoptions.Set(key, new AdoptedTable("[dbo].[Employees]", new Dictionary<string, string> { ["id"] = "[Id]" }));
        var connection = new OneRowConnection();
        await using var services = new ServiceCollection().AddSingleton(Context(connection)).AddSingleton<IDefinitionStore>(new Store(key, payload)).AddSingleton(new EntityCatalog()).BuildServiceProvider();
        Assert.Equal("1 adopted model(s), 1 problem(s)", await RecordSchemaApplier.StartAsync(services, NullLogger.Instance));
        Assert.Contains("sys.tables", Assert.Single(connection.Asked), StringComparison.Ordinal);
        Assert.Null(ModelAdoptions.TableOf(key));
    }

    [Fact]
    public async Task A_table_of_the_EF_model_is_not_looked_up()
    {
        var connection = new OneRowConnection();
        await using var db = Context(connection);
        Assert.Empty(await AdoptedTables.NoTableAsync(db, [ModelRecords.Parse("secretqa", "known", Model("\"UserName\""))], default));
        Assert.Empty(connection.Asked);
    }

    [Fact]
    public void Every_shipped_model_adopts_no_secret()
    {
        var shipped = ShippedDefinitions.All("model").Select(m => ModelAdoption.Parse(m.Payload["adopt"])).OfType<ModelAdoption>().ToList();
        Assert.True(shipped.Count > 200);
        Assert.Empty(shipped.SelectMany(a => AdoptedSecrets.Of(a, Database)));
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

    /// <summary>A table with a secret that no shipped model closes: every such table of the product has fixed access, which refuses the open columns as well.</summary>
    private sealed class Account
    {
        public int Id { get; set; }
        public string FullName { get; set; } = "";
        public string LoginName { get; set; } = "";
        [Secret] public string PasswordHash { get; set; } = "";
        public bool IsActive { get; set; }
        public DateTime CreatedDate { get; set; }
    }

    private sealed class Accounts() : DbContext(new DbContextOptionsBuilder().UseSqlServer(new OneRowConnection()).Options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Account>().ToTable("QaAccounts");
    }

    /// <summary>The queries the database gets for one way of reading the field "note" of a stored model that adopts <paramref name="column"/>.</summary>
    private static async Task<string> AskedAsync(string way, string name, string column)
    {
        var (key, payload) = ("secretqa." + name, Model($"\"{column}\"", table: "QaAccounts"));
        await using var accounts = new Accounts();
        var refused = ModelAdoptions.Register(ModelRecords.Parse("secretqa", name, payload), accounts.Model);
        if (column == "PasswordHash") Assert.EndsWith("a secret column is never adopted: QaAccounts.PasswordHash.", Assert.Single(refused), StringComparison.Ordinal);
        else Assert.Empty(refused);
        var connection = new OneRowConnection();
        await using var services = new ServiceCollection().AddSingleton<IDefinitionStore>(new Store(key, payload)).AddSingleton<RecordTypeRegistry>().AddSingleton<IDefinitionAccess, Everything>()
            .AddScoped(_ => Context(connection)).BuildServiceProvider();
        var scopes = services.GetRequiredService<IServiceScopeFactory>();
        using var scope = services.CreateScope();
        Dictionary<string, string?> With(params (string Key, string Value)[] more) => more.Append((Key: "recordType", Value: key)).ToDictionary(p => p.Key, p => (string?)p.Value, StringComparer.Ordinal);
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
                "search" => (Task)new RecordSearchProvider(scope.ServiceProvider, new FakeCurrentUserService { UserId = 1, Roles = ["Reader"] }).SearchAsync("abc", 1, 20, null),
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
        Assert.Contains("[LoginName]", await AskedAsync(way, "open", "LoginName"), StringComparison.Ordinal);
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
        var errors = new List<DefinitionFieldError>();
        EntityCatalog.Check(JsonNode.Parse("""{ "entities": { "StorageProvider": { "fields": ["EncryptedPassword"] } } }""")!.AsObject(), errors);
        Assert.StartsWith("/entities/StorageProvider", Assert.Single(errors).Pointer, StringComparison.Ordinal);
        Assert.All(EntityCatalog.Default().Names, n => Assert.DoesNotContain(EntityCatalog.Default().Get(n)!.Readable, p => p is "PasswordHash" or "SecurityStamp" or "EncryptedPassword"));
    }

    [Theory]
    [InlineData(nameof(ApplicationRole), "core.role")]
    [InlineData(nameof(ApplicationUser), "core.user")]
    [InlineData(nameof(StorageProvider), "core.audit-log")]
    public void A_permission_set_gives_nobody_a_right_on_a_table_of_a_model_with_fixed_access(string table, string owner)
    {
        RecordWhere.UseModel(Database);
        var errors = new List<DefinitionFieldError>();
        EntityCatalog.Check(JsonNode.Parse($$"""{ "entities": { "{{table}}": { "create": "Work.Edit", "fields": ["Name"] } } }""")!.AsObject(), errors);
        var refused = Assert.Single(errors);
        Assert.Equal(($"/entities/{table}", "owned-table"), (refused.Pointer, refused.Code));
        Assert.Contains(owner, refused.MessageFa, StringComparison.Ordinal);
    }

    [Fact]
    public void The_log_of_an_adopted_table_masks_a_marked_column()
    {
        var byTable = ModelRecords.Parse("secretqa", "log", Model("\"PasswordHash\"")).Adopt;
        Assert.True(AdoptedSecrets.Has(byTable, Database, "PasswordHash"));
        Assert.False(AdoptedSecrets.Has(byTable, Database, "FullName"));
        Assert.False(AdoptedSecrets.Has(null, Database, "PasswordHash"));
    }
}
