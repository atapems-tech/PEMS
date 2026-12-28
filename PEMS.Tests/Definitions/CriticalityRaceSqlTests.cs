using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1090, heavy: ten people assess the criticality of one equipment at the same moment, through the SHIPPED action <c>equipment-criticality-assess</c> as the action runner runs it, on a
/// throwaway SQL Server database with the real migrations (the filtered unique index: one active row per equipment). It replaces EquipmentCriticalityConcurrencyTests of the deleted operation.
/// Synthetic data only. Written now, run with the heavy tier (the runner leaves SQL classes out of the light tiers).
/// </summary>
public sealed class CriticalityRaceSqlTests
{
    private const int People = 10;
    private const string Model = "assets.equipment-criticality", Assess = "equipment-criticality-assess";
    private const string Asked = "assets.equipment";   // the first step reads the equipment (SCRUM-1398)

    /// <summary>Holds the first ten callers until all ten are there; later callers (a repeated transaction) go through.</summary>
    private sealed class Meeting
    {
        private readonly TaskCompletionSource _all = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _there;

        public async Task ArriveAsync()
        {
            if (Interlocked.Increment(ref _there) == People) _all.TrySetResult();
            await _all.Task.WaitAsync(TimeSpan.FromSeconds(60));
        }
    }

    /// <summary>The step that closes the open row, and then the wait: every request has read "no open row" before the first one writes its own.</summary>
    private sealed class ThenMeet(IActionHandler step, Meeting meeting) : IActionHandler
    {
        public string Key => step.Key;
        public IReadOnlyCollection<string>? AllowedRoles => step.AllowedRoles;
        public IReadOnlyList<DefinitionFieldError> ValidateParameters(JsonObject? parameters) => step.ValidateParameters(parameters);

        public async Task<ActionOutcome> ExecuteAsync(ActionInvocation invocation, CancellationToken ct)
        {
            var outcome = await step.ExecuteAsync(invocation, ct);
            await meeting.ArriveAsync();
            return outcome;
        }
    }

    private static PublishedDefinition Shipped(string kind, string key)
        => new(kind, key, "core", 1, ShippedDefinitions.Payload(kind, key).ToJsonString(), "h-" + key, """{ "fa": "آزمون", "en": "Test" }""");

    private static async Task<int> EquipmentAsync(DisposableSqlDatabase sql)
    {
        await using var db = sql.NewTables();
        var project = new Project { ProjectName = "Criticality race", ProjectCode = "CRIT-RACE", IsActive = true };
        var discipline = new Discipline { Name = "Criticality race", Code = "CRACE", IsActive = true };
        db.Projects.Add(project);
        db.Disciplines.Add(discipline);
        await db.SaveChangesAsync();
        var equipment = new Equipment { TagNumber = "P-RACE-1", Name = "Pump", EquipmentType = "Pump", ProjectId = project.ProjectId, DisciplineId = discipline.DisciplineId, IsActive = true };
        db.Set<Equipment>().Add(equipment);
        await db.SaveChangesAsync();
        return equipment.EquipmentId;
    }

    /// <summary>The action runner of the app over the shipped model and action; <paramref name="meeting"/> makes the requests overlap.</summary>
    private static async Task<(ServiceProvider Services, ActionExecutor Runner)> RunnerAsync(DisposableSqlDatabase sql, Meeting? meeting)
    {
        var catalog = EntityCatalog.Default();
        var store = new StubDefinitionStore(Shipped("model", Model), Shipped("model", Asked), Shipped("action", Assess));
        var access = new OpenDefinitionAccess();
        var services = new ServiceCollection()
            .AddScoped(_ => sql.NewTables())
            .AddSingleton(catalog)
            .AddSingleton<IDefinitionStore>(store)
            .AddSingleton<IDefinitionAccess>(access)
            .AddScoped<RecordTypeRegistry>()
            .AddScoped<IRichTextSanitizerService, RichTextSanitizerService>()
            .BuildServiceProvider();
        await using (var db = sql.NewTables())
            foreach (var key in new[] { Model, Asked })
                Assert.Empty(ModelAdoptions.Register(ModelRecords.Parse("assets", key["assets.".Length..], ShippedDefinitions.Payload("model", key)), catalog, db.Model));

        var scopes = services.GetRequiredService<IServiceScopeFactory>();
        var steps = new ServiceCollection();
        foreach (var handler in ShippedKinds.ActionHandlers(catalog, scopes))
            steps.AddSingleton(typeof(IActionHandler), meeting is not null && handler.Key == RecordUpdateWhereAction.HandlerKey ? new ThenMeet(handler, meeting) : handler);
        return (services, new ActionExecutor(store, access, [new StepsAction(steps.BuildServiceProvider(), new EfActionTransaction(scopes))]));
    }

