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
/// SCRUM-767, heavy: the whole way of one edit on a throwaway SQL Server database, for each kind of container: edit by the key of its part, validate, check the change set, publish, the store serves it,
/// undo, the store serves the old one, publish again, export. With the product's own admin tables, change sets, schema applier and execution strategy (EnableRetryOnFailure). Written now, run with
/// the heavy tier. Synthetic data only.
/// </summary>
public sealed class ChangeSetPublishSqlTests
{
    private const string User = HeldMemberWorld.User;

    /// <summary>What follows a publish in the product runs on its own connection: inside the transaction of a set it would wait for ever.</summary>
    private sealed class OutsideTheSet : IDefinitionsChanged
    {
        public Task ChangedAsync(IReadOnlyList<ChangedDefinition> changed, string actor, CancellationToken ct = default)
        {
            Assert.Null(DefinitionPublishScope.Current);
            return Task.CompletedTask;
        }
    }

    private sealed record Request(PEMSDbContext Db, DefinitionStore Store, DefinitionService Definitions, ChangeSetService Sets, DefinitionWorkbench Workbench, DefinitionDesigner Designer)
        : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }

    private static Request New(DisposableSqlDatabase sql, IMemoryCache cache, IDefinitionsChanged follows)
    {
        var db = sql.NewContext();
        var store = new DefinitionStore(db, cache);
        var services = new ServiceCollection().AddSingleton(db).AddSingleton(store).AddSingleton<IDefinitionStore>(store).AddSingleton(follows).BuildServiceProvider();
        var definitions = new DefinitionService(db, HeldMemberWorld.Kinds, new DefinitionLimits(), store, [new ModelSchemaOnPublish(services)], [new ChangeSetTracker(db)],
            changed: [follows]);
        var impact = new DefinitionImpactService(db, HeldMemberWorld.Kinds);
        var sets = new ChangeSetService(services, db, definitions, impact, store, NullLogger<ChangeSetService>.Instance);
        var workbench = new DefinitionWorkbench(definitions, impact, null, sets);
        return new Request(db, store, definitions, sets, workbench, new DefinitionDesigner(definitions, new NoTypeChanges()));
    }

    private static async Task<(DisposableSqlDatabase Sql, IMemoryCache Cache, OutsideTheSet Follows)> ShippedAsync()
    {
        var sql = await DisposableSqlDatabase.CreateAsync();
        var (cache, follows) = (new MemoryCache(new MemoryCacheOptions()), new OutsideTheSet());
        await using var r = New(sql, cache, follows);
        await r.Db.Database.ExecuteSqlRawAsync(ModelSql.EnsureSchema("admin"));
        foreach (var table in AdminModule.ShippedModels().Select(ModelTable.From).OfType<ModelTable>())
            if (await sql.ScalarIntAsync("SELECT COUNT(*) FROM sys.tables WHERE [name] = @n AND SCHEMA_NAME([schema_id]) = N'admin'", ("@n", table.Slug)) == 0)
                await r.Db.Database.ExecuteSqlRawAsync(ModelSql.CreateTable(table));
        var shipped = await r.Definitions.ShipAsync(HeldMemberWorld.Package(), "system");
        Assert.True(shipped.Ok, string.Join(" | ", shipped.Problems));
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
    [InlineData("model", "desk.task", "model", "desk.task", "/fields/0/title")]
    [InlineData("module", "desk", "form", "desk.new", "/fields/0/label")]
    [InlineData("flow", "desk.item", "workflow", "desk.item", "/statuses/0/label")]
    public async Task A_container_is_published_undone_and_published_again_through_its_change_set(string kind, string key, string partKind, string partKey, string pointer)
    {
        var (sql, cache, follows) = await ShippedAsync();
        await using var _ = sql;
        var reference = $"core:{partKind}:{partKey}";
        var before = await ServedAsync(sql, cache, follows, partKind, partKey);

        int set;
        await using (var r = New(sql, cache, follows))
        {
            var edited = await r.Designer.SetTextAsync(reference, pointer, "Edited", "ویرایش‌شده", User);
            Assert.True(edited.Success, edited.Error);
            var valid = await r.Workbench.ValidateAsync(reference, User);
            Assert.True(valid.Success, valid.Error);
            set = await ChangeSetTables.OpenSetOfAsync(r.Db, User, default);
            var check = await r.Sets.CheckAsync(set);
            Assert.Empty(check!.Findings.Where(f => f.Severity == ChangeSetSeverities.Blocked).Select(f => f.Item + ": " + f.Message.En));
            var published = await r.Sets.PublishAsync(set, User);
            Assert.True(published.Ok, published.Message.En);
        }
        Assert.Contains("Edited", await ServedAsync(sql, cache, follows, partKind, partKey));
        Assert.Equal(1, await sql.ScalarIntAsync("SELECT COUNT(*) FROM [dbo].[DefinitionVersions] v INNER JOIN [dbo].[Definitions] d ON d.[DefinitionId] = v.[DefinitionId] WHERE d.[Kind] = @k AND v.[ChangeSetId] = @set AND v.[Status] = 2 AND v.[VersionNumber] = 2", ("@k", kind), ("@set", set)));

        await using (var r = New(sql, cache, follows))
        {
            var undone = await r.Sets.UndoAsync(set, User);
            Assert.True(undone.Ok, undone.Message.En);
        }
        Assert.Equal(before, await ServedAsync(sql, cache, follows, partKind, partKey));

        await using (var r = New(sql, cache, follows))
        {
            Assert.True((await r.Designer.SetTextAsync(reference, pointer, "Again", "دوباره", User)).Success);
            var published = await r.Workbench.PublishAsync(reference, User);   // one definition on its own goes through its change set too
            Assert.True(published.Success, published.Error);
        }
        Assert.Contains("Again", await ServedAsync(sql, cache, follows, partKind, partKey));

        await using var reader = New(sql, cache, follows);
        var row = (await reader.Definitions.FindAsync("core", kind, key))!;
        Assert.Contains("Again", Assert.Single((await reader.Definitions.ExportAsync(row.Id, null)).Value!.Items).PayloadJson);
    }

}
