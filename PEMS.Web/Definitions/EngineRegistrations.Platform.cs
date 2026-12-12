namespace PEMS.Web.Definitions;

/// <summary>SCRUM-1286: the registrations of stream C (platform). Moved from Program.cs as they were, in the same order.</summary>
public static partial class EngineRegistrations
{
    static partial void AddPlatform(IServiceCollection services)
    {
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.StagedImportStageAction>();   // SCRUM-1197: generic staged import engine
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.StagedImportCommitAction>();   // SCRUM-1197
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.StagedImportDiscardAction>();   // SCRUM-1197
    }
}
