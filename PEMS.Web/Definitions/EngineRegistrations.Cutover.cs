namespace PEMS.Web.Definitions;

/// <summary>SCRUM-1300 (E2-IC1b): the registrations of stream F (the cut-over of EF entity flows).</summary>
public static partial class EngineRegistrations
{
    static partial void AddCutover(IServiceCollection services)
    {
        services.AddScoped<PEMS.Application.Definitions.IDefinitionKeyedCheck, PEMS.Web.Definitions.EntityFlowCheck>();   // SCRUM-1300: the keyed check of a flow's EF legacy block (entity)
        services.AddSingleton(_ => PEMS.Persistence.Definitions.FixedModels.Shipped);   // SCRUM-1398: the models with fixed access, and what a draft may not say about them
        services.AddScoped<PEMS.Application.Definitions.IDefinitionKeyedCheck, FixedModelCheck>();
        services.AddScoped<PEMS.Application.Definitions.IDefinitionKeyedCheck, OwnColumnCheck>();   // SCRUM-1418
        services.AddScoped<PEMS.Application.Definitions.IDefinitionKeyedCheck, BorrowedPartsCheck>();
        services.AddScoped<PEMS.Application.Interfaces.IFieldTypeChanges, FieldTypeChanges>();
        foreach (var kind in FixedPartCheck.Kinds)
            services.AddScoped<PEMS.Application.Definitions.IDefinitionKeyedCheck>(sp => new FixedPartCheck(kind, sp.GetRequiredService<PEMS.Persistence.Definitions.FixedModels>()));
        services.AddHostedService<PEMS.Web.Definitions.EntityFlowCutoverStart>();   // SCRUM-1300: the cut-over of EF entity flows, once per model, at start after the module-data appliers
    }
}
