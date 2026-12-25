using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;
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
            return ChangeSetOutcome.Refused("The schema failed.", "ساختار ناموفق بود.");
        }, CancellationToken.None);
        Assert.False(refused!.Ok);
        var thrown = await Sets(r, told).InTransactionAsync(8, User, (_, _, changed) => throw new InvalidOperationException("broken"), CancellationToken.None);
        Assert.Contains("broken", thrown!.Message.En);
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
        Assert.NotNull(await Sets(r).InTransactionAsync(7, User, (_, _, _) => Task.FromResult<ChangeSetOutcome?>(ChangeSetOutcome.Refused("No.", "نه.")), CancellationToken.None));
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
    [InlineData(1, "form", "workflow", "workflow")]                        // SCRUM-1250: the old workflows are published, once
    [InlineData(2, "permission-set", "workflow")]                          // after the roles they name
    public async Task The_module_data_runs_once_for_what_it_reads_and_a_failure_is_only_logged(int runs, params string[] kinds)
    {
        var scopes = new CountedScopes();
        var changed = kinds.Select((k, i) => new ChangedDefinition(k, "x" + i, null, null)).ToList();
        await new ModuleDataOnPublish(scopes, scopes).ChangedAsync(changed, User);
        Assert.Equal((runs * 2, runs * 2), (scopes.Made, scopes.Errors));   // each run, and the word to the next start to repeat it (SCRUM-1397), in a scope of its own

        using (DefinitionPublishScope.Begin(3)) await new ModuleDataOnPublish(scopes, scopes).ChangedAsync(changed, User);   // never inside the transaction of a set
        Assert.Equal(runs * 2, scopes.Made);
    }
}
