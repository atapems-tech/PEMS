namespace PEMS.Web.Definitions;

/// <summary>SCRUM-1300 (E2-IC1b): the registrations of stream F (the cut-over of EF entity flows).</summary>
public static partial class EngineRegistrations
{
    static partial void AddCutover(IServiceCollection services)
    {
        services.AddScoped<PEMS.Application.Definitions.IDefinitionKeyedCheck, PEMS.Web.Definitions.EntityFlowCheck>();   // SCRUM-1300: the keyed check of a flow's EF legacy block (entity)
        services.AddHostedService<PEMS.Web.Definitions.EntityFlowCutoverStart>();   // SCRUM-1300: the cut-over of EF entity flows, once per model, at start after the module-data appliers
    }
}
