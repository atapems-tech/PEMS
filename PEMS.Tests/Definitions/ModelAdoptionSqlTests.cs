using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1302 (A7 of SCRUM-1250), heavy: an adopted model resolves its dbo table and columns from the EF metadata of its catalog entity, and the record engine's SQL reads the row EF
/// wrote. A synthetic meeting is written and removed. Run after R17 (the runner leaves SQL classes out of the light tiers).
/// </summary>
public sealed class ModelAdoptionSqlTests
{
    private const string Minute = """
        { "adopt": { "entity": "Project", "columns": { "title": "ProjectName" }, "system": { "is-active": "IsActive", "created-at": "CreatedDate" } },
          "fields": [ { "slug": "title", "type": "text", "maxLength": 200, "title": { "fa": "عنوان", "en": "Title" } } ] }
        """;

    [Fact]
    public async Task The_record_sql_reads_the_dbo_rows()
    {
        await using var db = PemsDbContextFactory.CreateSqlServerOrThrow();
        var catalog = new EntityCatalog().Add<Project>("ProjectId", b => b.Read("Desk.Meeting.Read").Readable("ProjectName", "IsActive", "CreatedDate"));
        var type = ModelRecords.Parse("adoptsql", "minute", Minute);
        Assert.Empty(ModelAdoptions.Register(type, catalog, db.Model));
        var meeting = new Project { ProjectCode = "QA" + Guid.NewGuid().ToString("N")[..8], ProjectName = "QA adopted " + Guid.NewGuid().ToString("N")[..8] };
        db.Projects.Add(meeting);
        await db.SaveChangesAsync();
        try
        {
            await db.Database.OpenConnectionAsync();
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText = $"SELECT {RecordSql.Column(type, "title")} FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Column(type, "id")} = {meeting.ProjectId.ToString(CultureInfo.InvariantCulture)};";
            Assert.Equal(meeting.ProjectName, (string?)await command.ExecuteScalarAsync());
        }
        finally
        {
            db.Projects.Remove(meeting);
            await db.SaveChangesAsync();
        }
    }

    // SCRUM-1302 (A8): a reference on the task's two columns (RelatedId, RelatedType) reads as target/id
    private const string Note = """
        { "adopt": { "entity": "Notification",
                     "columns": { "title": "Title", "related": { "id": "RelatedId", "type": "RelatedType", "types": { "desk.meeting": "Meeting", "desk.minute": "Minute" } } },
                     "system": { "is-active": null, "created-at": "CreatedDate" } },
          "fields": [
            { "slug": "title", "type": "text", "maxLength": 200, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "related", "type": "reference", "targets": [ "desk.meeting", "desk.minute" ], "title": { "fa": "مرتبط", "en": "Related" } } ] }
        """;

    [Fact]
    public async Task A_reference_on_two_columns_reads_as_target_and_id()
    {
        await using var db = PemsDbContextFactory.CreateSqlServerOrThrow();
        var catalog = new EntityCatalog().Add<Notification>("NotificationId", b => b.Read("Task.Read").Readable("Title", "RelatedId", "RelatedType", "CreatedDate"));
        var type = ModelRecords.Parse("adoptsql", "note", Note);
        Assert.Empty(ModelAdoptions.Register(type, catalog, db.Model));
        var mark = "QA adopted " + Guid.NewGuid().ToString("N")[..8];
        var minute = new Notification { UserId = 1, Title = mark, RelatedType = "Minute", RelatedId = 5 };
        var other = new Notification { UserId = 1, Title = mark, RelatedType = "Other", RelatedId = 6 };
        db.Notifications.AddRange(minute, other);
        await db.SaveChangesAsync();
        try
        {
            await db.Database.OpenConnectionAsync();
            async Task<object?> Related(int id)
            {
                await using var command = db.Database.GetDbConnection().CreateCommand();
                command.CommandText = $"SELECT {RecordSql.Column(type, "related")} FROM {RecordSql.Quoted(type.Key)} WHERE {RecordSql.Column(type, "id")} = {id.ToString(CultureInfo.InvariantCulture)};";
                return await command.ExecuteScalarAsync();
            }
            Assert.Equal("desk.minute/5", await Related(minute.NotificationId));
            Assert.Equal(DBNull.Value, await Related(other.NotificationId));   // a type value no target names reads empty
        }
        finally
        {
            db.Notifications.RemoveRange(minute, other);
            await db.SaveChangesAsync();
        }
    }

