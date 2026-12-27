namespace PEMS.Web.Definitions;

/// <summary>The registrations of the component engines, in the order IB1b, IB1c, IB3b, IB7b.</summary>
public static partial class EngineRegistrations
{
    static partial void AddComponents(IServiceCollection services)
    {
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.ModelViewProvider>();   // the rows of a screen's view (version, allowed, flags)
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.WorkflowMoveAction>();   // a card dropped on a status takes the single transition there
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.ViewMoveAction>();   // a calendar day, a timeline span or a lane, in the scheduler's order of checks
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.PreviewPinAction>();   // the derived pin save of a preview (owner-edit, the previewed file only)
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RankUpAction>();   // the rank of a model's rows, with the lead gate
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RankDownAction>();
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RankReorderAction>();
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RankSetScopeAction>();
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.EditorImageAction>();   // a picture of a rich-text field, stored as a letter picture
        // the files of a record as a part of its model (attachments): the list, the upload and the download decision of /Files
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.RecordAttachmentsProvider>();
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordAttachAction>();
        services.AddScoped<PEMS.Web.Definitions.ModelAttachmentAccess>();
    }
}
