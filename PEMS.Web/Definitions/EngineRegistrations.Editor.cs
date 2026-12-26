namespace PEMS.Web.Definitions;

/// <summary>SCRUM-1268: the registrations of the definition editor and the designers, and of what a page leaves out for its reader.</summary>
public static partial class EngineRegistrations
{
    static partial void AddEditor(IServiceCollection services)
    {
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.DefinitionPayloadGridProvider>();
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.DefinitionSchemaGridProvider>();   // SCRUM-1199
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.DefinitionProblemsGridProvider>();   // SCRUM-1200
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.DefinitionUpstreamGridProvider>();   // SCRUM-1201
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.DefinitionStateProvider>();   // SCRUM-1419: the graphical editor
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.FlowDiagramProvider>();
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.DefinitionCardsProvider>();
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.DefinitionLinesProvider>();
        services.AddSingleton<PEMS.Web.Definitions.IFormFieldsSource, PEMS.Web.Definitions.DefinitionPartFields>();   // SCRUM-1268: the inputs of the edited part of a definition
        services.AddScoped<PEMS.Application.Definitions.IDefinitionHydrator, PEMS.Web.Definitions.FormFieldsHydrator>();
        services.AddScoped<PEMS.Web.Definitions.DraftPreviews>();   // SCRUM-1269: drafts as they will look, with sample rows
        services.AddScoped<PEMS.Web.Definitions.HiddenFields>();   // SCRUM-1268: a page and an export leave out what the user may not read
        services.AddScoped<PEMS.Application.Definitions.IDefinitionHydrator, PEMS.Web.Definitions.HiddenFieldsHydrator>();
    }
}
