using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1250 (E12): the help picture of a model flow (<c>WorkflowDiagram</c>): one node per live status (its own title in the language asked, a vote status drawn as parallel), one edge per live
/// transition and status it leaves (its own title; <c>terminal</c> when it reaches a final status). <see cref="FindAsync"/> picks the flow of an old (module, category) pair: the one published
/// model flow whose module slug is the old module name (any case); none or several leave the help to the old workflow tables. Pure apart from the store read.
/// </summary>
public static class ModelFlowDiagram
{
    /// <summary>The one published model flow of <paramref name="module"/> (the model's module slug equal to it, any case) with its version; null for none or several.</summary>
    public static async Task<(ModelFlow Flow, int Version)?> FindAsync(IDefinitionStore store, string? module, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(module)) return null;
        (ModelFlow Flow, int Version)? found = null;
        foreach (var published in await store.ListPublishedAsync(SlugKinds.Workflow, "core", ct))
        {
            if (!RecordSql.IsModelKey(published.Key, out var owner, out _) || !string.Equals(owner, module.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            if (ModelFlow.Parse(published.Key, published.PayloadJson) is not { } flow) continue;
            if (found is not null) return null;   // several flows: which one the old pair meant is not known, so the old tables answer
            found = (flow, published.VersionNumber);
        }
        return found;
    }

    /// <summary>The picture of the one model flow of <paramref name="module"/> (<see cref="FindAsync"/>); null with no store or no such flow, so the old workflow tables answer.</summary>
    public static async Task<FlowPicture?> DrawAsync(IDefinitionStore? store, string module, string category, string languageCode, CancellationToken ct = default)
        => store is not null && await FindAsync(store, module, ct) is { } found ? Build(found.Flow, module, category, found.Version, languageCode) : null;

    /// <summary>The picture of <paramref name="flow"/> in <paramref name="languageCode"/> (fa, else en).</summary>
    public static FlowPicture Build(ModelFlow flow, string module, string category, int version, string languageCode)
    {
        var lang = languageCode == "fa" ? "fa" : "en";
        var live = flow.Statuses.Where(s => !s.Retired).ToList();
        var nodes = live.Select(s => new FlowPictureNode { Id = s.Slug, Label = s.Title(lang), IconCssClass = s.Vote is not null ? "bi-diagram-3" : "bi-arrow-right-circle" }).ToList();
        var edges = flow.Transitions.Where(t => !t.Retired && flow.Status(t.To) is { Retired: false })
            .SelectMany(t => t.From.Where(f => live.Any(s => s.Slug == f)).Select(f => new FlowPictureEdge
            {
                FromNodeId = f,
                ToNodeId = t.To,
                Label = t.Title(lang),
                Kind = flow.Status(t.To) is { Final: true } ? "terminal" : "normal",
            }))
            .ToList();
        return new FlowPicture
        {
            VisualType = "WorkflowDiagram",
            LanguageCode = lang,
            Nodes = nodes,
            Edges = edges,
            SourceWorkflowModule = module,
            SourceWorkflowCategory = category,
            SourceWorkflowVersion = version,
        };
    }
}

/// <summary>
/// SCRUM-1250 (wave 2, P7): the flows a help picture can be drawn from, as options: <c>{ "kind": "provider", "provider": "flow-options" }</c>. One option per module that has exactly one
/// published model flow (the flow <see cref="ModelFlowDiagram.FindAsync"/> finds for it: value <c>module|model</c>) and one per active row of the old workflow tables (value
/// <c>Module|Category</c>, label <c>Module / Category (Name)</c>), the model flows first; an old row of a module that has a model flow is left out, since the picture is drawn from the flow.
/// It takes no parameter; the data source definition names who may read it.
/// </summary>
public sealed class FlowOptionsProvider(IServiceScopeFactory scopes) : IDataSourceProvider
{
    public const int MaxOptions = 2000;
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
        return options.GroupBy(o => o.Value, StringComparer.Ordinal).Select(g => g.First()).Take(MaxOptions).ToList();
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

/// <summary>SCRUM-1250 (wave 2): the picture of a flow as <see cref="ModelFlowDiagram.Build"/> draws it: its nodes and edges in one language, and the flow it was drawn from.</summary>
public sealed class FlowPicture
{
    public string VisualType { get; set; } = "";
    public string LanguageCode { get; set; } = "en";
    public List<FlowPictureNode> Nodes { get; set; } = new();
    public List<FlowPictureEdge> Edges { get; set; } = new();
    public string? SourceWorkflowModule { get; set; }
    public string? SourceWorkflowCategory { get; set; }
    public int? SourceWorkflowVersion { get; set; }
}

/// <summary>One node of a <see cref="FlowPicture"/>: a status.</summary>
public sealed class FlowPictureNode
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string? IconCssClass { get; set; }
}

/// <summary>One edge of a <see cref="FlowPicture"/>: a transition from one status (terminal when it reaches a final one).</summary>
public sealed class FlowPictureEdge
{
    public string FromNodeId { get; set; } = "";
    public string? ToNodeId { get; set; }
    public string Label { get; set; } = "";
    public string Kind { get; set; } = "normal";
}
