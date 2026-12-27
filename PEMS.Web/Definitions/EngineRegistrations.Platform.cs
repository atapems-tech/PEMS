namespace PEMS.Web.Definitions;

/// <summary>The registrations of stream C (platform). The staged import actions moved to <c>EngineRegistrations.Imports.cs</c> (stream D), in the same place of
/// the order.</summary>
public static partial class EngineRegistrations
{
    static partial void AddPlatform(IServiceCollection services)
    {
        services.AddScoped<PEMS.Application.Interfaces.IMyWorkService, PEMS.Web.Definitions.MyWorkService>();   // the steps waiting for a user, of every flow
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.FlowTasksProvider>();   // the same as a data source
        // the notifications of the signed-in user
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.NotificationsProvider>();
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.NotificationMarkAction>();
        // answers of GET /x/{key} without an operation
        services.AddSingleton<PEMS.Web.Definitions.IDataSourceProvider, PEMS.Web.Definitions.RowsJsonProvider>();
        services.AddSingleton<PEMS.Web.Definitions.IDataSourceProvider, PEMS.Web.Definitions.LinkToProvider>();
        services.AddSingleton<PEMS.Web.Definitions.IDataSourceProvider, PEMS.Web.Definitions.ObjectJsonProvider>();
        services.AddSingleton<PEMS.Web.Definitions.IDataSourceProvider, PEMS.Web.Definitions.CodeImageProvider>();   // a stored text as a barcode or QR picture
        services.AddSingleton<PEMS.Web.Definitions.ILinkTarget, PEMS.Web.Definitions.NotificationLinkTarget>();   // what link-to can lead to
        services.AddSingleton<PEMS.Web.Definitions.ILinkTarget, PEMS.Web.Helpers.DocumentLinkTarget>();
        services.AddScoped<PEMS.Application.Interfaces.IMyWorkSource, PEMS.Web.Definitions.ModelInboxSource>();   // the tasks of model flows in MyWork
        // a flow's legacy block maps every old stage and end
        services.AddScoped<PEMS.Application.Definitions.IDefinitionKeyedCheck, PEMS.Web.Definitions.ModelFlowCutoverCheck>();
        services.AddHostedService<PEMS.Web.Definitions.ModelFlowCutoverStep>();   // the cut-over of record workflows, once per model, after the start appliers
        // a page that names a row grant opens only for who it grants
        services.AddSingleton<PEMS.Application.Definitions.IDefinitionOpenGate, PEMS.Web.Definitions.RowGrantOpenGate>();
        services.AddHostedService<PEMS.Web.Definitions.RowCatchUp>();   // the rows that follow what people write, after every start
        // a question answered by a named part of the AI engine from the text of one record
        services.AddScoped<PEMS.AI.Services.IAiPart, PEMS.AI.Services.GroundedAnswerPart>();
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.AiAskAction>();
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.AccessCheckAction>();   // the access-control decision as a step
        // an access event of the user for a record, as a step
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.AccessRecordAction>();
    }
}
