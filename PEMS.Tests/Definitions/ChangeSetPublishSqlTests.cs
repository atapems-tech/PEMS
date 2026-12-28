using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-767, heavy: the whole way of one edit on a throwaway SQL Server database, for each kind of container: edit by the old key, validate, check the change set, publish, the store serves it,
/// undo, the store serves the old one, publish again, export. With the product's own admin tables, change sets, schema applier and execution strategy (EnableRetryOnFailure). Written now, run with
/// the heavy tier. Synthetic data only.
/// </summary>
public sealed class ChangeSetPublishSqlTests
{
    private const string User = HeldMemberWorld.User;

    /// <summary>What follows a publish in the product, here only the tables of the record types, on its own connection as the product does it: it would wait for ever inside the transaction of a set.</summary>
    private sealed class RecordTables(DisposableSqlDatabase sql) : IDefinitionsChanged
    {
        public int Runs { get; private set; }

        public async Task ChangedAsync(IReadOnlyList<ChangedDefinition> changed, string actor, CancellationToken ct = default)
        {
            Assert.Null(DefinitionPublishScope.Current);
            if (changed.All(c => c.Kind != "record-type")) return;
            Runs++;
            await using var db = sql.NewContext();
            var store = new DefinitionStore(db, new MemoryCache(new MemoryCacheOptions()));
            var services = new ServiceCollection().AddSingleton(db).AddSingleton(store).AddSingleton<IDefinitionStore>(store).BuildServiceProvider();
            Assert.Empty(await RecordSchemaApplier.ApplyAsync(services, ct));
        }
    }