    // SCRUM-1302 (A7): a writable adoption of an entity the catalog does not write, every system column mapped (KpiTarget: IsActive, CreatedDate, CreatedBy, ModifiedDate, ModifiedBy)
    private const string Kpi = """
        { "adopt": { "entity": "KpiTarget", "columns": { "key": "KpiKey", "target": "TargetValue", "warn": "WarnValue" },
                     "system": { "is-active": "IsActive", "created-at": "CreatedDate", "created-by": "CreatedBy", "updated-at": "ModifiedDate", "updated-by": "ModifiedBy" }, "write": true },
          "titleField": "key",
          "fields": [
            { "slug": "key", "type": "text", "maxLength": 60, "required": true, "title": { "fa": "کلید", "en": "Key" } },
            { "slug": "target", "type": "decimal", "precision": 18, "scale": 4, "required": true, "title": { "fa": "هدف", "en": "Target" } },
            { "slug": "warn", "type": "decimal", "precision": 18, "scale": 4, "title": { "fa": "هشدار", "en": "Warning" } } ] }
        """;

    private sealed class Store(params PublishedDefinition[] definitions) : IDefinitionStore
    {
        public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult(definitions.FirstOrDefault(d => d.Kind == kind && d.Key == key));
        public Task<IReadOnlyList<PublishedDefinition>> ListPublishedAsync(string kind, string appKey = "core", CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<PublishedDefinition>>(definitions.Where(d => d.Kind == kind).ToList());
    }

    private sealed class Access : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
    }

    /// <summary>SCRUM-1446: the columns hold four decimals; a definition that leaves the size out (18 and 2) rounds no value on the way to them.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_record_engine_writes_a_writable_adoption(bool sizeWritten)
    {
        var definition = sizeWritten ? Kpi : Kpi.Replace(" \"precision\": 18, \"scale\": 4,", "", StringComparison.Ordinal);
        var catalog = new EntityCatalog().Add<KpiTarget>("KpiTargetId", b => b.Read("Kpi.Read").Readable("KpiKey", "TargetValue", "WarnValue", "IsActive", "CreatedDate"));
        Assert.Empty(new ModelDefinitionKind(catalog).Validate(definition, new DefinitionLimits()));
        var module = "qa" + Guid.NewGuid().ToString("N")[..12];
        var key = Slug.Address(module, "kpi");
        await using var services = new ServiceCollection()
            .AddScoped(_ => PemsDbContextFactory.CreateSqlServerOrThrow())
            .AddSingleton<IDefinitionStore>(new Store(new PublishedDefinition(SlugKinds.Model, key, "core", 1, definition, "h-kpi", """{ "fa": "هدف شاخص", "en": "KPI target" }""")))
            .AddSingleton<IDefinitionAccess>(new Access())
            .AddScoped<RecordTypeRegistry>()
            .AddScoped<PEMS.Application.Interfaces.IRichTextSanitizerService, PEMS.Persistence.Services.RichTextSanitizerService>()
            .BuildServiceProvider();
        var scopes = services.GetRequiredService<IServiceScopeFactory>();
        await using var db = PemsDbContextFactory.CreateSqlServerOrThrow();
        Assert.Empty(ModelAdoptions.Register(ModelRecords.Parse(module, "kpi", definition), catalog, db.Model));
        var kpiKey = "qa_" + Guid.NewGuid().ToString("N")[..12];
        int? id = null;
        try
        {
            var created = await new RecordCreateAction(scopes).ExecuteAsync(new ActionInvocation(new Dictionary<string, string?> { ["key"] = kpiKey, ["target"] = "12.345", ["warn"] = null }, "en", ["Tester"], "tester",
                new JsonObject { ["recordType"] = key, ["map"] = new JsonObject { ["key"] = "key", ["target"] = "target", ["warn"] = "warn" } }), CancellationToken.None);
            Assert.True(created.Ok);
            id = int.Parse(created.Returned!["id"]!, CultureInfo.InvariantCulture);
            var row = await db.Set<KpiTarget>().AsNoTracking().SingleAsync(k => k.KpiTargetId == id);
            Assert.Equal((kpiKey, 12.345m, true, "tester"), (row.KpiKey, row.TargetValue, row.IsActive, row.CreatedBy));   // active and stamped by the engine
            Assert.InRange((DateTime.Now - row.CreatedDate).TotalMinutes, -1, 5);   // SCRUM-1250: local time, as the entity's own services stamp it
            Assert.Null(row.ModifiedDate);

            var updated = await new RecordUpdateAction(scopes).ExecuteAsync(new ActionInvocation(new Dictionary<string, string?> { ["id"] = id.Value.ToString(CultureInfo.InvariantCulture), ["target"] = "15.678" }, "en", ["Tester"], "tester",
                new JsonObject { ["recordType"] = key, ["map"] = new JsonObject { ["target"] = "target" } }), CancellationToken.None);
            Assert.True(updated.Ok);
            row = await db.Set<KpiTarget>().AsNoTracking().SingleAsync(k => k.KpiTargetId == id);
            Assert.Equal((15.678m, "tester", kpiKey), (row.TargetValue, row.ModifiedBy, row.KpiKey));
            Assert.InRange((DateTime.Now - row.ModifiedDate!.Value).TotalMinutes, -1, 5);

            // SCRUM-1250: the audit rows carry the entity's name and its property names, so they continue its old history
            var entityKey = id.Value.ToString(CultureInfo.InvariantCulture);
            var audit = await db.AuditLogs.AsNoTracking().Where(a => a.EntityName == nameof(KpiTarget) && a.EntityKeyValue == entityKey).OrderBy(a => a.AuditLogId).ToListAsync();
            Assert.Equal([("Insert", "tester"), ("Update", "tester")], audit.Select(a => (a.Action, a.UserName!)));
            Assert.StartsWith("TargetValue: 12.3450 -> 15.678 | ModifiedDate: null -> ", audit[1].ChangedFieldsSummary, StringComparison.Ordinal);
            Assert.EndsWith("ModifiedBy: null -> tester", audit[1].ChangedFieldsSummary, StringComparison.Ordinal);
        }
        finally
        {
            if (id is int made)
            {
                await db.Set<KpiTarget>().Where(k => k.KpiTargetId == made).ExecuteDeleteAsync();
                var madeKey = made.ToString(CultureInfo.InvariantCulture);
                await db.AuditLogs.Where(a => a.EntityName == nameof(KpiTarget) && a.EntityKeyValue == madeKey).ExecuteDeleteAsync();
            }
        }
    }

