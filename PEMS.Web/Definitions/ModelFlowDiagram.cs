using PEMS.Application.Definitions;
using PEMS.Application.DTOs;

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
    public static async Task<HelpVisualRenderDto?> DrawAsync(IDefinitionStore? store, string module, string category, string languageCode, CancellationToken ct = default)
        => store is not null && await FindAsync(store, module, ct) is { } found ? Build(found.Flow, module, category, found.Version, languageCode) : null;

    /// <summary>The picture of <paramref name="flow"/> in <paramref name="languageCode"/> (fa, else en).</summary>
    public static HelpVisualRenderDto Build(ModelFlow flow, string module, string category, int version, string languageCode)
    {
        var lang = languageCode == "fa" ? "fa" : "en";
        var live = flow.Statuses.Where(s => !s.Retired).ToList();
        var nodes = live.Select(s => new HelpVisualRenderNode { Id = s.Slug, Label = s.Title(lang), IconCssClass = s.Vote is not null ? "bi-diagram-3" : "bi-arrow-right-circle" }).ToList();
        var edges = flow.Transitions.Where(t => !t.Retired && flow.Status(t.To) is { Retired: false })
            .SelectMany(t => t.From.Where(f => live.Any(s => s.Slug == f)).Select(f => new HelpVisualRenderEdge
            {
                FromNodeId = f,
                ToNodeId = t.To,
                Label = t.Title(lang),
                Kind = flow.Status(t.To) is { Final: true } ? "terminal" : "normal",
            }))
            .ToList();
        return new HelpVisualRenderDto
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
