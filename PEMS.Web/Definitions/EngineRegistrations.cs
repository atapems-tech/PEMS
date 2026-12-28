using PEMS.Application.Interfaces;

namespace PEMS.Web.Definitions;

/// <summary>The services of the engines. Where a contract has several services the order of the lines counts: checks run in it and the host starts its
/// hosted services in it.</summary>
public static partial class EngineRegistrations
{
    /// <summary>What a definition names by its key: every public class of one of these contracts is registered, so a new part needs no line here.</summary>
    private static readonly Type[] Parts = [typeof(IActionHandler), typeof(IGridDataProvider), typeof(IDataSourceProvider)];

    /// <summary>The engines: models, their reads and writes, staged import, the workflow and the definition editor.</summary>
    public static IServiceCollection AddModelEngines(this IServiceCollection services)
    {
        foreach (var type in typeof(EngineRegistrations).Assembly.GetExportedTypes().Where(t => t is { IsClass: true, IsAbstract: false }))
            foreach (var part in Parts.Where(p => p.IsAssignableFrom(type))) services.AddSingleton(part, type);
        AddRecords(services);
        AddFlows(services);
        AddChecks(services);
        AddForms(services);
        return services;
    }

    /// <summary>The engines' global search providers.</summary>
    public static IServiceCollection AddModelEngineSearch(this IServiceCollection services)
        => services.AddScoped<IKnowledgeBaseService, KnowledgeBaseService>()   // the semantic search
            .AddScoped<ITypedSearch, RecordSearchProvider>()   // the searches with a type of their own
            .AddScoped<ISearchableEntityProvider, RecordSearchProvider>();   // models that declare search

    /// <summary>The engines' background jobs.</summary>
    public static IServiceCollection AddModelEngineJobs(this IServiceCollection services, IConfiguration configuration)
        => services.Configure<RecordReminderOptions>(configuration.GetSection("RecordReminders"))
            .AddHostedService<RecordReminderBackgroundService>()
            .AddHostedService<BrokenExpressionLog>()   // the expressions of definitions that fail, to the log
            .AddHostedService<RecordTimedReminderBackgroundService>()   // the reminders with a time of their own
            .AddSingleton<RecordIndexQueue>()   // the knowledge-base entries are made after the write, never inside it
            .AddHostedService<RecordIndexBackgroundService>()
            .Configure<ModelFlowTimerOptions>(configuration.GetSection("ModelFlowTimers"))
            .AddHostedService<ModelFlowTimerBackgroundService>();
}
