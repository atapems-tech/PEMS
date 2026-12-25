using PEMS.Persistence.Context;
using PEMS.Persistence.Initialization;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1397: the rows that follow what people write, not what a version ships, so the install (<see cref="DefinitionInstall"/>), which runs once per version, does not make them: the rows of a model that
/// keeps one for every row of a platform table (<see cref="RecordFollows"/>), the rule tables with <c>start</c> (<see cref="RuleTableRun"/>) and the binding of a workflow that got its first published
/// version. Once after every start, in the background: the application answers while it runs. One instance at a time, under the start lock.
/// </summary>
public sealed class RowCatchUp(IServiceScopeFactory scopes, ILogger<RowCatchUp> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var scope = scopes.CreateScope();
            await using var one = await StartLock.AcquireAsync(scope.ServiceProvider.GetRequiredService<PEMSDbContext>(), scope.ServiceProvider.GetService<StartLockOptions>(), logger, stoppingToken);
            await RunAsync(scope.ServiceProvider, logger, stoppingToken);
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested) { logger.LogError(ex, "The rows that follow the work since the last start were not completed; the next start tries again."); }
    }

    public static async Task RunAsync(IServiceProvider services, ILogger logger, CancellationToken ct = default)
    {
        foreach (var problem in await RecordFollows.ApplyAsync(services, ct)) logger.LogWarning("Rows that follow a table: {Problem}", problem);
        await RuleTableRun.StartAsync(services, logger, ct);
        await PEMS.Persistence.Seed.WorkflowBindingBackfillSeeder.SeedAsync(services);
    }
}
