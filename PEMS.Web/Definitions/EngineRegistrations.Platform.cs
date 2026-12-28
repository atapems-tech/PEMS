using PEMS.AI.Services;
using PEMS.Application.ActorResolution;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Application.Numbering;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Services;
using PEMS.Web.Helpers;

namespace PEMS.Web.Definitions;

/// <summary>The services behind the parts a definition names.</summary>
public static partial class EngineRegistrations
{
    private static void AddRecords(IServiceCollection services)
    {
        services.AddScoped<RecordTypeRegistry>();
        services.AddScoped<IRecordCreator, RecordCreator>();   // a record of a model written by server code through the write pipeline
        services.AddScoped<IRecordRows, RecordRows>();   // trusted reads and changes of the rows of a model by server code
        services.AddScoped<PersonSources>();   // the models that are a source of responsible persons
        services.AddSingleton<RecordFormLoader>();
        services.AddScoped<IRecordFlowPosition, RecordFlowPosition>();
        services.AddScoped<IRecordPhaseAccess, RecordPhaseAccessService>();   // the phase access of the records of a model
        services.AddScoped<ICodeListMatcher, CodeListMatcher>();   // the matchers that {code:key} of a number pattern names
        services.AddScoped<ModelAttachmentAccess>();   // the download decision of /Files for the files of a record
        services.AddSingleton<IFieldCodec, NodeEdgeLinesCodec>();   // a small graph edited as text lines
        services.AddSingleton<IRowGrantSource, StagedImportReadGrant>();   // who reads the staged batches and rows
        services.AddSingleton<IDefinitionOpenGate, RowGrantOpenGate>();   // a page that names a row grant opens only for who it grants
        services.AddSingleton<ILinkTarget, NotificationLinkTarget>();   // what link-to can lead to
        services.AddSingleton<ILinkTarget, DocumentLinkTarget>();
        services.AddScoped<IAiPart, GroundedAnswerPart>();   // a question answered from the text of one record
    }

    private static void AddFlows(IServiceCollection services)
    {
        services.AddScoped<IMyWorkService, MyWorkService>();   // the steps waiting for a user, of every flow
        services.AddScoped<IMyWorkSource, ModelInboxSource>();
        services.AddScoped<IDefinitionPublished, ModelFlowResponsiblesOnPublish>();   // publishing a flow creates its responsibility rows
        services.AddHostedService<ModelFlowCutoverStep>();   // the cut-over of record workflows, once per model, after the start appliers
        services.AddHostedService<RowCatchUp>();   // the rows that follow what people write, after every start
        services.AddHostedService<EntityFlowCutoverStart>();   // the cut-over of EF entity flows, once per model
    }

    /// <summary>What a definition is held to at publish, besides the check of its kind.</summary>
    private static void AddChecks(IServiceCollection services)
    {
        services.AddSingleton(FixedModels.Shipped);   // the models with fixed access, and what a draft may not say about them
        services.AddScoped<IDefinitionKeyedCheck, ModelFlowCutoverCheck>();
        services.AddScoped<IDefinitionKeyedCheck, ModelFlowKeyedCheck>();
        services.AddScoped<IDefinitionKeyedCheck, EntityFlowCheck>();
        services.AddScoped<IDefinitionKeyedCheck, FixedModelCheck>();
        services.AddScoped<IDefinitionKeyedCheck, OwnColumnCheck>();
        services.AddScoped<IDefinitionKeyedCheck, BorrowedPartsCheck>();
        services.AddScoped<IDefinitionKeyedCheck, ModulePieceCheck>();
        services.AddScoped<IFieldTypeChanges, FieldTypeChanges>();
        foreach (var kind in FixedPartCheck.Kinds)
            services.AddScoped<IDefinitionKeyedCheck>(sp => new FixedPartCheck(kind, sp.GetRequiredService<FixedModels>()));
    }

    private static void AddForms(IServiceCollection services)
    {
        services.AddSingleton<IFormFieldsSource, DefinitionPartFields>();   // the inputs of the edited part of a definition
        services.AddScoped<IDefinitionHydrator, FormFieldsHydrator>();
        services.AddScoped<IDefinitionHydrator, ChoicesHydrator>();   // the choices a page or form names
        services.AddScoped<IDefinitionHydrator, FormDefaultsHydrator>();   // a start value from a setting
        services.AddScoped<DraftPreviews>();   // drafts as they will look, with sample rows
        services.AddScoped<HiddenFields>();   // a page and an export leave out what the user may not read
        services.AddScoped<IDefinitionHydrator, HiddenFieldsHydrator>();
    }
}