    // SCRUM-1250 (wave 3): a write that names no user (a flow effect, a job, an import) is stamped by the system actor, never by an empty name: created-by, updated-by and the audit row
    [Fact]
    public async Task A_write_without_a_user_is_stamped_by_the_system_actor()
    {
        var catalog = new EntityCatalog().Add<KpiTarget>("KpiTargetId", b => b.Read("Kpi.Read").Readable("KpiKey", "TargetValue", "WarnValue", "IsActive", "CreatedDate"));
        var module = "qa" + Guid.NewGuid().ToString("N")[..12];
        var key = Slug.Address(module, "kpi");
        await using var services = new ServiceCollection()
            .AddScoped(_ => PemsDbContextFactory.CreateSqlServerOrThrow())
            .AddSingleton<IDefinitionStore>(new Store(new PublishedDefinition(SlugKinds.Model, key, "core", 1, Kpi, "h-kpi", """{ "fa": "هدف شاخص", "en": "KPI target" }""")))
            .AddSingleton<IDefinitionAccess>(new Access())
            .AddScoped<RecordTypeRegistry>()
            .AddScoped<PEMS.Application.Interfaces.IRichTextSanitizerService, PEMS.Persistence.Services.RichTextSanitizerService>()
            .BuildServiceProvider();
        var scopes = services.GetRequiredService<IServiceScopeFactory>();
        await using var db = PemsDbContextFactory.CreateSqlServerOrThrow();
        Assert.Empty(ModelAdoptions.Register(ModelRecords.Parse(module, "kpi", Kpi), catalog, db.Model));
        var kpiKey = "qa_" + Guid.NewGuid().ToString("N")[..12];
        int? id = null;
        try
        {
            var created = await new RecordCreateAction(scopes).ExecuteAsync(new ActionInvocation(new Dictionary<string, string?> { ["key"] = kpiKey, ["target"] = "1", ["warn"] = null }, "en", ["Tester"], null,
                new JsonObject { ["recordType"] = key, ["map"] = new JsonObject { ["key"] = "key", ["target"] = "target", ["warn"] = "warn" } }), CancellationToken.None);
            Assert.True(created.Ok);
            id = int.Parse(created.Returned!["id"]!, CultureInfo.InvariantCulture);
            Assert.Equal(PEMS.Application.Common.ActorName.System, (await db.Set<KpiTarget>().AsNoTracking().SingleAsync(k => k.KpiTargetId == id)).CreatedBy);
            var updated = await new RecordUpdateAction(scopes).ExecuteAsync(new ActionInvocation(new Dictionary<string, string?> { ["id"] = id.Value.ToString(CultureInfo.InvariantCulture), ["target"] = "2" }, "en", ["Tester"], null,
                new JsonObject { ["recordType"] = key, ["map"] = new JsonObject { ["target"] = "target" } }), CancellationToken.None);
            Assert.True(updated.Ok);
            Assert.Equal(PEMS.Application.Common.ActorName.System, (await db.Set<KpiTarget>().AsNoTracking().SingleAsync(k => k.KpiTargetId == id)).ModifiedBy);
            var entityKey = id.Value.ToString(CultureInfo.InvariantCulture);
            Assert.All(await db.AuditLogs.AsNoTracking().Where(a => a.EntityName == nameof(KpiTarget) && a.EntityKeyValue == entityKey).Select(a => a.UserName).ToListAsync(), u => Assert.Equal("system", u));
        }
        finally
        {
            if (id is int made)
            {
                await db.Set<KpiTarget>().Where(k => k.KpiTargetId == made).ExecuteDeleteAsync();
                var madeKey = made.ToString(CultureInfo.InvariantCulture);
                await db.AuditLogs.Where(a => a.EntityName == nameof(KpiTarget) && a.EntityKeyValue == madeKey).ExecuteDeleteAsync();
            }
        }
    }

