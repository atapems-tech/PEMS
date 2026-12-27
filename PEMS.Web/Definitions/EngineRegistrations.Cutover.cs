namespace PEMS.Web.Definitions;

/// <summary>The registrations of stream F (the cut-over of EF entity flows).</summary>
public static partial class EngineRegistrations
{
    static partial void AddCutover(IServiceCollection services)
    {
        // the keyed check of a flow's EF legacy block (entity)
        services.AddScoped<PEMS.Application.Definitions.IDefinitionKeyedCheck, PEMS.Web.Definitions.EntityFlowCheck>();
        services.AddSingleton(_ => PEMS.Persistence.Definitions.FixedModels.Shipped);   // the models with fixed access, and what a draft may not say about them
        services.AddScoped<PEMS.Application.Definitions.IDefinitionKeyedCheck, FixedModelCheck>();
        services.AddScoped<PEMS.Application.Definitions.IDefinitionKeyedCheck, OwnColumnCheck>();
        services.AddScoped<PEMS.Application.Definitions.IDefinitionKeyedCheck, BorrowedPartsCheck>();
        services.AddScoped<PEMS.Application.Definitions.IDefinitionKeyedCheck, ModulePieceCheck>();
        services.AddScoped<PEMS.Application.Interfaces.IFieldTypeChanges, FieldTypeChanges>();
        foreach (var kind in FixedPartCheck.Kinds)
            services.AddScoped<PEMS.Application.Definitions.IDefinitionKeyedCheck>(sp => new FixedPartCheck(kind,
                sp.GetRequiredService<PEMS.Persistence.Definitions.FixedModels>()));
        // the cut-over of EF entity flows, once per model, at start after the module-data appliers
        services.AddHostedService<PEMS.Web.Definitions.EntityFlowCutoverStart>();
    }
}
