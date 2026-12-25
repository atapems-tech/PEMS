using PEMS.Application.Interfaces;

namespace PEMS.Web.Definitions;

/// <summary>SCRUM-1286: the registrations of stream A (model and write pipeline). Moved from Program.cs as they were, in the same order.</summary>
public static partial class EngineRegistrations
{
    static partial void AddModel(IServiceCollection services)
    {
        // SCRUM-34/38 (ADR-0017): record types of modules: reads (record, record-options, record-aggregate), writes (record.create/update/delete/toggle) and the edit-form loader; no code per module
        services.AddScoped<PEMS.Web.Definitions.RecordTypeRegistry>();
        services.AddScoped<PEMS.Web.Definitions.HiddenFields>();   // SCRUM-1268: a page and an export leave out what the user may not read
        services.AddScoped<PEMS.Application.Definitions.IDefinitionHydrator, PEMS.Web.Definitions.HiddenFieldsHydrator>();
        services.AddScoped<PEMS.Application.Interfaces.IRecordCreator, PEMS.Web.Definitions.RecordCreator>();   // SCRUM-1250 (wave 2f): a record of a model written by server code through the write pipeline
        services.AddScoped<PEMS.Application.Interfaces.IRecordRows, PEMS.Web.Definitions.RecordRows>();   // SCRUM-1250 (wave 2g): trusted reads and changes of the rows of a model by server code
        services.AddSingleton<PEMS.Web.Definitions.RecordFormLoader>();
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.RecordGridProvider>();
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.RecordAggregateProvider>();
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.RowsUnionProvider>();   // SCRUM-1250 (ERP round 1): the rows of several grid sources as one list
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.FiguresProvider>();   // SCRUM-1087: named figures of other grid sources, as one row or as a list
        // the two workflow reads stay here, between the record reads, so that every registration keeps its place in Program.cs's order
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.RecordWorkflowProvider>();   // SCRUM-1012: the workflow of a record (stages, actions, history) for a definition detail page
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.ModelWorkflowProvider>();   // SCRUM-1264: the workflow of a model record (statuses, transitions, history) for its derived detail screen
        services.AddSingleton<PEMS.Web.Definitions.IDataSourceProvider, PEMS.Web.Definitions.RecordOptionsProvider>();
        services.AddSingleton<PEMS.Web.Definitions.IDataSourceProvider, PEMS.Web.Definitions.RowsOptionsProvider>();   // SCRUM-1349: the choices of a form from a grid data source
        services.AddSingleton<PEMS.Web.Definitions.IDataSourceProvider, PEMS.Web.Definitions.WorkbookProvider>();   // SCRUM-1067, SCRUM-1069: an Excel file of the rows of grid data sources
        services.AddSingleton<PEMS.Web.Definitions.IDataSourceProvider, PEMS.Web.Definitions.ModelTransitionOptionsProvider>();   // SCRUM-1250 (wave 2c): the steps a record may take, as the options of a select
        services.AddSingleton<PEMS.Web.Definitions.IDataSourceProvider, PEMS.Web.Definitions.UserOptionsProvider>();   // SCRUM-1006: the options of a user field
        services.AddSingleton<PEMS.Web.Definitions.IDataSourceProvider, PEMS.Web.Definitions.RoleOptionsProvider>();   // SCRUM-1250 (ERP round 1): the role names as the options of a field
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordCreateAction>();
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordUpdateAction>();
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordSaveAction>();   // SCRUM-1258: the save of a derived model form (update with an id, else create)
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordCreateFromAction>();   // SCRUM-1004
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordDeleteAction>();
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordToggleAction>();
        // SCRUM-1250 (wave 2): engine parts of batch A
        services.AddSingleton<PEMS.Web.Definitions.IDataSourceProvider, PEMS.Web.Definitions.FlowOptionsProvider>();   // P7: the flows a help picture can be drawn from
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.OrganizationSubordinatesProvider>();   // SCRUM-1082: the people below the reader on the organization chart
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.RecordAuditProvider>();   // P9: the audit history of one record
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.RecordStepsProvider>();   // the steps of a fixed list against one field of a record (a stepper)
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.RecordPairsProvider>();   // SCRUM-1250 (wave 2): the cells of a matrix of pairs
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.RecordTextMatchProvider>();   // SCRUM-1250 (ERP round 1): the rows of a coded list a typed text names
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.RecordSimilarProvider>();   // SCRUM-1250 (ERP round 1): the rows whose name is the typed name or resembles it
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.AccountsProvider>();   // SCRUM-1111 (ERP finish B3): the sign-in account of one person
        services.AddSingleton<PEMS.Web.Definitions.IDataSourceProvider, PEMS.Web.Definitions.RowsTreeProvider>();   // SCRUM-1111 (ERP finish B3): the rows of several sources as nested JSON
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.RowsPipelineProvider>();   // SCRUM-1089 (batch B5): rows worked out from the rows of other sources, in stages
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.RuleMatchProvider>();   // SCRUM-1086 (batch B3): the rule of a rule table that fits one record
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.RecordCodeMatchProvider>();   // SCRUM-1250 (ERP round 1): the rows of models that carry a typed code
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.CalendarProvider>();   // SCRUM-1067: the reporting period and its months as rows
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.UserRowProvider>();   // SCRUM-1250 (wave 2): one row about the reader
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.StepsRowProvider>();   // SCRUM-1250 (ERP round 1): one row worked out by read steps
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.RecordChecksProvider>();   // SCRUM-1123: one record judged by a named list of checks
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.WorkflowRowsProvider>();   // SCRUM-1120: the running workflow of a record, its history and the waiting tasks as rows
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordNumberAction>();   // P11: a composed number for an existing record
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordMeasureAction>();   // SCRUM-1250 (wave 2e): a step that counts rows of record types for the steps after it
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordUpdateWhereAction>();   // SCRUM-1250 (ERP round 1): a step that changes the rows a where finds
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.PhaseCheckStep>();   // SCRUM-1250 (ERP round 1): the phase access of a model asked by a step
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.PersonReadStep>();   // SCRUM-1350 (ERP round 1): the discipline and organization domain of a named employee
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.PhaseRecordStep>();   // SCRUM-1250 (ERP round 1): the log row of a change written by a step
        services.AddScoped<PEMS.Web.Definitions.IRecordFlowPosition, PEMS.Web.Definitions.RecordFlowPosition>();   // SCRUM-1350
        services.AddScoped<PEMS.Web.Definitions.IRecordPhaseAccess, PEMS.Web.Definitions.RecordPhaseAccessService>();   // SCRUM-1250 (ERP round 1): the phase access of the records of a model
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.ApplyRulesAction>();   // SCRUM-1086 (batch B3): a rule table over the rows still to be decided
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.NotificationReadAction>();   // SCRUM-1082: a step that marks the reader's notifications of one record as read
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.ValuesIdsStep>();   // SCRUM-1080: a step that makes one list of ids out of posted lists and typed names
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.ActionRunStep>();   // SCRUM-1080: a step that runs another action
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.ActionQueueStep>();   // SCRUM-1374: a step that runs another action in the background
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.FileUploadEachStep>();   // SCRUM-1374: a step that stores every file of a field and runs an action for each
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.FileAnalysisProvider>();   // SCRUM-1374: what the analyser found in a stored file, as rows
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.SemanticSearchProvider>();   // SCRUM-1374: the records near in meaning to a text, as rows
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RemindersRunAction>();   // SCRUM-1080: sends the reminders of the named models now
        // P11: the named code matchers of a number pattern ({code:key}); wave 2g: they are the codeMatchers of the module settings
        services.AddScoped<PEMS.Application.Numbering.ICodeListMatcher, PEMS.Persistence.Services.CodeListMatcher>();   // SCRUM-1250 (wave 2g): the code lists are data (settings.codeMatchers)
        // SCRUM-1250 (wave 2): engine parts of batch B
        services.AddSingleton<PEMS.Web.Definitions.IFieldCodec, PEMS.Web.Definitions.NodeEdgeLinesCodec>();   // P15: a small graph edited as text lines
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordReadAction>();   // P14: a step that loads one row for the steps after it
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RowsReadStep>();   // SCRUM-1090: the rows of a data source as values for the steps after it
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordCreateRowsAction>();   // SCRUM-1090: one record per row of a data source or line of a text
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.AiTextStep>();   // SCRUM-1090: a text of the AI engine for the steps after it
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordPostAction>();   // SCRUM-1250 (ERP round 1): a quantity posting (balance row, ledger row)
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordMergeAction>();   // SCRUM-1066: a row set written into a model
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.RecordSetsProvider>();   // SCRUM-1066: a row set as a data source
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordBulkAction>();   // P20: one chosen action for each selected row
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.ValuesComputeStep>();   // SCRUM-1250 (ERP round 1): a step that works out named values for the steps after it
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.EntityReadAction>();   // SCRUM-1250 (ERP round 1): a step that loads one row of a registered entity for the steps after it
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.MailCheckStep>();   // SCRUM-1350: a step that refuses while the mail sender is off
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordMailStep>();   // SCRUM-1350: a step that queues the sending of the rows of an outbox model
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordNoteStep>();   // SCRUM-1350: a step that writes one readable audit row on a record
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.AccountCreateAction>();   // SCRUM-1111 (ERP finish B3): an account with a one-time password, as a step
        services.AddSingleton<PEMS.Web.Definitions.IDataSourceProvider, PEMS.Web.Definitions.RecordObjectProvider>();   // P24: one record as a JSON object for a client
        services.AddSingleton<PEMS.Web.Definitions.IActionHandler, PEMS.Web.Definitions.RecordImportAction>();   // SCRUM-1070: a one-step import of a reference list
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.ActorFindingsProvider>();   // SCRUM-1070: the findings of the actor resolution
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.ActorResolutionProvider>();   // SCRUM-1070: who the actor resolution names, and why
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.FlowStatusesProvider>();   // SCRUM-1070: who the actor resolution names, and why
    }

