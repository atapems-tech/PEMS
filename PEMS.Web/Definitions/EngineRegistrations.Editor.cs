namespace PEMS.Web.Definitions;

/// <summary>The registrations of the definition editor and the designers, and of what a page leaves out for its reader.</summary>
public static partial class EngineRegistrations
{
    static partial void AddEditor(IServiceCollection services)
    {
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.DefinitionPayloadGridProvider>();
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.DefinitionSchemaGridProvider>();
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.DefinitionProblemsGridProvider>();
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.DefinitionUpstreamGridProvider>();
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.DefinitionStateProvider>();   // the graphical editor
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.FlowDiagramProvider>();
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.DefinitionCardsProvider>();
        services.AddSingleton<PEMS.Web.Definitions.IGridDataProvider, PEMS.Web.Definitions.DefinitionLinesProvider>();
        // the inputs of the edited part of a definition
        services.AddSingleton<PEMS.Web.Definitions.IFormFieldsSource, PEMS.Web.Definitions.DefinitionPartFields>();
        services.AddScoped<PEMS.Application.Definitions.IDefinitionHydrator, PEMS.Web.Definitions.FormFieldsHydrator>();
        services.AddScoped<PEMS.Application.Definitions.IDefinitionHydrator, PEMS.Web.Definitions.ChoicesHydrator>();   // the choices a page or form names
        services.AddScoped<PEMS.Application.Definitions.IDefinitionHydrator, PEMS.Web.Definitions.FormDefaultsHydrator>();   // a start value from a setting
        services.AddScoped<PEMS.Web.Definitions.DraftPreviews>();   // drafts as they will look, with sample rows
        services.AddScoped<PEMS.Web.Definitions.HiddenFields>();   // a page and an export leave out what the user may not read
        services.AddScoped<PEMS.Application.Definitions.IDefinitionHydrator, PEMS.Web.Definitions.HiddenFieldsHydrator>();
    }
}
