using PEMS.Application.Interfaces;

namespace PEMS.Web.Definitions;

/// <summary>SCRUM-1286: the registrations of stream A (model and write pipeline). Moved from Program.cs as they were, in the same order.</summary>
public static partial class EngineRegistrations
{
    static partial void AddModel(IServiceCollection services)
    {
        // SCRUM-34/38 (ADR-0017): record types of modules: reads (record, record-options, record-aggregate), writes (record.create/update/delete/toggle) and the edit-form loader; no code per module
        services.AddScoped<PEMS.Web.Definitions.RecordTypeRegistry>();
        services.AddSingleton<PEMS.Web.Definitions.RecordFormLoader>();
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.RecordGridProvider>();
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.RecordAggregateProvider>();
        // the two workflow reads stay here, between the record reads, so that every registration keeps its place in Program.cs's order
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.RecordWorkflowProvider>();   // SCRUM-1012: the workflow of a record (stages, actions, history) for a definition detail page
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.ModelWorkflowProvider>();   // SCRUM-1264: the workflow of a model record (statuses, transitions, history) for its derived detail screen
        services.AddSingleton<PEMS.Web.Definitions.IDataSourceProvider, PEMS.Web.Definitions.RecordOptionsProvider>();
        services.AddSingleton<PEMS.Web.Definitions.IDataSourceProvider, PEMS.Web.Definitions.UserOptionsProvider>();   // SCRUM-1006: the options of a user field
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordCreateAction>();
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordUpdateAction>();
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordSaveAction>();   // SCRUM-1258: the save of a derived model form (update with an id, else create)
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordCreateFromAction>();   // SCRUM-1004
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordDeleteAction>();
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordToggleAction>();
        // SCRUM-1250 (wave 2): engine parts of batch A
        services.AddSingleton<PEMS.Web.Definitions.IDataSourceProvider, PEMS.Web.Definitions.FlowOptionsProvider>();   // P7: the flows a help picture can be drawn from
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.RecordAuditProvider>();   // P9: the audit history of one record
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordNumberAction>();   // P11: a composed number for an existing record
        // P11: the named code matchers of a number pattern ({code:discipline}, {code:document-type}, {code:typology}); the engine finds them by key
        services.AddScoped<PEMS.Application.Numbering.INumberCodeMatcher, PEMS.Persistence.Services.DisciplineNumberCodeMatcher>();
        services.AddScoped<PEMS.Application.Numbering.INumberCodeMatcher, PEMS.Persistence.Services.DocumentTypeNumberCodeMatcher>();
        services.AddScoped<PEMS.Application.Numbering.INumberCodeMatcher, PEMS.Persistence.Services.TypologyNumberCodeMatcher>();
    }

    static partial void AddModelSearch(IServiceCollection services)
    {
        services.AddScoped<ISearchableEntityProvider, PEMS.Web.Definitions.RecordSearchProvider>();   // SCRUM-1014: record types that declare search
    }

    static partial void AddModelJobs(IServiceCollection services, IConfiguration configuration)
    {
        // SCRUM-1210: the daily reminders that record types declare (reminders input)
        services.Configure<PEMS.Web.Definitions.RecordReminderOptions>(configuration.GetSection("RecordReminders"));
        services.AddHostedService<PEMS.Web.Definitions.RecordReminderBackgroundService>();
    }
}
