namespace PEMS.Web.Definitions;

/// <summary>SCRUM-1286: the registrations of stream B (flow). Moved from Program.cs as they were, in the same order.</summary>
public static partial class EngineRegistrations
{
    static partial void AddFlow(IServiceCollection services)
    {
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.WorkflowStartAction>();   // SCRUM-999: start the workflow of a record
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.WorkflowCancelAction>();   // SCRUM-1350 (ERP round 1): a step that ends the running instance of a record without a decision
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.WorkflowTransitionAction>();   // SCRUM-1264: take a transition of a model's workflow (status, effects and history in one transaction)
        services.AddScoped<PEMS.Application.Definitions.IDefinitionKeyedCheck, PEMS.Web.Definitions.ModelFlowKeyedCheck>();   // SCRUM-1304: a model flow against its model (record-field owners)
        services.AddScoped<PEMS.Application.Definitions.IDefinitionPublished, PEMS.Web.Definitions.ModelFlowResponsiblesOnPublish>();   // SCRUM-1304: publishing a model flow creates its responsibility rows
    }

    static partial void AddFlowJobs(IServiceCollection services, IConfiguration configuration)
    {
        // SCRUM-1304 (E1-B12): the timers of the model flows (notify or take a step after hours in a status)
        services.Configure<PEMS.Web.Definitions.ModelFlowTimerOptions>(configuration.GetSection("ModelFlowTimers"));
        services.AddHostedService<PEMS.Web.Definitions.ModelFlowTimerBackgroundService>();
    }
}
