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

/// <summary>SCRUM-1398: the tables of the platform itself (roles, permissions, grants, logs, storage) as shipped models with a fixed access: administrators only, as on the entity engine before.</summary>
public sealed class PlatformModelsShippedTests
{
    private static PEMSDbContext Context(OneRowConnection connection) => new(new DbContextOptionsBuilder<PEMSDbContext>().UseSqlServer(connection).Options);
    private static readonly IModel Database = Context(new OneRowConnection()).Model;
    private static readonly IReadOnlyList<ShippedFileDefinition> Models = ShippedDefinitions.All("model");
    private static readonly FixedModels Package = new(Models.Select(m => KeyValuePair.Create(m.Key, m.Payload)));
    private static readonly string[] Written = ["core.definition-grant", "core.sod-policy"];

    private static JsonObject Parameters(string kind, string key) => (JsonObject)ShippedDefinitions.Payload(kind, key)["parameters"]!;

    [Fact]
    public void Administrators_alone_read_them_and_only_the_two_tables_a_screen_writes_are_written()
    {
        Assert.Equal(13, Package.Keys.Count);
        foreach (var key in Package.Keys)
        {
            var type = ModelRecords.Parse("core", key["core.".Length..], Package.Of(key)!.ToJsonString());
            Assert.True(type.Fixed);
            Assert.Equal(["SystemAdmin"], type.ReadRoles!);
            string[] writers = Written.Contains(key) ? ["SystemAdmin"] : [];
            Assert.Equal(writers, type.WriteRoles!);
            Assert.Equal(Written.Contains(key), type.Adopt!.Write);
        }
    }

    [Fact]
    public void Every_table_they_keep_exists_and_no_other_shipped_model_adopts_one()
    {
        var tables = Database.GetEntityTypes().Select(t => $"{t.GetSchema() ?? "dbo"}.{t.GetTableName()}").ToHashSet(StringComparer.OrdinalIgnoreCase);
        string[] kept = ["dbo.EmployeeAreaScopes", "dbo.WorkflowConfigAudits"];   // SCRUM-1429: no class reads them any more, their tables and rows stay
        Assert.Equal(kept, Package.Owners.Keys.Where(t => !tables.Contains(t)).Order(StringComparer.Ordinal));
        // what decides rights or keeps the audit trail without a page of its own
        Assert.All(new[] { "RoleModuleActions", "RoleAssignments", "NavigationVisibilityOverrides", "WorkflowConfigAudits", "WorkflowHistories", "WorkflowInstances", "WorkflowStages", "LicenseEvent" }, t => Assert.NotNull(Package.OwnerOf(null, t)));
        Assert.Empty(Models.Select(m => (m.Key, Adopt: ModelAdoption.Parse(m.Payload["adopt"]))).Where(m => m.Adopt is not null)
            .SelectMany(m => FixedAccess.Foreign(m.Key, m.Adopt!, EntityCatalog.Default(), Database, Package).Select(t => $"{m.Key}: {t}")));
    }

    [Fact]
    public async Task No_shipped_definition_names_a_right_of_its_own_for_one()
    {
        var found = new List<string>();
        foreach (var kind in FixedPartCheck.Kinds)
            foreach (var d in ShippedDefinitions.All(kind))
                found.AddRange((await new FixedPartCheck(kind, Package).CheckAsync("core", d.Key, d.PayloadJson)).Select(e => $"{kind} {d.Key}{e.Pointer}"));
        Assert.Empty(found);
    }

