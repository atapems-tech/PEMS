using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.UI.Manifest;
using PEMS.UI.Rendering;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>The definition kinds as the product registers them, with the generic entity providers and handlers (no scope: only their keys and parameter checks are used), so the shipped package validates the way it does at start-up.</summary>
internal static class ShippedKinds
{
    public static IDefinitionKind[] Build(IPemsComponentRegistry registry, ComponentManifestCatalog catalog, EntityCatalog? entities = null)
    {
        var cat = entities ?? EntityCatalog.Default();
        var reader = new OperationReader(null!, OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly));
        var others = ActionHandlers(cat);
        var steps = StepsHandler(others);
        return
        [
            new FormDefinitionKind(reader), new PageDefinitionKind(registry, catalog), new LayoutDefinitionKind(), new RouteDefinitionKind(), new ComponentDefinitionKind(registry), new PEMS.Application.Definitions.ReferenceDataKind(), new RecordTypeKind(), new PermissionSetKind(), new WorkflowDefinitionKind(), new ModuleDefinitionKind(), new ModelDefinitionKind(), new ScreenDefinitionKind(), new PEMS.Web.Navigation.MenuDefinitionKind(),
            new DataSourceDefinitionKind(OptionsProviders(cat), GridProviders(cat)),
            new ActionDefinitionKind([.. others, steps])
        ];
    }

    /// <summary>The action.steps handler over the given step handlers (every registered one when none is given), so a test validates the steps of a shipped action as the loader does.</summary>
    public static IActionHandler StepsHandler(IActionHandler[]? handlers = null)
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        foreach (var h in handlers ?? ActionHandlers()) services.AddSingleton(typeof(IActionHandler), h);
        return new StepsAction(services.BuildServiceProvider(), null!);
    }

    /// <summary>Every action handler Program.cs registers (no scope unless one is given: then their access gates run too), so a shipped action that names one validates (action.steps validates each step against them too: the shipped warehouses-create-with-location uses it).</summary>
    public static IActionHandler[] ActionHandlers(EntityCatalog? entities = null, IServiceScopeFactory? scopes = null)
    {
        var cat = entities ?? EntityCatalog.Default();
        var sc = scopes!;
        var ops = OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly);
        return new IActionHandler[] { new ActionQueueStep(sc), new FileUploadEachStep(null!, sc, null), new NotificationMarkAction(sc), new PhaseCheckStep(sc), new PhaseRecordStep(sc), new PersonReadStep(sc), new ApplyRulesAction(sc), new AccountCreateAction(sc), new EntityCreateAction(sc, cat), new EntityCreateManyAction(sc, cat), new EntityUpdateAction(sc, cat), new EntityDeleteAction(sc, cat), new EntityToggleAction(sc, cat), new MailCheckStep(sc), new RecordMailStep(sc), new RecordNoteStep(sc), new WorkflowCancelAction(sc), new RecordCreateAction(sc), new RecordUpdateAction(sc), new RecordSaveAction(sc), new RecordCreateFromAction(sc), new RecordDeleteAction(sc), new RecordToggleAction(sc), new RecordNumberAction(sc), new RecordReadAction(sc), new EntityReadAction(sc, cat), new ValuesComputeStep(), new RecordMeasureAction(sc), new RecordUpdateWhereAction(sc), new RowsReadStep(sc), new RecordImportAction(sc, null!), new RemindersRunAction(sc), new NotificationReadAction(sc), new ActionRunStep(sc), new ValuesIdsStep(sc, cat), new RecordCreateRowsAction(sc), new AiTextStep(sc), new RecordBulkAction(sc), new AiAskAction(sc), new WorkflowStartAction(sc), new WorkflowExecuteAction(sc), new WorkflowTransitionAction(sc), new WorkflowMoveAction(sc), new ViewMoveAction(sc), new PreviewPinAction(sc), new RankUpAction(sc), new RankDownAction(sc), new RankReorderAction(sc), new RankSetScopeAction(sc), new FileUploadAction(null!, sc), new EditorImageAction(null!, null!, sc), new ImageSaveAction(null!, sc, cat), new FileDownloadAction(sc), new FileExportAction(sc), new RecordAttachAction(null!, sc),
            new DefinitionExportAction(sc), new DefinitionImportAction(sc), new ChangeSetAction(sc, ChangeSetAction.Ready), new ChangeSetAction(sc, ChangeSetAction.SendBack), new ChangeSetAction(sc, ChangeSetAction.Publish), new ChangeSetAction(sc, ChangeSetAction.Undo), new ChangeSetAction(sc, ChangeSetAction.Rename), new ChangeSetExportAction(sc),
            new GridViewSaveAction(sc), new GridViewDeleteAction(sc), new EntityImportAction(sc, cat, null!), new StagedImportStageAction(sc, null!), new StagedImportCommitAction(sc), new StagedImportDiscardAction(sc), new StagedImportRejectAction(sc), new StagedImportTemplateAction(sc), new StagedImportErrorsAction(sc), new OperationInvokeAction(sc, ops), new FunctionCallAction(sc), new FtpUploadAction(null!, sc), new AccessCheckAction(sc), new AccessRecordAction(sc), new RecordPostAction(sc), new RecordMergeAction(sc) };
    }

    /// <summary>SCRUM-1310: every row grant source the engine registrations add (EngineRegistrations.Imports.cs), so a world that reads granted record types reads them as the app does.</summary>
    public static IRowGrantSource[] RowGrantSources() => [new StagedImportReadGrant()];

    /// <summary>Every options provider Program.cs registers (no scope unless one is given).</summary>
    public static IDataSourceProvider[] OptionsProviders(EntityCatalog? entities = null, IServiceScopeFactory? scopes = null)
    {
        var cat = entities ?? EntityCatalog.Default();
        var sc = scopes!;
        var reader = new OperationReader(sc, OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly));
        return [new CodeImageProvider(), new RowsJsonProvider(), new LinkToProvider([new NotificationLinkTarget(), new PEMS.Web.Helpers.DocumentLinkTarget()]), new ObjectJsonProvider(), new RowsTreeProvider(), new WorkbookProvider(), new EntityOptionsProvider(sc, cat), new RecordOptionsProvider(sc), new RowsOptionsProvider(sc), new RoleOptionsProvider(sc), new UserOptionsProvider(sc), new OperationOptionsProvider(reader), new OperationFileProvider(reader), new PdfLayoutProvider(reader), new ComputedOptionsProvider(sc, ModuleQueries()), new FlowOptionsProvider(sc), new ModelTransitionOptionsProvider(sc), new RecordObjectProvider()];
    }

    /// <summary>The action handlers as a service provider: what the steps-row source reads its steps' handlers from.</summary>
    private static IServiceProvider StepServices(EntityCatalog cat, IServiceScopeFactory? scopes)
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        foreach (var h in ActionHandlers(cat, scopes)) services.AddSingleton(typeof(IActionHandler), h);
        return services.BuildServiceProvider();
    }

    /// <summary>Every grid provider Program.cs registers (no scope unless one is given).</summary>
    public static IGridDataProvider[] GridProviders(EntityCatalog? entities = null, IServiceScopeFactory? scopes = null)
    {
        var cat = entities ?? EntityCatalog.Default();
        var sc = scopes!;
        var reader = new OperationReader(sc, OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly));
        return [new FileAnalysisProvider(sc), new SemanticSearchProvider(sc), new FiguresProvider(sc), new GlobalSearchRowsProvider(sc), new FlowTasksProvider(sc), new NotificationsProvider(sc), new RuleMatchProvider(sc), new OrganizationSubordinatesProvider(sc), new FlowStatusesProvider(sc), new ActorFindingsProvider(sc), new RecordCodeMatchProvider(sc), new CalendarProvider(), new ActorResolutionProvider(sc), new RecordSetsProvider(sc), new AccountsProvider(sc), new EntityGridProvider(sc, cat), new EntityAggregateProvider(sc, cat), new RecordGridProvider(sc), new RecordAggregateProvider(sc), new RowsUnionProvider(sc), new RecordStepsProvider(sc), new RecordAuditProvider(sc), new RecordPairsProvider(sc), new RecordTextMatchProvider(sc), new RecordSimilarProvider(sc), new UserRowProvider(sc), new StepsRowProvider(StepServices(cat, scopes)), new RowsPipelineProvider(sc), new RecordChecksProvider(sc), new WorkflowRowsProvider(sc), new RecordWorkflowProvider(sc), new ModelWorkflowProvider(sc), new ModelViewProvider(sc), new ChangeSetsGridProvider(sc), new ChangeSetItemsGridProvider(sc), new ChangeSetCheckGridProvider(sc), new ComponentCatalogGridProvider(null!), new OperationGridProvider(reader), new DefinitionsGridProvider(sc), new DefinitionKindsGridProvider(sc, new DefinitionOwnership(null)), new DefinitionUsagesGridProvider(sc), new DefinitionLargestGridProvider(sc), new DefinitionGrowthGridProvider(sc), new DefinitionHealthGridProvider(sc), new OwnershipPreflightGridProvider(null!), new DefinitionVersionsGridProvider(sc), new DefinitionDiffGridProvider(sc), new GridViewsProvider(sc), new MigratorHistoryGridProvider(sc), new OperationArgumentsGridProvider(OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly)), new MenuTreeGridProvider(sc), new DefinitionSodGridProvider(sc), new DefinitionTranslationsGridProvider(sc), new DefinitionPayloadGridProvider(sc), new DefinitionSchemaGridProvider(sc), new DefinitionProblemsGridProvider(sc), new DefinitionUpstreamGridProvider(sc), new SlugAvailableProvider(sc), new OperationCatalogGridProvider(OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly)), new ComputedGridProvider(sc, ModuleQueries()), new RecordAttachmentsProvider(sc)];
    }

    /// <summary>SCRUM-1320/1321 (train 7): the named queries of the function home, as EngineRegistrations.Functions.cs registers them.</summary>
    public static PEMS.Application.Interfaces.INamedQuery[] ModuleQueries()
        => [.. EngineRegistrations.ModuleQueryTypes(typeof(EngineRegistrations).Assembly, EngineRegistrations.FunctionNamespace).Select(t => (PEMS.Application.Interfaces.INamedQuery)Activator.CreateInstance(t)!)];

    /// <summary>Train 7: the named functions of the function home, as EngineRegistrations.Functions.cs registers them (function.call finds them by name).</summary>
    public static PEMS.Application.Interfaces.INamedFunction[] ModuleFunctions()
        => [.. EngineRegistrations.ModuleFunctionTypes(typeof(EngineRegistrations).Assembly, EngineRegistrations.FunctionNamespace).Select(t => (PEMS.Application.Interfaces.INamedFunction)Activator.CreateInstance(t)!)];
}
