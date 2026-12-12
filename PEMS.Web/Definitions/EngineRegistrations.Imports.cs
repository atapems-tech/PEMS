namespace PEMS.Web.Definitions;

/// <summary>SCRUM-1303 (C0, G7 amendment): the registrations of stream D (staged import). Moved from <c>EngineRegistrations.Platform.cs</c> as they were, in the same order and place.</summary>
public static partial class EngineRegistrations
{
    static partial void AddImports(IServiceCollection services)
    {
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.StagedImportStageAction>();   // SCRUM-1197: generic staged import engine
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.StagedImportCommitAction>();   // SCRUM-1197
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.StagedImportDiscardAction>();   // SCRUM-1197
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.StagedImportRejectAction>();   // SCRUM-1305 (IA3): reject chosen rows of a batch
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.StagedImportTemplateAction>();   // SCRUM-1305 (IA4b): the template of an import profile
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.StagedImportErrorsAction>();   // SCRUM-1305 (IA4b): the error report of a batch
        services.AddSingleton<PEMS.Web.Definitions.IRowGrantSource, PEMS.Web.Definitions.StagedImportReadGrant>();   // SCRUM-1310: who reads the staged batches and rows
    }
}
