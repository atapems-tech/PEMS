using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using PEMS.Application.Definitions;
using PEMS.Persistence.Services;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1261: the workbench and the REST publish of one definition go through its change set when the change set publisher takes it (the four kinds), and publish on their own as before when
/// it does not (null). The change set publisher is a fake here; its SQL Server path is covered by the change set tests. Synthetic definitions only.
/// </summary>
public sealed class SetPublishRoutingTests
{
    private const string User = "tester";

    private sealed class FakeSets(DefinitionSetPublish? answer) : IDefinitionSetPublisher
    {
        public List<int> Asked { get; } = [];

        public Task<DefinitionSetPublish?> PublishDefinitionAsync(int definitionId, string actor, CancellationToken ct = default)
        {
            Asked.Add(definitionId);
            return Task.FromResult(answer);
        }
    }

    private static async Task<(DefinitionService Service, PEMS.Persistence.Context.PEMSDbContext Db, int Id, long Revision)> FormAsync()
    {
        var w = new DefinitionTestWorld();
        var (service, _, db) = w.NewService();
        var created = await service.CreateAsync(DefinitionTestWorld.CreateForm("route.form"), User);
        var id = created.Value!.Summary.Id;
        return (service, db, id, (await service.GetDraftAsync(id)).Value!.Info.Revision);
    }

    [Fact]
    public async Task The_workbench_publishes_through_the_change_set_and_answers_its_refusal()
    {
        var (service, db, id, _) = await FormAsync();
        var sets = new FakeSets(new DefinitionSetPublish(false, "The draft is in change set 7 with 2 other draft(s).", "پیش‌نویس در بستهٔ تغییر ۷ است.", 7));
        var workbench = new DefinitionWorkbench(service, new DefinitionImpactService(db, []), null, sets);

        var (success, error) = await workbench.PublishAsync("core:form:route.form", User);

        Assert.False(success);
        Assert.Contains("change set 7", error);
        Assert.Equal(id, Assert.Single(sets.Asked));
        Assert.Null((await service.GetAsync(id)).Value!.Summary.PublishedVersion);   // not published on its own
    }

    [Fact]
    public async Task The_workbench_publishes_on_its_own_when_the_change_set_publisher_does_not_take_the_definition()
    {
        var (service, db, id, _) = await FormAsync();
        var sets = new FakeSets(null);
        var workbench = new DefinitionWorkbench(service, new DefinitionImpactService(db, []), null, sets);

        Assert.True((await workbench.PublishAsync("core:form:route.form", User)).Success);
        Assert.Equal(id, Assert.Single(sets.Asked));
        Assert.NotNull((await service.GetAsync(id)).Value!.Summary.PublishedVersion);
    }

    [Fact]
    public async Task The_REST_publish_goes_through_the_change_set_and_refuses_a_stale_draft_first()
    {
        var (service, db, id, revision) = await FormAsync();
        var sets = new FakeSets(new DefinitionSetPublish(true, "Published.", "منتشر شد."));
        var guard = new DefinitionPublishGuard(service, new DefinitionImpactService(db, []), new ConfigurationBuilder().Build(), NullLogger<DefinitionPublishGuard>.Instance, sets);

        var stale = await guard.PublishAsync(id, revision + 1, User, acknowledge: true);
        Assert.Equal(PublishStages.Failed, stale.Stage);
        Assert.Empty(sets.Asked);

        var done = await guard.PublishAsync(id, revision, User, acknowledge: true);
        Assert.Equal(PublishStages.Published, done.Stage);
        Assert.Equal(id, Assert.Single(sets.Asked));
        Assert.Null(done.Outcome!.Value!.Summary.PublishedVersion);   // the fake set publisher published nothing: the guard did not publish on its own
    }

    [Fact]
    public async Task The_REST_publish_answers_the_refusal_of_the_change_set()
    {
        var (service, db, id, revision) = await FormAsync();
        var sets = new FakeSets(new DefinitionSetPublish(false, "The set has other drafts.", "بسته پیش‌نویس‌های دیگری دارد."));
        var guard = new DefinitionPublishGuard(service, new DefinitionImpactService(db, []), new ConfigurationBuilder().Build(), NullLogger<DefinitionPublishGuard>.Instance, sets);

        var refused = await guard.PublishAsync(id, revision, User, acknowledge: true);

        Assert.Equal(PublishStages.Failed, refused.Stage);
        Assert.Equal("The set has other drafts.", refused.Reason);
        Assert.False(refused.Outcome!.Success);
        Assert.Null((await service.GetAsync(id)).Value!.Summary.PublishedVersion);
    }
}
