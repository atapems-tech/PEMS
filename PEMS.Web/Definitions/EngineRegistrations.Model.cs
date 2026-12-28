using PEMS.Application.Interfaces;

namespace PEMS.Web.Definitions;

/// <summary>The registrations of stream A (model and write pipeline). Moved from Program.cs as they were, in the same order.</summary>
public static partial class EngineRegistrations
{
    static partial void AddModel(IServiceCollection services)
    {
        AddRecords(services);
        AddRecordParts(services);
        AddRecordSteps(services);
    }

    private static void AddRecords(IServiceCollection services)
    {
        // record types of modules: reads (record, record-options, record-aggregate), writes (record.create/update/delete/toggle) and the edit-form loader; no
        // code per module
        services.AddScoped<RecordTypeRegistry>();
        // a record of a model written by server code through the write pipeline
        services.AddScoped<PEMS.Application.Interfaces.IRecordCreator, RecordCreator>();
        services.AddScoped<PEMS.Application.Interfaces.IRecordRows, RecordRows>();   // trusted reads and changes of the rows of a model by server code
        services.AddScoped<PEMS.Application.ActorResolution.PersonSources>();   // the models that are a source of responsible persons
        services.AddSingleton<RecordFormLoader>();
        services.AddSingleton<IGridDataProvider, RecordGridProvider>();
        services.AddSingleton<IGridDataProvider, RecordAggregateProvider>();
        services.AddSingleton<IGridDataProvider, RowsUnionProvider>();   // the rows of several grid sources as one list
        services.AddSingleton<IGridDataProvider, FiguresProvider>();   // named figures of other grid sources, as one row or as a list
        // the two workflow reads stay here, between the record reads, so that every registration keeps its place in Program.cs's order
        // the workflow of a model record (statuses, transitions, history) for its derived detail screen
        services.AddSingleton<IGridDataProvider, ModelWorkflowProvider>();
        services.AddSingleton<IDataSourceProvider, RecordOptionsProvider>();
        services.AddSingleton<IDataSourceProvider, RowsOptionsProvider>();   // the choices of a form from a grid data source
        services.AddSingleton<IDataSourceProvider, WorkbookProvider>();   // an Excel file of the rows of grid data sources
        services.AddSingleton<IDataSourceProvider, ModelTransitionOptionsProvider>();   // the steps a record may take, as the options of a select
        services.AddSingleton<IDataSourceProvider, UserOptionsProvider>();   // the options of a user field
        services.AddSingleton<IDataSourceProvider, RoleOptionsProvider>();   // the role names as the options of a field
        services.AddSingleton<IActionHandler, RecordCreateAction>();
        services.AddSingleton<IActionHandler, RecordUpdateAction>();
        services.AddSingleton<IActionHandler, RecordSaveAction>();   // the save of a derived model form (update with an id, else create)
        services.AddSingleton<IActionHandler, RecordCreateFromAction>();
        services.AddSingleton<IActionHandler, RecordCreateManyAction>();
        services.AddSingleton<IActionHandler, RecordDeleteAction>();
        services.AddSingleton<IActionHandler, RecordToggleAction>();
    }

    private static void AddRecordParts(IServiceCollection services)
    {
        // engine parts of batch A
        services.AddSingleton<IDataSourceProvider, FlowOptionsProvider>();   // P7: the flows a help picture can be drawn from
        services.AddSingleton<IGridDataProvider, OrganizationSubordinatesProvider>();   // the people below the reader on the organization chart
        services.AddSingleton<IGridDataProvider, RecordAuditProvider>();   // P9: the audit history of one record
        services.AddSingleton<IGridDataProvider, RecordStepsProvider>();   // the steps of a fixed list against one field of a record (a stepper)
        services.AddSingleton<IGridDataProvider, RecordPairsProvider>();   // the cells of a matrix of pairs
        services.AddSingleton<IGridDataProvider, RecordTextMatchProvider>();   // the rows of a coded list a typed text names
        services.AddSingleton<IGridDataProvider, RecordSimilarProvider>();   // the rows whose name is the typed name or resembles it
        services.AddSingleton<IGridDataProvider, AccountsProvider>();   // the sign-in account of one person
        services.AddSingleton<IDataSourceProvider, RowsTreeProvider>();   // the rows of several sources as nested JSON
        services.AddSingleton<IGridDataProvider, RowsPipelineProvider>();   // rows worked out from the rows of other sources, in stages
        services.AddSingleton<IGridDataProvider, RuleMatchProvider>();   // the rule of a rule table that fits one record
        services.AddSingleton<IGridDataProvider, RecordCodeMatchProvider>();   // the rows of models that carry a typed code
        services.AddSingleton<IGridDataProvider, CalendarProvider>();   // the reporting period and its months as rows
        services.AddSingleton<IGridDataProvider, UserRowProvider>();   // one row about the reader
        services.AddSingleton<IGridDataProvider, StepsRowProvider>();   // one row worked out by read steps
        services.AddSingleton<IGridDataProvider, RecordChecksProvider>();   // one record judged by a named list of checks
        services.AddSingleton<IGridDataProvider, WorkflowRowsProvider>();   // the running workflow of a record, its history and the waiting tasks as rows
        services.AddSingleton<IActionHandler, RecordNumberAction>();   // P11: a composed number for an existing record
        services.AddSingleton<IActionHandler, RecordMeasureAction>();   // a step that counts rows of record types for the steps after it
        services.AddSingleton<IActionHandler, RecordUpdateWhereAction>();   // a step that changes the rows a where finds
        services.AddSingleton<IActionHandler, PhaseCheckStep>();   // the phase access of a model asked by a step
        services.AddSingleton<IActionHandler, PersonReadStep>();   // the discipline and organization domain of a named employee
        services.AddSingleton<IActionHandler, PhaseRecordStep>();   // the log row of a change written by a step
        services.AddScoped<IRecordFlowPosition, RecordFlowPosition>();
        services.AddScoped<IRecordPhaseAccess, RecordPhaseAccessService>();   // the phase access of the records of a model
        services.AddSingleton<IActionHandler, ApplyRulesAction>();   // a rule table over the rows still to be decided
        services.AddSingleton<IActionHandler, NotificationReadAction>();   // a step that marks the reader's notifications of one record as read
        services.AddSingleton<IActionHandler, ValuesIdsStep>();   // a step that makes one list of ids out of posted lists and typed names
        services.AddSingleton<IActionHandler, ActionRunStep>();   // a step that runs another action
        services.AddSingleton<IActionHandler, ActionQueueStep>();   // a step that runs another action in the background
        services.AddSingleton<IActionHandler, FileUploadEachStep>();   // a step that stores every file of a field and runs an action for each
        services.AddSingleton<IGridDataProvider, FileAnalysisProvider>();   // what the analyser found in a stored file, as rows
        services.AddSingleton<IGridDataProvider, SemanticSearchProvider>();   // the records near in meaning to a text, as rows
        services.AddSingleton<IActionHandler, RemindersRunAction>();   // sends the reminders of the named models now
        // P11: the named code matchers of a number pattern ({code:key}); wave 2g: they are the codeMatchers of the module settings
        // the code lists are data (settings.codeMatchers)
        services.AddScoped<PEMS.Application.Numbering.ICodeListMatcher, PEMS.Persistence.Services.CodeListMatcher>();
    }