    static partial void AddModelSearch(IServiceCollection services)
    {
        services.AddScoped<IKnowledgeBaseService, PEMS.Web.Definitions.KnowledgeBaseService>();   // SCRUM-1374: the semantic search
        services.AddScoped<ITypedSearch, PEMS.Web.Definitions.RecordSearchProvider>();   // SCRUM-1087: the searches with a type of their own
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.GlobalSearchRowsProvider>();   // SCRUM-1087: the rows of the search page
        services.AddScoped<ISearchableEntityProvider, PEMS.Web.Definitions.RecordSearchProvider>();   // SCRUM-1014: record types that declare search
    }

    static partial void AddModelJobs(IServiceCollection services, IConfiguration configuration)
    {
        // SCRUM-1210: the daily reminders that record types declare (reminders input)
        services.Configure<PEMS.Web.Definitions.RecordReminderOptions>(configuration.GetSection("RecordReminders"));
        services.AddHostedService<PEMS.Web.Definitions.RecordReminderBackgroundService>();
        services.AddHostedService<PEMS.Web.Definitions.RecordTimedReminderBackgroundService>();   // SCRUM-1080: the reminders with a time of their own
        // SCRUM-1250: the knowledge-base entries of the models with an index input are made here, after the write, never inside it
        services.AddSingleton<PEMS.Web.Definitions.RecordIndexQueue>();
        services.AddHostedService<PEMS.Web.Definitions.RecordIndexBackgroundService>();
    }
}
