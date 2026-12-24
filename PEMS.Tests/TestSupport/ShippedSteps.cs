using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Web.Definitions;
using PEMS.WorkflowPlatform.Interfaces;

namespace PEMS.Tests.TestSupport;

/// <summary>SCRUM-1350: runs a shipped <c>action.steps</c> over an in-memory database: the engine's step runner, expressions and refusals, with <see cref="InMemoryRecordSteps"/> in place of the SQL. Every right is given.</summary>
public static class ShippedSteps
{
    private sealed class Allowed : IDefinitionAccess
    {
        public Task<bool> CanOpenAsync(string? asked, IReadOnlyCollection<string> roles, CancellationToken ct = default) => Task.FromResult(true);
    }

    /// <summary>The transaction of the steps over the in-memory rows: what the steps saved before a refusal is taken back, newest first.</summary>
    private sealed class Undoing(PEMSDbContext db) : IActionTransaction
    {
        public async Task<ActionOutcome> RunAsync(Func<Task<ActionOutcome>> body, CancellationToken ct)
        {
            var saved = new List<(EntityState State, object Entity, PropertyValues Before)>();
            void Note(object? sender, SavingChangesEventArgs e)
                => saved.AddRange(db.ChangeTracker.Entries().Where(x => x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted).Select(x => (x.State, x.Entity, x.OriginalValues.Clone())));
            db.SavingChanges += Note;
            ActionOutcome outcome;
            try { outcome = await body(); }
            finally { db.SavingChanges -= Note; }
            if (outcome.Ok || saved.Count == 0) return outcome;
            foreach (var (state, entity, before) in Enumerable.Reverse(saved))
                if (state == EntityState.Added) db.Remove(entity);
                else if (state == EntityState.Modified) db.Entry(entity).CurrentValues.SetValues(before);
                else db.Add(entity);
            await db.SaveChangesAsync(ct);
            return outcome;
        }
    }

    public static async Task<ActionOutcome> RunAsync(PEMSDbContext db, JsonObject action, string userName, IReadOnlyCollection<string> roles, params (string Name, object? Value)[] values)
        => await RunAsync(db, null, action, userName, roles, values);

    /// <summary>The same with the workflow runtime workflow.start and workflow.execute run on (null: the platform's own).</summary>
    public static async Task<ActionOutcome> RunAsync(PEMSDbContext db, IWorkflowRuntime? runtime, JsonObject action, string userName, IReadOnlyCollection<string> roles, params (string Name, object? Value)[] values)
    {
        var parameters = (JsonObject)action["parameters"]!.DeepClone();
        var given = new ServiceCollection();
        if (runtime is not null) given.AddSingleton(runtime);
        var services = given.AddSingleton(db).AddSingleton<IDefinitionAccess>(new Allowed())
            .AddSingleton<IEnumerable<IActionHandler>>(sp =>
            {
                var scopes = sp.GetRequiredService<IServiceScopeFactory>();
                return [new EntityReadAction(scopes, EntityCatalog.Default()), new ValuesComputeStep(), new PersonReadStep(scopes), .. InMemoryRecordSteps.All(scopes)];
            }).BuildServiceProvider();
        return await new StepsAction(services, new Undoing(db)).ExecuteAsync(new ActionInvocation(
            values.ToDictionary(v => v.Name, v => Convert.ToString(v.Value, CultureInfo.InvariantCulture)), "en", roles, userName, parameters, null, null), default);
    }
}