    private static void AddRecordSteps(IServiceCollection services)
    {
        // engine parts of batch B
        services.AddSingleton<IFieldCodec, NodeEdgeLinesCodec>();   // P15: a small graph edited as text lines
        services.AddSingleton<IActionHandler, RecordReadAction>();   // P14: a step that loads one row for the steps after it
        services.AddSingleton<IActionHandler, RowsReadStep>();   // the rows of a data source as values for the steps after it
        services.AddSingleton<IActionHandler, RecordCreateRowsAction>();   // one record per row of a data source or line of a text
        services.AddSingleton<IActionHandler, AiTextStep>();   // a text of the AI engine for the steps after it
        services.AddSingleton<IActionHandler, RecordPostAction>();   // a quantity posting (balance row, ledger row)
        services.AddSingleton<IActionHandler, RecordMergeAction>();   // a row set written into a model
        services.AddSingleton<IGridDataProvider, RecordSetsProvider>();   // a row set as a data source
        services.AddSingleton<IActionHandler, RecordBulkAction>();   // P20: one chosen action for each selected row
        services.AddSingleton<IActionHandler, ValuesComputeStep>();   // a step that works out named values for the steps after it
        services.AddSingleton<IActionHandler, MailCheckStep>();   // a step that refuses while the mail sender is off
        services.AddSingleton<IActionHandler, RecordMailStep>();   // a step that queues the sending of the rows of an outbox model
        services.AddSingleton<IActionHandler, RecordNoteStep>();   // a step that writes one readable audit row on a record
        services.AddSingleton<IActionHandler, AccountCreateAction>();   // an account with a one-time password, as a step
        services.AddSingleton<IDataSourceProvider, RecordObjectProvider>();   // P24: one record as a JSON object for a client
        services.AddSingleton<IActionHandler, RecordImportAction>();   // a one-step import of a reference list
        services.AddSingleton<IGridDataProvider, ActorFindingsProvider>();   // the findings of the actor resolution
        services.AddSingleton<IGridDataProvider, ActorResolutionProvider>();   // who the actor resolution names, and why
        services.AddSingleton<IGridDataProvider, FlowStatusesProvider>();   // who the actor resolution names, and why
    }

    static partial void AddModelSearch(IServiceCollection services)
    {
        services.AddScoped<IKnowledgeBaseService, PEMS.Web.Definitions.KnowledgeBaseService>();   // the semantic search
        services.AddScoped<ITypedSearch, PEMS.Web.Definitions.RecordSearchProvider>();   // the searches with a type of their own
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.GlobalSearchRowsProvider>();   // the rows of the search page
        services.AddScoped<ISearchableEntityProvider, PEMS.Web.Definitions.RecordSearchProvider>();   // record types that declare search
    }

    static partial void AddModelJobs(IServiceCollection services, IConfiguration configuration)
    {
        // the daily reminders that record types declare (reminders input)
        services.Configure<PEMS.Web.Definitions.RecordReminderOptions>(configuration.GetSection("RecordReminders"));
        services.AddHostedService<PEMS.Web.Definitions.RecordReminderBackgroundService>();
        services.AddHostedService<PEMS.Web.Definitions.BrokenExpressionLog>();   // the expressions of definitions that fail, to the log
        services.AddHostedService<PEMS.Web.Definitions.RecordTimedReminderBackgroundService>();   // the reminders with a time of their own
        // the knowledge-base entries of the models with an index input are made here, after the write, never inside it
        services.AddSingleton<PEMS.Web.Definitions.RecordIndexQueue>();
        services.AddHostedService<PEMS.Web.Definitions.RecordIndexBackgroundService>();
    }
}
