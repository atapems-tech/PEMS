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
        var handlerServices = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        foreach (var h in others) handlerServices.AddSingleton(typeof(IActionHandler), h);
        var steps = new StepsAction(handlerServices.BuildServiceProvider(), null!);
        return
        [
            new FormDefinitionKind(reader), new PageDefinitionKind(registry, catalog), new LayoutDefinitionKind(), new ViewDefinitionKind(), new ThemeDefinitionKind(), new RouteDefinitionKind(), new ComponentDefinitionKind(registry), new PEMS.Application.Definitions.ReferenceDataKind(), new RecordTypeKind(), new PermissionSetKind(), new WorkflowDefinitionKind(), new HelpArticleKind(), new ModuleDefinitionKind(), new ModelDefinitionKind(), new ScreenDefinitionKind(), new PEMS.Web.Navigation.MenuDefinitionKind(),
            new DataSourceDefinitionKind(OptionsProviders(cat), GridProviders(cat)),
            new ActionDefinitionKind([.. others, steps])
        ];
    }

    /// <summary>Every action handler Program.cs registers (no scope: only their keys, roles and parameter checks are used), so a shipped action that names one validates (action.steps validates each step against them too: the shipped warehouses-create-with-location uses it).</summary>
    public static IActionHandler[] ActionHandlers(EntityCatalog? entities = null)
    {
        var cat = entities ?? EntityCatalog.Default();
        var ops = OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly);
        return new IActionHandler[] { new EntityCreateAction(null!, cat), new EntityCreateManyAction(null!, cat), new EntityUpdateAction(null!, cat), new EntityDeleteAction(null!, cat), new EntityToggleAction(null!, cat), new RecordCreateAction(null!), new RecordUpdateAction(null!), new RecordSaveAction(null!), new RecordCreateFromAction(null!), new RecordDeleteAction(null!), new RecordToggleAction(null!), new WorkflowStartAction(null!), new WorkflowExecuteAction(null!), new WorkflowTransitionAction(null!), new FileUploadAction(null!, null!), new ImageSaveAction(null!, null!, cat), new FileDownloadAction(null!), new FileExportAction(null!),
            new DefinitionExportAction(null!), new DefinitionImportAction(null!), new ChangeSetAction(null!, ChangeSetAction.Ready), new ChangeSetAction(null!, ChangeSetAction.SendBack), new ChangeSetAction(null!, ChangeSetAction.Publish), new ChangeSetAction(null!, ChangeSetAction.Undo), new ChangeSetAction(null!, ChangeSetAction.Rename), new ChangeSetExportAction(null!),
            new GridViewSaveAction(null!), new GridViewDeleteAction(null!), new EntityImportAction(null!, cat, null!), new StagedImportStageAction(null!, null!), new StagedImportCommitAction(null!), new StagedImportDiscardAction(null!), new OperationInvokeAction(null!, ops) };
    }

    /// <summary>Every options provider Program.cs registers (no scope: only their keys and roles are used).</summary>
    public static IDataSourceProvider[] OptionsProviders(EntityCatalog? entities = null)
    {
        var cat = entities ?? EntityCatalog.Default();
        var reader = new OperationReader(null!, OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly));
        return [new EntityOptionsProvider(null!, cat), new RecordOptionsProvider(null!), new UserOptionsProvider(null!), new OperationOptionsProvider(reader), new OperationFileProvider(reader), new PdfLayoutProvider(reader)];
    }

    /// <summary>Every grid provider Program.cs registers (no scope: only their keys and roles are used).</summary>
    public static IGridDataProvider[] GridProviders(EntityCatalog? entities = null)
    {
        var cat = entities ?? EntityCatalog.Default();
        var reader = new OperationReader(null!, OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly));
        return [new EntityGridProvider(null!, cat), new EntityAggregateProvider(null!, cat), new RecordGridProvider(null!), new RecordAggregateProvider(null!), new RecordWorkflowProvider(null!), new ModelWorkflowProvider(null!), new ChangeSetsGridProvider(null!), new ChangeSetItemsGridProvider(null!), new ChangeSetCheckGridProvider(null!), new ComponentCatalogGridProvider(null!), new OperationGridProvider(reader), new DefinitionsGridProvider(null!), new DefinitionKindsGridProvider(null!, new DefinitionOwnership(null)), new DefinitionUsagesGridProvider(null!), new DefinitionLargestGridProvider(null!), new DefinitionGrowthGridProvider(null!), new DefinitionHealthGridProvider(null!), new OwnershipPreflightGridProvider(null!), new DefinitionVersionsGridProvider(null!), new DefinitionDiffGridProvider(null!), new GridViewsProvider(null!), new MigratorHistoryGridProvider(null!), new OperationArgumentsGridProvider(OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly)), new MenuTreeGridProvider(null!), new DefinitionSodGridProvider(null!), new DefinitionTranslationsGridProvider(null!), new DefinitionPayloadGridProvider(null!), new DefinitionSchemaGridProvider(null!), new DefinitionProblemsGridProvider(null!), new DefinitionUpstreamGridProvider(null!), new SlugAvailableProvider(null!), new OperationCatalogGridProvider(OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly))];
    }
}
