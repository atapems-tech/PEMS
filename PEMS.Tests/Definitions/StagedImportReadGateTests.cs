using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1310: the read gate of staged-import-batch and staged-import-row. Their row access names the grant <c>staged-import.read</c>: a batch, and the rows of a batch, are read only by the
/// holders of the right that stages the batch's import profile (or its <c>permissions.read</c>) and by SystemAdmin; a Viewer reads none and the data sources over them refuse. The grant is a
/// generic row access gate (a field, or a lookup's field, whose values a named source grants). Synthetic record type <c>desk-ticket</c>, and the shipped AVL profile for parity.
/// </summary>
public sealed class StagedImportReadGateTests
{
    private static JsonObject Shipped(string kind, string key)
        => PEMS.Tests.TestSupport.ShippedDefinitions.Load(kind, key)!["payload"]!.AsObject();

    private static PublishedDefinition Published(string kind, string key, string payload) => new(kind, key, "core", 1, payload, "h-" + key);

    private sealed class Store(params PublishedDefinition[] items) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(items.FirstOrDefault(i => i.Kind == kind && i.Key == key));

        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(items.Where(i => i.Kind == kind).ToList());
    }

    /// <summary>The permissions each role holds; a definition that names none is open.</summary>
    private sealed class Held(IReadOnlyDictionary<string, string[]> held) : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default)
            => Task.FromResult(permission is null || roles.Any(r => held.TryGetValue(r, out var ps) && ps.Contains(permission, StringComparer.Ordinal)));
    }

    private const string DeskTicket = """
        { "permissions": { "create": "Desk.Create" },
          "fields": [ { "name": "tag", "type": "text", "maxLength": 80, "title": { "fa": "برچسب", "en": "Tag" } } ] }
        """;

    private const string DeskStage = """
        { "kind": "handler", "handler": "record.import.stage",
          "parameters": { "profile": "desk-ticket-stage", "recordType": "desk-ticket", "mappingVersion": "desk-v1", "columns": { "Tag": "tag" },
                          "permissions": { "stage": "Desk.Import", "read": "Desk.Audit" } } }
        """;

    private static readonly Dictionary<string, string[]> DeskRights = new(StringComparer.Ordinal)
    {
        ["Desk.Importer"] = ["Desk.Import"],
        ["Desk.Auditor"] = ["Desk.Audit"],
        ["Desk.Clerk"] = ["Desk.Create"],
    };

    private static ServiceProvider Services(IReadOnlyDictionary<string, string[]> rights, params PublishedDefinition[] extra)
        => new ServiceCollection()
            .AddSingleton<IDefinitionStore>(new Store([
                Published("record-type", StagedImportStageAction.BatchRecordType, Shipped("record-type", StagedImportStageAction.BatchRecordType).ToJsonString()),
                Published("record-type", StagedImportStageAction.RowRecordType, Shipped("record-type", StagedImportStageAction.RowRecordType).ToJsonString()),
                .. extra]))
            .AddSingleton<IDefinitionAccess>(new Held(rights))
            .AddScoped<RecordTypeRegistry>()
            .AddSingleton<IRowGrantSource, StagedImportReadGrant>()
            .BuildServiceProvider();

    private static ServiceProvider Desk() => Services(DeskRights, Published("record-type", "desk-ticket", DeskTicket), Published("action", "desk-ticket-stage", DeskStage),
        Published("action", "desk-ticket-commit", """{ "kind": "handler", "handler": "record.import.commit", "parameters": { "recordType": "desk-ticket", "profile": "desk-ticket-stage" } }"""));

    /// <summary>The row access condition the reads of <paramref name="roles"/> get (bound to them as the read gate binds it) and its values.</summary>
    private static async Task<(string? Sql, List<object?> Values)> ConditionAsync(ServiceProvider services, string typeKey, string[] roles, bool bind = true)
    {
        using var scope = services.CreateScope();
        var type = (await scope.ServiceProvider.GetRequiredService<RecordTypeRegistry>().GetAsync(typeKey, CancellationToken.None))!;
        if (bind) type = await RecordRowAccess.BindAsync(scope.ServiceProvider, type, roles, CancellationToken.None);
        var values = new List<object?>();
        var sql = RecordRowAccess.Condition(type, roles, "reader", v => { values.Add(v); return "@p" + (values.Count - 1).ToString(CultureInfo.InvariantCulture); });
        return (sql, values);
    }

    /// <summary>Whether a data source over <paramref name="typeKey"/> opens for <paramref name="roles"/> (the record grid's gate, the one its run asks).</summary>
    private static Task<bool> MayAsync(ServiceProvider services, string typeKey, string[] roles)
        => new RecordGridProvider(services.GetRequiredService<IServiceScopeFactory>()).MayAsync(new GridDataRequest(new GridRequest(1, 50, [], [], null), "en", roles, "reader",
            new Dictionary<string, string?> { ["recordType"] = typeKey, ["fields"] = """["id"]""" }), CancellationToken.None);

    private const string BatchIn = "([profileKey] IN (@p0))";
    private const string RowIn = "([batchId] IN (SELECT g_t.[Id] FROM [mod].[staged_import_batch] g_t WHERE g_t.[profileKey] IN (@p0)))";

    [Fact]
    public void The_shipped_staged_types_validate_and_name_the_grant()
    {
        foreach (var key in new[] { StagedImportStageAction.BatchRecordType, StagedImportStageAction.RowRecordType })
            Assert.Empty(new RecordTypeKind().Validate(Shipped("record-type", key).ToJsonString(), new DefinitionLimits()));
        Assert.Equal(new RowAccessGrant("profileKey", StagedImportReadGrant.SourceName, null),
            RecordTypeKind.Parse(StagedImportStageAction.BatchRecordType, Shipped("record-type", StagedImportStageAction.BatchRecordType).ToJsonString()).RowGrant);
        Assert.Equal(new RowAccessGrant("batchId", StagedImportReadGrant.SourceName, "profileKey"),
            RecordTypeKind.Parse(StagedImportStageAction.RowRecordType, Shipped("record-type", StagedImportStageAction.RowRecordType).ToJsonString()).RowGrant);
    }

    [Theory]
    [InlineData("\"profileKey\"", "/rowAccess/grant")]
    [InlineData("{ \"field\": \"secret\", \"source\": \"desk.read\" }", "/rowAccess/grant/field")]
    [InlineData("{ \"field\": \"title\", \"source\": \"Desk Read\" }", "/rowAccess/grant/source")]
    [InlineData("{ \"field\": \"title\" }", "/rowAccess/grant/source")]
    [InlineData("{ \"field\": \"title\", \"source\": \"desk.read\", \"through\": \"code\" }", "/rowAccess/grant/through")]
    [InlineData("{ \"field\": \"title\", \"source\": \"desk.read\", \"sql\": \"1=1\" }", "/rowAccess/grant/sql")]
    public void A_bad_grant_is_refused_at_its_pointer(string grant, string pointer)
    {
        var payload = $$"""
            { "fields": [
                { "name": "title", "type": "text", "maxLength": 100, "title": { "fa": "عنوان", "en": "Title" } },
                { "name": "parent", "type": "lookup", "target": "desk-ticket", "title": { "fa": "والد", "en": "Parent" } } ],
              "rowAccess": { "rules": [ { "roles": ["SystemAdmin"] } ], "grant": {{grant}} } }
            """;
        Assert.Contains(new RecordTypeKind().Validate(payload, new DefinitionLimits()), e => e.Pointer == pointer);
    }

    [Fact]
    public void A_grant_through_a_lookup_validates()
    {
        var payload = """
            { "fields": [ { "name": "parent", "type": "lookup", "target": "desk-ticket", "title": { "fa": "والد", "en": "Parent" } } ],
              "rowAccess": { "rules": [ { "roles": ["SystemAdmin"] } ], "grant": { "field": "parent", "through": "tag", "source": "desk.read" } } }
            """;
        Assert.Empty(new RecordTypeKind().Validate(payload, new DefinitionLimits()));
    }

    [Fact]
    public async Task The_holder_of_the_stage_permission_reads_the_batches_of_its_profile_and_their_rows()
    {
        using var services = Desk();
        string[] importer = ["Desk.Importer"];

        var batch = await ConditionAsync(services, StagedImportStageAction.BatchRecordType, importer);
        Assert.Equal(BatchIn, batch.Sql);
        Assert.Equal(["desk-ticket-stage"], batch.Values);
        var row = await ConditionAsync(services, StagedImportStageAction.RowRecordType, importer);
        Assert.Equal(RowIn, row.Sql);
        Assert.Equal(["desk-ticket-stage"], row.Values);
        Assert.True(await MayAsync(services, StagedImportStageAction.BatchRecordType, importer));
        Assert.True(await MayAsync(services, StagedImportStageAction.RowRecordType, importer));
    }

    [Fact]
    public async Task The_holder_of_the_profiles_read_permission_reads_them_too()
    {
        using var services = Desk();
        var batch = await ConditionAsync(services, StagedImportStageAction.BatchRecordType, ["Desk.Auditor"]);
        Assert.Equal(BatchIn, batch.Sql);
        Assert.Equal(["desk-ticket-stage"], batch.Values);
    }

    [Fact]
    public async Task A_Viewer_reads_no_batch_and_no_row_and_the_data_sources_refuse()
    {
        using var services = Desk();
        string[] viewer = ["Viewer"];

        Assert.Equal("1 = 0", (await ConditionAsync(services, StagedImportStageAction.BatchRecordType, viewer)).Sql);
        Assert.Equal("1 = 0", (await ConditionAsync(services, StagedImportStageAction.RowRecordType, viewer)).Sql);
        Assert.False(await MayAsync(services, StagedImportStageAction.BatchRecordType, viewer));
        Assert.False(await MayAsync(services, StagedImportStageAction.RowRecordType, viewer));
    }

    [Fact]
    public async Task The_target_create_right_does_not_read_a_profile_that_names_its_own_stage_permission()
    {
        using var services = Desk();
        Assert.Equal("1 = 0", (await ConditionAsync(services, StagedImportStageAction.BatchRecordType, ["Desk.Clerk"])).Sql);
        Assert.False(await MayAsync(services, StagedImportStageAction.RowRecordType, ["Desk.Clerk"]));
    }

    [Fact]
    public async Task SystemAdmin_reads_every_batch_and_row()
    {
        using var services = Desk();
        string[] admin = ["SystemAdmin"];

        Assert.Null((await ConditionAsync(services, StagedImportStageAction.BatchRecordType, admin)).Sql);
        Assert.Null((await ConditionAsync(services, StagedImportStageAction.RowRecordType, admin)).Sql);
        Assert.True(await MayAsync(services, StagedImportStageAction.BatchRecordType, admin));
        Assert.True(await MayAsync(services, StagedImportStageAction.RowRecordType, admin));
    }

    [Fact]
    public async Task A_type_not_bound_to_the_user_reads_no_granted_row()   // fail closed: a path that does not bind the grant shows the holder nothing, never everything
    {
        using var services = Desk();
        Assert.Equal("1 = 0", (await ConditionAsync(services, StagedImportStageAction.BatchRecordType, ["Desk.Importer"], bind: false)).Sql);
    }

    [Fact]
    public async Task An_unknown_grant_source_grants_nothing()
    {
        var type = RecordTypeKind.Parse("desk-note", """
            { "fields": [ { "name": "code", "type": "text", "maxLength": 20, "title": { "fa": "کد", "en": "Code" } } ],
              "rowAccess": { "rules": [ { "roles": ["SystemAdmin"] } ], "grant": { "field": "code", "source": "desk.nothing" } } }
            """);
        using var services = Desk();
        using var scope = services.CreateScope();
        var bound = await RecordRowAccess.BindAsync(scope.ServiceProvider, type, ["Desk.Importer"], CancellationToken.None);

        Assert.Empty(bound.RowGranted!.Values);
        Assert.False(RecordRowAccess.Reaches(bound, ["Desk.Importer"]));
        Assert.True(RecordRowAccess.Reaches(bound, ["SystemAdmin"]));
    }

    [Theory]
    [InlineData("Avl.Manager", true)]
    [InlineData("Avl.Specialist", true)]
    [InlineData("Avl.Viewer", true)]   // /p/avl-imports (Avl.View) showed it the batch history: the AVL profile's permissions.read keeps it
    [InlineData("Viewer", false)]
    public async Task The_avl_roles_keep_the_batches_their_pages_showed(string role, bool reads)
    {
        // the role to permission grants of the shipped AVL permission set, as the permission service would answer them
        var rights = Shipped("permission-set", "avl-access")["grants"]!.AsArray().OfType<JsonObject>()
            .SelectMany(g => g["roles"]!.AsArray().Select(r => (Role: (string)r!, Permission: (string)g["permission"]!)))
            .GroupBy(x => x.Role, StringComparer.Ordinal).ToDictionary(x => x.Key, x => x.Select(p => p.Permission).ToArray(), StringComparer.Ordinal);
        using var services = Services(rights, Published("record-type", "avl-entry", Shipped("record-type", "avl-entry").ToJsonString()),
            Published("action", "avl-import-stage", Shipped("action", "avl-import-stage").ToJsonString()));
        using var scope = services.CreateScope();

        var granted = await new StagedImportReadGrant().GrantedAsync(scope.ServiceProvider, [role], CancellationToken.None);

        Assert.Equal(reads ? new[] { "avl-entry" } : Array.Empty<string>(), granted.ToArray());
        Assert.Equal(reads, await MayAsync(services, StagedImportStageAction.RowRecordType, [role]));
    }

    // SCRUM-1312: the review page names the grant its sources use, and the pipeline asks it after the page's permission: a Viewer is refused the page, a holder of a profile's right opens it
    private static async Task<PipelineStatus> OpenAsync(ServiceProvider services, string pagePayload, params string[] roles)
    {
        var pipeline = new DefinitionPipeline(new Store(Published("page", "staged-import-review", pagePayload)), new Held(DeskRights), [], null,
            [new RowGrantOpenGate(services.GetRequiredService<IServiceScopeFactory>())]);
        return (await pipeline.RunAsync(new PipelineRequest("page", "staged-import-review", "core", "en", roles), CancellationToken.None)).Status;
    }

    [Fact]
    public async Task The_review_page_opens_only_for_a_user_the_grant_lets_read_an_import_profile()
    {
        var page = Shipped("page", "staged-import-review");
        Assert.Equal(StagedImportReadGrant.SourceName, (string?)page[RowGrantOpenGate.Property]);
        using var services = Desk();
        Assert.Equal(PipelineStatus.Forbidden, await OpenAsync(services, page.ToJsonString(), "Viewer"));
        Assert.Equal(PipelineStatus.Forbidden, await OpenAsync(services, page.ToJsonString(), "Desk.Clerk"));   // the target's create right alone does not read a profile with its own stage right
        Assert.Equal(PipelineStatus.Ok, await OpenAsync(services, page.ToJsonString(), "Desk.Importer"));
        Assert.Equal(PipelineStatus.Ok, await OpenAsync(services, page.ToJsonString(), "Desk.Auditor"));

        // a page that names no grant is decided by its permission alone; a grant source that is not registered opens the page to nobody
        var open = page.DeepClone().AsObject();
        open.Remove(RowGrantOpenGate.Property);
        Assert.Equal(PipelineStatus.Ok, await OpenAsync(services, open.ToJsonString(), "Viewer"));
        var unknown = page.DeepClone().AsObject();
        unknown[RowGrantOpenGate.Property] = "desk.nothing";
        Assert.Equal(PipelineStatus.Forbidden, await OpenAsync(services, unknown.ToJsonString(), "Desk.Importer"));
    }
}