    private sealed class Store : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(kind == "model" && Models.FirstOrDefault(m => m.Key == key) is { } m ? new PublishedDefinition("model", key, "core", 1, m.PayloadJson, "h") : null);
    }

    private sealed class Everything : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
    }

    [Theory]
    [InlineData("roles-grid", "AspNetRoles", "name,displayName,description,category,domain,isSystemRole,sortOrder,id")]
    [InlineData("permission-matrix-roles", "AspNetRoles", "name,displayName,domain,category,id")]
    [InlineData("navigation-visibility-roles", "AspNetRoles", "name,displayName,domain,category,id")]
    [InlineData("permission-matrix-rights", "RolePermissions", "roleName")]
    [InlineData("audit-log-grid", "AuditLogs", "timestamp,entityName,entityKeyValue,action,changedFieldsSummary,userName,isAIAssisted,auditLogId")]
    [InlineData("authorization-audit-grid", "AuthorizationAuditLogs", "timestamp,resourceName,actionName,resourceId,decision,reason,ipAddress,userId,authorizationAuditLogId")]
    [InlineData("security-events-grid", "SecurityEvents", "occurredAtUtc,eventType,method,result,failureReason,actorUserName,targetUserName,ipAddress,forwardedToSiemAt,securityEventId")]
    [InlineData("definition-grants-grid", "DefinitionGrants", "kind,definitionKey,roleName,effect,reason,createdBy,createdDate,definitionGrantId")]
    [InlineData("sod-policies-grid", "SoDPolicies", "description,isActive,permissionAId,permissionBId,soDPolicyId")]
    [InlineData("storage-providers-grid", "StorageProviders", "name,code,providerType,rootPath,isEnabled,isDefault,lastHealthStatus,lastHealthCheckAt,storageProviderId")]
    [InlineData("storage-routing-grid", "StorageRoutes", "module,documentType,relativeRootPath,isEnabled,isDefault,priority,storageProviderId,storageRouteId")]
    public async Task A_list_keeps_its_columns_and_is_refused_to_everybody_else_before_a_query(string source, string table, string columns)
    {
        var p = Parameters("data-source", source);
        Assert.Empty(new RecordGridProvider(null!).ValidateParameters(p));
        var names = (JsonObject?)p["as"] ?? [];
        var shown = EntityJson.Names(p["fields"]).Append("id").Select(f => names.FirstOrDefault(a => EntityJson.Str(a.Value) == f).Key ?? f).Distinct();
        Assert.Empty(columns.Split(',').Except(shown));

        ModelAdoptions.Register(ModelRecords.Parse("core", EntityJson.Str(p["recordType"])!["core.".Length..], Package.Of(EntityJson.Str(p["recordType"])!)!.ToJsonString()), EntityCatalog.Default(), Database);
        async Task<string> AskedAsync(string role)
        {
            var connection = new OneRowConnection();
            await using var services = new ServiceCollection().AddSingleton<IDefinitionStore, Store>().AddSingleton<RecordTypeRegistry>().AddSingleton<IDefinitionAccess, Everything>()
                .AddScoped(_ => Context(connection)).BuildServiceProvider();
            // the rows alone: what is added to them (labels, counts) is read with the rights of its own model
            var parameters = p.Where(x => x.Key is not ("lookups" or "counts" or "sourceCounts")).ToDictionary(x => x.Key, x => (string?)(EntityJson.Str(x.Value) ?? x.Value!.ToJsonString()), StringComparer.Ordinal);
            var request = new GridDataRequest(new GridRequest(1, 20, [], [], null), "en", [role], "sara", parameters);
            try { await new RecordGridProvider(services.GetRequiredService<IServiceScopeFactory>()).QueryAsync(request, default); }
            catch (UnauthorizedAccessException) { return "refused" + string.Join("", connection.Asked); }
            return string.Join("\n", connection.Asked);
        }
        Assert.Contains($"[{table}]", await AskedAsync("SystemAdmin"), StringComparison.Ordinal);
        Assert.Equal("refused", await AskedAsync("EngineeringManager"));
    }

    [Fact]
    public void A_separation_policy_and_a_definition_grant_are_written_by_the_rules_they_had()
    {
        var policy = Parameters("action", "sod-policies-create");
        Assert.Empty(new RecordCreateAction(null!).ValidateParameters(policy));
        Assert.Equal(["permission-a", "permission-b"], EntityJson.Names(policy["required"]));
        var pair = policy["unique"]![0]!;
        Assert.Equal(["permission-a", "permission-b"], EntityJson.Names(pair["fields"]));
        Assert.True((bool)pair["symmetric"]!);                    // (A, B) is the same pair as (B, A)
        Assert.True((bool)pair["where"]!["is-active"]!);          // a switched-off policy does not block a new one
        Assert.Equal("An active policy for this permission pair already exists.", (string?)pair["message"]!["en"]);
        Assert.Equal(("values.permissionAId == values.permissionBId", "A permission cannot conflict with itself."), ((string?)policy["deny"]![0]!["when"], (string?)policy["deny"]![0]!["message"]!["en"]));
        Assert.Empty(new RecordToggleAction(null!).ValidateParameters(Parameters("action", "sod-policies-toggle")));

        var grant = Parameters("action", "definition-grant-create");
        Assert.Empty(new RecordCreateAction(null!).ValidateParameters(grant));
        Assert.Equal(["kind", "definition-key", "role-name", "effect"], EntityJson.Names(grant["required"]));
        Assert.Equal(["kind", "definition-key", "role-name"], EntityJson.Names(grant["unique"]![0]!["fields"]));
        Assert.Equal("This role already has a grant for this definition.", (string?)grant["unique"]![0]!["message"]!["en"]);
        Assert.Empty(new RecordDeleteAction(null!).ValidateParameters(Parameters("action", "definition-grant-delete")));

        // the audit log names the tables as before
        foreach (var (key, entity) in new[] { ("core.sod-policy", "SoDPolicy"), ("core.definition-grant", "DefinitionGrant") })
            Assert.Equal(entity, RecordAudit.EntityOf(ModelRecords.Parse("core", key["core.".Length..], Package.Of(key)!.ToJsonString())));
    }

    [Theory]
    [InlineData("storage-providers-edit", "core.storage-provider", "name,code,providerType,host,port,username,rootPath,baseUrl,useSsl,usePassiveMode,allowRead,allowWrite,allowDelete,isEnabled")]
    [InlineData("storage-routing-edit", "core.storage-route", "module,documentType,storageProviderId,relativeRootPath,isEnabled,isDefault,priority")]
    public void An_edit_form_loads_the_values_it_had_and_never_a_password(string action, string model, string fields)
    {
        var load = (JsonObject)Parameters("action", action)["load"]!;
        Assert.Equal(model, (string?)load["recordType"]);
        var map = (JsonObject)load["map"]!;
        Assert.Equal(fields.Split(',').Order(StringComparer.Ordinal), map.Select(m => m.Key).Order(StringComparer.Ordinal));
        var type = ModelRecords.Parse("core", model["core.".Length..], Package.Of(model)!.ToJsonString());
        Assert.All(map, m => Assert.NotNull(type.Field(EntityJson.Str(m.Value))));
        Assert.DoesNotContain(type.Adopt!.Columns.Values, c => c.Contains("Password", StringComparison.OrdinalIgnoreCase));
    }
}
