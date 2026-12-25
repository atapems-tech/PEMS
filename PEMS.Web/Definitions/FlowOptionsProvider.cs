using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2, P7): the flows a help picture can be drawn from, as options: <c>{ "kind": "provider", "provider": "flow-options" }</c>. One option per module that has exactly one
/// published model flow (value <c>module|model</c>) and one per active row of the old workflow tables (value
/// <c>Module|Category</c>, label <c>Module / Category (Name)</c>), the model flows first; an old row of a module that has a model flow is left out, since the picture is drawn from the flow.
/// It takes no parameter; the data source definition names who may read it.
/// </summary>
public sealed class FlowOptionsProvider(IServiceScopeFactory scopes) : IDataSourceProvider
{
    public string Key => "flow-options";
    public IReadOnlyCollection<string>? AllowedRoles => null;

    public IReadOnlyList<DefinitionFieldError> ValidateParameters(System.Text.Json.Nodes.JsonObject? parameters)
        => parameters is { Count: > 0 } ? [new("/" + parameters.First().Key, "unknown-property", "Def_Err_UnknownProperty", "flow-options takes no parameter.")] : [];

    /// <summary>The options of the model flows (<paramref name="flowKeys"/>: the keys of the published flows) and the old rows, in the order they are offered. Pure.</summary>
    public static IReadOnlyList<FieldOption> Options(IEnumerable<string> flowKeys, IEnumerable<(string Module, string Category, string Name)> oldRows)
    {
        var flows = flowKeys.Select(k => RecordSql.IsModelKey(k, out var module, out var model) ? (Module: module, Model: model) : default).Where(f => f.Module is not null)
            .GroupBy(f => f.Module, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() == 1).Select(g => g.First()).OrderBy(f => f.Module, StringComparer.Ordinal).ToList();
        var options = flows.Select(f => new FieldOption { Value = f.Module + "|" + f.Model, Label = TranslatableText.Literal(f.Module + " / " + f.Model) }).ToList();
        var drawn = flows.Select(f => f.Module).ToHashSet(StringComparer.OrdinalIgnoreCase);
        options.AddRange(oldRows.Where(r => !string.IsNullOrWhiteSpace(r.Module) && !drawn.Contains(r.Module.Trim()))
            .OrderBy(r => r.Module, StringComparer.Ordinal).ThenBy(r => r.Category, StringComparer.Ordinal)
            .Select(r => new FieldOption { Value = r.Module + "|" + r.Category, Label = TranslatableText.Literal(r.Module + " / " + r.Category + " (" + r.Name + ")") }));
        return options.GroupBy(o => o.Value, StringComparer.Ordinal).Select(g => g.First()).ToList();
    }

    public async Task<IReadOnlyList<FieldOption>> LoadAsync(DataSourceRequest request, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var published = await scope.ServiceProvider.GetRequiredService<IDefinitionStore>().ListPublishedAsync(SlugKinds.Workflow, "core", ct);
        var flows = published.Where(p => ModelFlow.Parse(p.Key, p.PayloadJson) is not null).Select(p => p.Key).ToList();
        var old = await scope.ServiceProvider.GetRequiredService<PEMSDbContext>().WorkflowDefinitions.AsNoTracking().Where(d => d.IsActive).Select(d => new { d.Module, d.Category, d.Name }).ToListAsync(ct);
        return Options(flows, old.Select(d => (d.Module, d.Category, d.Name)));
    }
}