    private sealed record Request(PEMSDbContext Db, DefinitionStore Store, DefinitionService Definitions, ChangeSetService Sets, DefinitionWorkbench Workbench, DefinitionDesigner Designer, IServiceProvider Services)
        : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }

    private static Request New(DisposableSqlDatabase sql, IMemoryCache cache, IDefinitionsChanged follows)
    {
        var db = sql.NewContext();
        var store = new DefinitionStore(db, cache);
        var services = new ServiceCollection().AddSingleton(db).AddSingleton(store).AddSingleton<IDefinitionStore>(store).AddSingleton(follows).BuildServiceProvider();
        var definitions = new DefinitionService(db, HeldMemberWorld.Kinds, new DefinitionLimits(), store, [new AdminDefinitionWriter(db, store), new ModelSchemaOnPublish(services)], [new ChangeSetDraftTracker(db)],
            changed: [follows]);
        var impact = new DefinitionImpactService(db, HeldMemberWorld.Kinds);
        var sets = new ChangeSetService(services, db, definitions, impact, store, NullLogger<ChangeSetService>.Instance);
        var workbench = new DefinitionWorkbench(definitions, impact, null, sets);
        return new Request(db, store, definitions, sets, workbench, new DefinitionDesigner(definitions, workbench), services);
    }

    private static async Task<(DisposableSqlDatabase Sql, IMemoryCache Cache, RecordTables Follows)> ShippedAsync()
    {
        var sql = await DisposableSqlDatabase.CreateAsync();
        var (cache, follows) = (new MemoryCache(new MemoryCacheOptions()), new RecordTables(sql));
        await using var r = New(sql, cache, follows);
        await r.Db.Database.ExecuteSqlRawAsync(ModelSql.EnsureSchema("admin"));
        foreach (var table in AdminModule.ShippedModels().Select(ModelTable.From).OfType<ModelTable>())
            if (await sql.ScalarIntAsync("SELECT COUNT(*) FROM sys.tables WHERE [name] = @n AND SCHEMA_NAME([schema_id]) = N'admin'", ("@n", table.Slug)) == 0)
                await r.Db.Database.ExecuteSqlRawAsync(ModelSql.CreateTable(table));
        var shipped = await r.Definitions.ShipAsync(HeldMemberWorld.Package(), "system");
        Assert.True(shipped.Ok, string.Join(" | ", shipped.Problems));
        Assert.Empty(await AdminDefinitionSync.SyncAsync(r.Services));
        Assert.Empty(await RecordSchemaApplier.ApplyAsync(r.Services));
        return (sql, cache, follows);
    }

    private static async Task<string> ServedAsync(DisposableSqlDatabase sql, IMemoryCache cache, IDefinitionsChanged follows, string kind, string key)
    {
        await using var r = New(sql, cache, follows);
        return (await r.Store.GetPublishedAsync(kind, key))!.PayloadJson;
    }

    [Fact]
    public async Task One_of_several_drafts_is_published_alone_and_the_others_stay_drafts()
    {
        var (sql, cache, follows) = await ShippedAsync();
        await using var _ = sql;
        const string Task = "core:model:desk.task", Board = "core:form:board.new";
        await using var r = New(sql, cache, follows);
        Assert.True((await r.Designer.SetTextAsync(Task, "/fields/0/title", "Edited", "ویرایش‌شده", User)).Success);
        Assert.True((await r.Designer.SetTextAsync(Board, "/fields/0/label", "Waiting", "منتظر", User)).Success);
        var set = await ChangeSetTables.OpenSetOfAsync(r.Db, User, default);
        Assert.Equal(2, (await ChangeSetTables.ItemsAsync(r.Db, set, default)).Count);

        var published = await r.Workbench.PublishAsync(Task, User);

        Assert.True(published.Success, published.Error);
        Assert.Contains("Edited", await ServedAsync(sql, cache, follows, "model", "desk.task"));
        Assert.DoesNotContain("Waiting", await ServedAsync(sql, cache, follows, "form", "board.new"));
        Assert.Equal("screen", Assert.Single(await ChangeSetTables.ItemsAsync(r.Db, set, default)).Kind);
        Assert.Equal(set, await ChangeSetTables.OpenSetOfAsync(r.Db, User, default));   // the next edit joins the set of before

        Assert.True((await r.Designer.SetValueAsync(Board, "/fields/0/type", "\"no-such-type\"", User)).Success);
        Assert.True((await r.Designer.SetTextAsync(Task, "/fields/0/title", "Again", "دوباره", User)).Success);
        var refused = await r.Workbench.PublishAsync(Board, User);
        Assert.False(refused.Success);
        Assert.Equal(2, (await ChangeSetTables.ItemsAsync(r.Db, set, default)).Count);   // it could not go alone: back with the others
    }

    [Theory]
    [InlineData("screen", "desk.board", "form", "board.new", "/fields/0/label")]
    [InlineData("model", "desk.item", "record-type", "desk-item", "/fields/0/title")]
    [InlineData("model", "desk.task", "model", "desk.task", "/fields/0/title")]
    [InlineData("module", "desk", "form", "desk.new", "/fields/0/label")]
    public async Task A_container_is_published_undone_and_published_again_through_its_change_set(string kind, string key, string oldKind, string oldKey, string pointer)
    {
        var (sql, cache, follows) = await ShippedAsync();
        await using var _ = sql;
        var reference = $"core:{oldKind}:{oldKey}";
        var before = await ServedAsync(sql, cache, follows, oldKind, oldKey);

        int set;
        await using (var r = New(sql, cache, follows))
        {
            var edited = await r.Designer.SetTextAsync(reference, pointer, "Edited", "ویرایش‌شده", User);
            Assert.True(edited.Success, edited.Error);
            if (oldKind == "record-type")
            {
                var added = await r.Designer.SetValueAsync(reference, "/fields",
                    """[{"name":"name","type":"text","maxLength":80,"title":{"en":"Edited","fa":"ویرایش‌شده"}},{"name":"note","type":"text","maxLength":60,"title":{"en":"Note","fa":"یادداشت"}}]""", User);
                Assert.True(added.Success, added.Error);
            }
            var valid = await r.Workbench.ValidateAsync(reference, User);
            Assert.True(valid.Success, valid.Error);
            set = await ChangeSetTables.OpenSetOfAsync(r.Db, User, default);
            var check = await r.Sets.CheckAsync(set);
            Assert.Empty(check!.Findings.Where(f => f.Severity == ChangeSetSeverities.Blocked).Select(f => f.Item + ": " + f.Message.En));
            var published = await r.Sets.PublishAsync(set, User);
            Assert.True(published.Ok, published.Message.En);
        }
        Assert.Contains("Edited", await ServedAsync(sql, cache, follows, oldKind, oldKey));
        Assert.Equal(1, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [admin].[definition-version] WHERE [kind] = @k AND [module] = N'desk' AND [status] = N'published' AND [version] = 2", ("@k", kind)));
        // a container that is not served as itself has its history only: a row in its kind's table would be served
        if (reference != "core:model:desk.task")
            Assert.Equal(0, await sql.ScalarIntAsync($"SELECT COUNT(*) FROM [admin].[{kind}] WHERE [module] = N'desk' AND [slug] = @s AND [is-active] = 1", ("@s", key[(key.IndexOf('.') + 1)..])));
        if (oldKind == "record-type")
        {
            Assert.Equal(1, follows.Runs);
            Assert.Equal(1, await sql.ScalarIntAsync("SELECT COUNT(*) FROM sys.columns WHERE [object_id] = OBJECT_ID(@t) AND [name] = N'note'", ("@t", RecordSql.Schema + "." + RecordSql.TableName("desk-item"))));
        }
        else Assert.Equal(0, follows.Runs);

        await using (var r = New(sql, cache, follows))
        {
            var undone = await r.Sets.UndoAsync(set, User);
            Assert.True(undone.Ok, undone.Message.En);
        }
        Assert.Equal(before, await ServedAsync(sql, cache, follows, oldKind, oldKey));

        await using (var r = New(sql, cache, follows))
        {
            Assert.True((await r.Designer.SetTextAsync(reference, pointer, "Again", "دوباره", User)).Success);
            var published = await r.Workbench.PublishAsync(reference, User);   // one definition on its own goes through its change set too
            Assert.True(published.Success, published.Error);
        }
        Assert.Contains("Again", await ServedAsync(sql, cache, follows, oldKind, oldKey));

        await using var reader = New(sql, cache, follows);
        var held = (await reader.Definitions.HolderAsync("core", oldKind, oldKey))!;
        var exported = await reader.Definitions.ExportHeldAsync(held, null);
        Assert.Contains("Again", Assert.Single(exported.Value!.Items).PayloadJson);
        var row = (await reader.Definitions.FindAsync("core", kind, key))!;
        Assert.Contains("Again", Assert.Single((await reader.Definitions.ExportAsync(row.Id, null)).Value!.Items).PayloadJson);
    }

    [Fact]
    public async Task A_flow_is_published_on_its_own_and_rolled_back()
    {
        var (sql, cache, follows) = await ShippedAsync();
        await using var _ = sql;
        const string reference = "core:workflow:desk-item-flow";
        var before = await ServedAsync(sql, cache, follows, "workflow", "desk-item-flow");
        await using (var r = New(sql, cache, follows))
        {
            Assert.True((await r.Designer.SetTextAsync(reference, "/stages/0/label", "Edited", "ویرایش‌شده", User)).Success);
            Assert.True((await r.Workbench.ValidateAsync(reference, User)).Success);
            Assert.Equal(0, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [admin].[change-set]"));   // a flow is outside the change sets
            var published = await r.Workbench.PublishAsync(reference, User);
            Assert.True(published.Success, published.Error);
        }
        Assert.Contains("Edited", await ServedAsync(sql, cache, follows, "workflow", "desk-item-flow"));
        await using (var r = New(sql, cache, follows))
        {
            var back = await r.Workbench.RollbackAsync(reference, 1, User);
            Assert.True(back.Success, back.Error);
        }
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(before), JsonNode.Parse(await ServedAsync(sql, cache, follows, "workflow", "desk-item-flow"))));
    }
}
