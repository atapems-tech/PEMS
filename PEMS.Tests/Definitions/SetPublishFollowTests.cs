using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Initialization;
using PEMS.Persistence.Services;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-767: what follows a publish is told once, with the definitions that really changed, after a change set committed; not inside its transaction and not when it failed; and a set that failed
/// leaves nothing in the definition cache. Over an in-memory database: its rollback is stood in for by the test, the SQL Server path is in <see cref="ChangeSetPublishSqlTests"/>.
/// </summary>
public sealed class SetPublishFollowTests
{
    private const string User = HeldMemberWorld.User;
    private const string NewForm = "core:form:desk.new", Label = "/fields/0/label";

    private sealed class Told : IDefinitionsChanged
    {
        public List<(string Names, bool InScope)> Calls { get; } = [];

        public Task ChangedAsync(IReadOnlyList<ChangedDefinition> changed, string actor, CancellationToken ct = default)
        {
            Calls.Add((string.Join(", ", changed.Select(c => c.Kind + " " + c.Key)), DefinitionPublishScope.Current is not null));
            return Task.CompletedTask;
        }
    }

    private static ChangeSetService Sets(HeldMemberWorld.Request r, params IDefinitionsChanged[] told)
    {
        var services = new ServiceCollection();
        foreach (var t in told) services.AddSingleton(t);
        return new ChangeSetService(services.BuildServiceProvider(), r.Db, r.Definitions, r.Impact, r.Store, NullLogger<ChangeSetService>.Instance);
    }

    private static ChangeSetItem Module() => ShippedPackageWorld.Item("module", "desk");

    private static async Task GrantAsync(HeldMemberWorld.Request r, string action)
    {
        var done = await r.Designer.SetScalarAsync("core:permission-set:desk", "/grants/0/action", action, "text", User);
        Assert.True(done.Success, done.Error);
    }

