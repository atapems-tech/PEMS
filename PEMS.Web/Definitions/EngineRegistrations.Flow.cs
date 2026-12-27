namespace PEMS.Web.Definitions;

/// <summary>The registrations of stream B (flow). Moved from Program.cs as they were, in the same order.</summary>
public static partial class EngineRegistrations
{
    static partial void AddFlow(IServiceCollection services)
    {
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.WorkflowStartAction>();   // start the workflow of a record
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.WorkflowCancelAction>();   // a step that ends the running instance of a record without a decision
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.WorkflowTransitionAction>();   // take a transition of a model's workflow (status, effects and history in one transaction)
        services.AddScoped<PEMS.Application.Definitions.IDefinitionKeyedCheck, PEMS.Web.Definitions.ModelFlowKeyedCheck>();   // a model flow against its model (record-field owners)
        services.AddScoped<PEMS.Application.Definitions.IDefinitionPublished, PEMS.Web.Definitions.ModelFlowResponsiblesOnPublish>();   // publishing a model flow creates its responsibility rows
    }

    static partial void AddFlowJobs(IServiceCollection services, IConfiguration configuration)
    {
        // the timers of the model flows (notify or take a step after hours in a status)
        services.Configure<PEMS.Web.Definitions.ModelFlowTimerOptions>(configuration.GetSection("ModelFlowTimers"));
        services.AddHostedService<PEMS.Web.Definitions.ModelFlowTimerBackgroundService>();
    }
}