    private static Task<ActionResult> AssessAsync(ActionExecutor runner, int equipment, string criticality, string user)
        => runner.RunAsync(Assess, new ActionInvocation(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["equipmentId"] = equipment.ToString(CultureInfo.InvariantCulture), ["criticalityClass"] = criticality, ["riskLevel"] = "High",
        }, "en", ["Tester"], user));

    private static async Task<List<EquipmentCriticality>> RowsAsync(DisposableSqlDatabase sql, int equipment)
    {
        await using var db = sql.NewTables();
        return await db.Set<EquipmentCriticality>().AsNoTracking().Where(c => c.EquipmentId == equipment).OrderBy(c => c.EquipmentCriticalityId).ToListAsync();
    }

    private static void RefusedInBothLanguages(ActionResult result)
    {
        Assert.Equal(ActionStatus.Refused, result.Status);
        Assert.Equal(WriteConflicts.Lost.Texts["en"], result.Outcome!.FormError!.Texts["en"]);
        Assert.Equal(WriteConflicts.Lost.Texts["fa"], result.Outcome.FormError.Texts["fa"]);
    }

    [Fact]
    public async Task Of_ten_first_assessments_at_the_same_moment_one_is_kept_and_nine_are_told()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        var equipment = await EquipmentAsync(sql);
        var (services, runner) = await RunnerAsync(sql, new Meeting());
        await using var _ = services;

        var results = await Task.WhenAll(Enumerable.Range(0, People).Select(i => Task.Run(() => AssessAsync(runner, equipment, "A", "user" + i))));

        Assert.Single(results, r => r.Status == ActionStatus.Ok);
        Assert.All(results.Where(r => r.Status != ActionStatus.Ok), RefusedInBothLanguages);
        Assert.True(Assert.Single(await RowsAsync(sql, equipment)).IsActive);   // the nine left nothing behind
    }

    [Fact]
    public async Task Ten_new_assessments_of_an_assessed_equipment_leave_one_open_row_and_the_history()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        var equipment = await EquipmentAsync(sql);
        var (services, runner) = await RunnerAsync(sql, null);
        await using var _ = services;
        Assert.Equal(ActionStatus.Ok, (await AssessAsync(runner, equipment, "C", "first")).Status);

        var results = await Task.WhenAll(Enumerable.Range(0, People).Select(i => Task.Run(() => AssessAsync(runner, equipment, "A", "user" + i))));

        var kept = results.Count(r => r.Status == ActionStatus.Ok);
        Assert.InRange(kept, 1, People);   // requests that follow each other all count; those that overlap lose
        Assert.All(results.Where(r => r.Status != ActionStatus.Ok), RefusedInBothLanguages);
        var rows = await RowsAsync(sql, equipment);
        Assert.Equal(kept + 1, rows.Count);
        Assert.Single(rows, r => r.IsActive);
    }

    [Fact]
    public async Task A_new_assessment_closes_the_open_one_and_leaves_the_older_ones()
    {
        await using var sql = await DisposableSqlDatabase.CreateAsync();
        var equipment = await EquipmentAsync(sql);
        var (services, runner) = await RunnerAsync(sql, null);
        await using var _ = services;

        foreach (var criticality in new[] { "C", "B", "A" }) Assert.Equal(ActionStatus.Ok, (await AssessAsync(runner, equipment, criticality, "sara")).Status);

        var rows = await RowsAsync(sql, equipment);
        Assert.Equal([("C", false), ("B", false), ("A", true)], rows.Select(r => (r.CriticalityClass, r.IsActive)));
    }
}