    [Fact]
    public async Task A_published_set_tells_what_changed_once_after_its_transaction()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        var (told, direct) = (new Told(), new Told());
        var r = world.New(direct);   // the definition service tells nothing while a set runs
        Assert.True((await r.Designer.SetTextAsync(NewForm, Label, "Mine", "من", User)).Success);
        await GrantAsync(r, "Edit");
        var inside = -1;
        var failure = await Sets(r, told).InTransactionAsync(7, User, async (scope, _, changed) =>
        {
            Assert.Same(scope, DefinitionPublishScope.Current);
            var refused = await Sets(r).PublishDraftsAsync([Module()], User, scope, changed);
            inside = told.Calls.Count;
            return refused;
        }, CancellationToken.None);
        Assert.Null(failure);
        Assert.Equal(0, inside);
        var (names, inScope) = Assert.Single(told.Calls);
        Assert.Contains("permission-set desk", names);
        Assert.Contains("form desk.new", names);
        Assert.DoesNotContain("desk.edit", names);
        Assert.False(inScope);
        Assert.Empty(direct.Calls);
        Assert.Contains("Mine", (await world.New().Store.GetPublishedAsync("form", "desk.new"))!.PayloadJson);
    }

    [Fact]
    public async Task A_set_that_failed_tells_nothing()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        var told = new Told();
        var r = world.New();
        await GrantAsync(r, "Edit");
        var refused = await Sets(r, told).InTransactionAsync(7, User, async (scope, _, changed) =>
        {
            Assert.Null(await Sets(r).PublishDraftsAsync([Module()], User, scope, changed));
            return ChangeSetOutcome.Refused(new ChangeSetText("The schema failed.", "ساختار ناموفق بود."));
        }, CancellationToken.None);
        Assert.False(refused!.Ok);
        var thrown = await Sets(r, told).InTransactionAsync(8, User, (_, _, changed) => throw new InvalidOperationException("broken"), CancellationToken.None);
        Assert.Contains("Nothing was changed", thrown!.Message.En);   // the cause is in the log, not on the screen
        Assert.DoesNotContain("broken", thrown.Message.En);
        Assert.Empty(told.Calls);
    }

    [Fact]
    public async Task A_set_leaves_nothing_in_the_cache_that_it_read_while_it_ran()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        var r = world.New();
        Assert.Contains("New", (await r.Store.GetPublishedAsync("form", "desk.new"))!.PayloadJson);
        Assert.NotNull(await r.Store.GetPublishedAsync("form", "board.new"));
        // the database goes another way under the same stamps, as after a rollback whose stamps the next publish gives again
        foreach (var row in await r.Db.Definitions.Include(d => d.PublishedVersion).Where(d => d.Key == "desk" || d.Key == "desk.board").ToListAsync())
            row.PublishedVersion!.PayloadJson = row.PublishedVersion.PayloadJson.Replace("\"New\"", "\"After\"", StringComparison.Ordinal);
        await r.Db.SaveChangesAsync();
        Assert.Contains("New", (await world.New().Store.GetPublishedAsync("form", "desk.new"))!.PayloadJson);   // still the cached one
        Assert.NotNull(await Sets(r).InTransactionAsync(7, User, (_, _, _) => Task.FromResult<ChangeSetOutcome?>(ChangeSetOutcome.Refused(new ChangeSetText("No.", "نه."))), CancellationToken.None));
        Assert.Contains("After", (await world.New().Store.GetPublishedAsync("form", "desk.new"))!.PayloadJson);
        Assert.Contains("After", (await world.New().Store.GetPublishedAsync("form", "board.new"))!.PayloadJson);   // also a container that is not in the set
        Assert.Contains(await world.New().Store.ListPublishedAsync("form"), f => f.Key == "board.new" && f.PayloadJson.Contains("After", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_publish_of_its_own_tells_it_once_and_a_rollback_too()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        var told = new Told();
        Assert.True((await world.New().Designer.SetTextAsync(NewForm, Label, "Mine", "من", User)).Success);
        Assert.True((await world.New(told).Workbench.PublishAsync(NewForm, User)).Success);
        Assert.Equal(("form desk.new", false), Assert.Single(told.Calls));
        Assert.True((await world.New(told).Workbench.RollbackAsync(NewForm, 1, User)).Success);
        Assert.Equal(new[] { "form desk.new", "form desk.new" }, told.Calls.Select(c => c.Names));

        // a row of its own (a menu) is told as itself
        var r = world.New(told);
        var menu = await r.Definitions.CreateAsync(new CreateDefinition("menu", "side", "core", """{"en":"Side","fa":"کنار"}""", null, """{"items":[]}""", "first"), User);
        Assert.True(menu.Success, menu.Code);
        Assert.True((await r.Workbench.PublishAsync("core:menu:side", User)).Success);
        Assert.Equal("menu side", told.Calls[^1].Names);
    }

    private sealed class CountedScopes : IServiceScopeFactory, ILogger<ModuleDataOnPublish>
    {
        public int Made { get; private set; }
        public int Errors { get; private set; }

        public IServiceScope CreateScope() { Made++; throw new InvalidOperationException("no database here"); }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter) { if (level == LogLevel.Error) Errors++; }
    }

    [Theory]
    [InlineData(0, "form", "action")]                                      // a label of a form: the module data does not run (SCRUM-1250: a page runs the sidebar sync now)
    [InlineData(1, "form", "page")]                                        // SCRUM-1250 (X1): a page titles the links that name none
    [InlineData(1, "module", "model")]                                     // SCRUM-1250 (X1): a module (switch, menu section) and a model (its derived section), once
    [InlineData(1, "form", "permission-set", "record-type", "reference-data")]   // once for all of them
    [InlineData(1, "menu", "menu")]
    [InlineData(2, "menu", "reference-data")]
    [InlineData(0, "form", "workflow")]                                    // SCRUM-1399: a workflow without a model brings nothing
    [InlineData(1, "permission-set", "workflow")]
    public async Task The_module_data_runs_once_for_what_it_reads_and_a_failure_is_only_logged(int runs, params string[] kinds)
    {
        var scopes = new CountedScopes();
        var changed = kinds.Select((k, i) => new ChangedDefinition(k, "x" + i, null, null)).ToList();
        await new ModuleDataOnPublish(scopes, scopes).ChangedAsync(changed, User);
        Assert.Equal((runs * 2, runs * 2), (scopes.Made, scopes.Errors));   // each run, and the word to the next start to repeat it (SCRUM-1397), in a scope of its own

        using (DefinitionPublishScope.Begin(3)) await new ModuleDataOnPublish(scopes, scopes).ChangedAsync(changed, User);   // never inside the transaction of a set
        Assert.Equal(runs * 2, scopes.Made);
    }

    [Theory]
    [InlineData(2, "model desk.task")]                                 // the sidebar, then the totals and permissions of the models
    [InlineData(2, "screen desk.view")]
    [InlineData(1, "workflow desk.task")]                              // no sidebar
    [InlineData(0, "workflow permit")]                                 // it has no model
    [InlineData(2, "model desk.task", "permission-set desk")]          // the appliers do the models too: not twice
    public async Task SCRUM_1397_a_model_its_workflow_and_a_screen_run_what_they_bring_once(int runs, params string[] definitions)
    {
        var scopes = new CountedScopes();
        await new ModuleDataOnPublish(scopes, scopes).ChangedAsync(definitions.Select(d => d.Split(' ')).Select(d => new ChangedDefinition(d[0], d[1], null, null)).ToList(), User);
        Assert.Equal(runs * 2, scopes.Made);
    }

    [Fact]
    public async Task SCRUM_1397_a_published_screen_gets_its_permission_at_once_and_no_role_gains_a_right()
    {
        var world = await HeldMemberWorld.ShippedAsync();
        var r = world.New();
        var follow = new ModuleDataOnPublish(new ServiceCollection().AddSingleton(r.Db).AddSingleton<IDefinitionStore>(r.Store).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>());
        await follow.ChangedAsync([new ChangedDefinition("workflow", "desk.task", null, null)], User);
        var permissions = await r.Db.Permissions.ToDictionaryAsync(p => p.Name, p => p.PermissionId);
        Assert.Contains("desk.task.delete", permissions.Keys);
        Assert.Empty(await r.Db.RolePermissionGrants.ToListAsync());   // none is granted by default

        // role 5 writes and an administrator switched its delete off; role 6 writes and never had delete
        r.Db.RolePermissionGrants.AddRange(
            new RolePermissionGrant { RoleId = 5, PermissionId = permissions["desk.task.write"], IsActive = true }, new RolePermissionGrant { RoleId = 5, PermissionId = permissions["desk.task.delete"], IsActive = false },
            new RolePermissionGrant { RoleId = 6, PermissionId = permissions["desk.task.write"], IsActive = true });
        await r.Db.SaveChangesAsync();
        Assert.True((await r.Definitions.ShipAsync([new ShippedDefinition("screen", "desk.view", "core", """{"en":"View","fa":"نما"}""", null, "{}")], "system")).Ok);
        await follow.ChangedAsync([new ChangedDefinition("screen", "desk.view", null, null)], User);
        Assert.True(await r.Db.Permissions.AnyAsync(p => p.Name == "desk.view.read"));
        Assert.Equal(new[] { (5, "write", true), (5, "delete", false), (6, "write", true) },
            (await r.Db.RolePermissionGrants.OrderBy(g => g.RoleId).ThenBy(g => g.PermissionId).ToListAsync())
                .Select(g => (g.RoleId, permissions.Single(p => p.Value == g.PermissionId).Key.Split('.')[^1], g.IsActive)));
    }

    private sealed class Follows(Func<IReadOnlyList<string>> told) : IDefinitionPublished
    {
        public Task<IReadOnlyList<string>> PublishedAsync(string kind, string key, string appKey, string actor, CancellationToken ct = default) => Task.FromResult(told());
    }

    [Theory]
    [InlineData("the table waits for the next start.", true)]
    [InlineData(null, true)]                                           // it throws
    [InlineData("a note", false)]                                      // something of the customer that stays: running it again tells the same
    public async Task SCRUM_1397_what_did_not_follow_a_publish_opens_the_install_and_inside_a_set_fails_it(string? problem, bool repeats)
    {
        var world = await HeldMemberWorld.ShippedAsync();
        var db = world.New().Db;
        db.AppliedPackages.Add(new AppliedPackage { Kind = InstallRecord.Kind, PackageHash = "x", Succeeded = true });
        await db.SaveChangesAsync();
        IReadOnlyList<string> Told()
        {
            if (problem is null) throw new InvalidOperationException("broken");
            return [repeats ? problem : InstallNote.Kept(problem)];
        }
        async Task<AppliedPackage> PublishAsync(string text)   // the publish stands, whatever follows it
        {
            var r = world.New();
            Assert.True((await r.Designer.SetTextAsync(NewForm, Label, text, "من", User)).Success);
            var definitions = new DefinitionService(r.Db, HeldMemberWorld.Kinds, new DefinitionLimits(), r.Store, [new Follows(Told)]);
            Assert.True((await new DefinitionWorkbench(definitions, r.Impact).PublishAsync(NewForm, User)).Success);
            Assert.Contains(text, (await world.New().Store.GetPublishedAsync("form", "desk.new"))!.PayloadJson);
            return (await InstallRecord.NewestAsync(world.New().Db))!;
        }

        using (var set = DefinitionPublishScope.Begin(7))
        {
            Assert.True((await PublishAsync("Mine")).Succeeded);   // the set answers for itself
            Assert.Equal(repeats, set.Problems.Count > 0);
        }
        var record = await PublishAsync("Other");
        Assert.Equal(!repeats, record.Succeeded);
        if (repeats) Assert.Contains(problem ?? "broken", record.Summary);
    }
}