    // SCRUM-1311: an update with an expected version checks the adopted table's mapped row version; without a mapped one the update without a version works and one with a version is stale
    [Fact]
    public async Task An_adopted_row_is_updated_with_and_without_a_mapped_version_column()
    {
        var catalog = new EntityCatalog().Add<KpiTarget>("KpiTargetId", b => b.Read("Kpi.Read").Readable("KpiKey", "TargetValue", "WarnValue", "IsActive", "CreatedDate"));
        var versionedPayload = Kpi.Replace("\"updated-by\": \"ModifiedBy\" }", "\"updated-by\": \"ModifiedBy\", \"row-version\": \"RowVersion\" }", StringComparison.Ordinal);
        Assert.Empty(new ModelDefinitionKind(catalog).Validate(versionedPayload, new DefinitionLimits()));
        var module = "qa" + Guid.NewGuid().ToString("N")[..12];
        await using var services = new ServiceCollection()
            .AddScoped(_ => PemsDbContextFactory.CreateSqlServerOrThrow())
            .AddSingleton<IDefinitionStore>(new Store(
                new PublishedDefinition(SlugKinds.Model, Slug.Address(module, "kpi"), "core", 1, Kpi, "h-kpi", """{ "fa": "هدف شاخص", "en": "KPI target" }"""),
                new PublishedDefinition(SlugKinds.Model, Slug.Address(module, "kpiv"), "core", 1, versionedPayload, "h-kpiv", """{ "fa": "هدف شاخص", "en": "KPI target" }""")))
            .AddSingleton<IDefinitionAccess>(new Access())
            .AddScoped<RecordTypeRegistry>()
            .AddScoped<PEMS.Application.Interfaces.IRichTextSanitizerService, PEMS.Persistence.Services.RichTextSanitizerService>()
            .BuildServiceProvider();
        await using var db = PemsDbContextFactory.CreateSqlServerOrThrow();
        var plain = ModelRecords.Parse(module, "kpi", Kpi);
        var versioned = ModelRecords.Parse(module, "kpiv", versionedPayload);
        Assert.Empty(ModelAdoptions.Register(plain, catalog, db.Model));
        Assert.Empty(ModelAdoptions.Register(versioned, catalog, db.Model));
        var kpiKey = "qa_" + Guid.NewGuid().ToString("N")[..12];
        var row = new KpiTarget { KpiKey = kpiKey, TargetValue = 10m, IsActive = true, CreatedBy = "tester" };
        db.Set<KpiTarget>().Add(row);
        await db.SaveChangesAsync();
        var id = row.KpiTargetId;
        try
        {
            using var scope = services.CreateScope();
            Dictionary<string, object?> Current() => new(StringComparer.Ordinal) { ["key"] = kpiKey, ["target"] = 10m, ["warn"] = null };
            async Task<string> VersionNow() => Convert.ToHexString((await db.Set<KpiTarget>().AsNoTracking().SingleAsync(k => k.KpiTargetId == id)).RowVersion!);
            async Task<ActionOutcome?> Update(RecordType type, decimal target, string? version)
                => await RecordWrites.UpdateAsync(scope.ServiceProvider, scope.ServiceProvider.GetRequiredService<PEMS.Persistence.Context.PEMSDbContext>(), type, id, Current(),
                    new Dictionary<string, object?>(StringComparer.Ordinal) { ["target"] = target }, "tester", CancellationToken.None, null, version);

            // mapped: the current version writes, the old one is refused as stale and writes nothing
            var before = await VersionNow();
            Assert.Null(await Update(versioned, 11m, before));
            var stale = await Update(versioned, 12m, before);
            Assert.False(stale!.Ok);
            Assert.Equal(11m, (await db.Set<KpiTarget>().AsNoTracking().SingleAsync(k => k.KpiTargetId == id)).TargetValue);
            // not mapped: without a version it writes as before; with one it is refused as stale, not a SQL error
            Assert.Null(await Update(plain, 13m, null));
            Assert.False((await Update(plain, 14m, await VersionNow()))!.Ok);
            Assert.Equal(13m, (await db.Set<KpiTarget>().AsNoTracking().SingleAsync(k => k.KpiTargetId == id)).TargetValue);
        }
        finally
        {
            await db.Set<KpiTarget>().Where(k => k.KpiTargetId == id).ExecuteDeleteAsync();
        }
    }
}
