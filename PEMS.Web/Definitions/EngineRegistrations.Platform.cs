namespace PEMS.Web.Definitions;

/// <summary>SCRUM-1286: the registrations of stream C (platform). SCRUM-1303 (G7): the staged import actions moved to <c>EngineRegistrations.Imports.cs</c> (stream D), in the same place of the order.</summary>
public static partial class EngineRegistrations
{
    static partial void AddPlatform(IServiceCollection services)
    {
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.ComputedGridProvider>();   // SCRUM-1303 (C5): the computed data source over the named queries
        services.AddHostedService<PEMS.Web.Definitions.ComputedQueryStartCheck>();   // SCRUM-1303 (C5): two named queries with one name stop the start
        services.AddScoped<PEMS.Application.Interfaces.IMyWorkService, PEMS.Web.Definitions.MyWorkService>();   // SCRUM-1087: the steps waiting for a user, of every flow
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.FlowTasksProvider>();   // SCRUM-1087: the same as a data source
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.NotificationsProvider>();   // SCRUM-1087: the notifications of the signed-in user
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.NotificationMarkAction>();
        services.AddSingleton<PEMS.Web.Definitions.IDataSourceProvider, PEMS.Web.Definitions.RowsJsonProvider>();   // SCRUM-1087: answers of GET /x/{key} without an operation
        services.AddSingleton<PEMS.Web.Definitions.IDataSourceProvider, PEMS.Web.Definitions.LinkToProvider>();
        services.AddSingleton<PEMS.Web.Definitions.IDataSourceProvider, PEMS.Web.Definitions.ObjectJsonProvider>();
        services.AddSingleton<PEMS.Web.Definitions.IDataSourceProvider, PEMS.Web.Definitions.CodeImageProvider>();   // SCRUM-1374: a stored text as a barcode or QR picture
        services.AddSingleton<PEMS.Web.Definitions.ILinkTarget, PEMS.Web.Definitions.NotificationLinkTarget>();   // SCRUM-1087: what link-to can lead to
        services.AddSingleton<PEMS.Web.Definitions.ILinkTarget, PEMS.Web.Helpers.DocumentLinkTarget>();
        services.AddScoped<PEMS.Application.Interfaces.IMyWorkSource, PEMS.Web.Definitions.ModelInboxSource>();   // SCRUM-1303 (C3): the tasks of model flows in MyWork
        services.AddScoped<PEMS.Application.Definitions.IDefinitionKeyedCheck, PEMS.Web.Definitions.ModelFlowCutoverCheck>();   // SCRUM-1303 (C2): a flow's legacy block maps every old stage and end
        services.AddHostedService<PEMS.Web.Definitions.ModelFlowCutoverStep>();   // SCRUM-1303 (C2): the cut-over of record workflows, once per model, after the start appliers
        services.AddSingleton<PEMS.Application.Definitions.IDefinitionOpenGate, PEMS.Web.Definitions.RowGrantOpenGate>();   // SCRUM-1312: a page that names a row grant opens only for who it grants
        services.AddSingleton<PEMS.Web.Definitions.PermissionSetsWaiting>();   // SCRUM-1069: default grants to a role that is made later in the same start
        services.AddHostedService<PEMS.Web.Definitions.PermissionSetRolesStart>();
        // SCRUM-1250 (wave 2, P23): a question answered by a named part of the AI engine from the text of one record
        services.AddScoped<PEMS.AI.Services.IAiPart, PEMS.AI.Services.GroundedAnswerPart>();
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.AiAskAction>();
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.AccessCheckAction>();   // SCRUM-1250 (ERP round 1): the access-control decision as a step
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.AccessRecordAction>();   // SCRUM-1250 (ERP round 1): an access event of the user for a record, as a step
    }
}
