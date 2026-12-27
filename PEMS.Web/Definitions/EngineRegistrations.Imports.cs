namespace PEMS.Web.Definitions;

/// <summary>The registrations of stream D (staged import). Moved from <c>EngineRegistrations.Platform.cs</c> as they were, in the same order and
/// place.</summary>
public static partial class EngineRegistrations
{
    static partial void AddImports(IServiceCollection services)
    {
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.StagedImportStageAction>();   // generic staged import engine
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.StagedImportCommitAction>();
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.StagedImportDiscardAction>();
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.StagedImportRejectAction>();   // reject chosen rows of a batch
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.StagedImportTemplateAction>();   // the template of an import profile
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.StagedImportErrorsAction>();   // the error report of a batch
        services.AddSingleton<PEMS.Web.Definitions.IRowGrantSource, PEMS.Web.Definitions.StagedImportReadGrant>();   // who reads the staged batches and rows
    }
}
