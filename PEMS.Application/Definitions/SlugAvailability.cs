using System.Text.Json;
using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>What a slug check asks: the kind, where the item sits (module, model, parent field), the slug or the English name, the item itself when it is edited, and siblings only the form knows.</summary>
public sealed record SlugQuery(string Kind, string? Module, string? Model, string? Parent, string? Slug, string? Name = null, string? Self = null, IReadOnlyCollection<string>? Taken = null);

/// <summary>
/// SCRUM-1252 (design §3.4d rule 3): is a slug free among its siblings, and the first free one. The siblings come from the published definitions of the four kinds through the definition
/// store (which reads <c>[admin]</c> first, then the old tables), so the check knows no module:
/// a module among the modules; a model among the models of its module and its module screens; a screen among the screens of its model, or a module screen among the module's screens
/// and models; a field among the fields of its model; one workflow per model; a status or a transition among those of its model's workflow; a choice among the choices of its field.
/// SCRUM-1265: with <paramref name="drafts"/>, the siblings that exist only as drafts count too (a module, model or screen created but not published yet, and the fields, statuses,
/// transitions and choices of the open draft of a model or workflow), so a create form no longer relies on the slugs it passes in <c>taken</c>.
/// </summary>
public sealed class SlugAvailability(IDefinitionStore store, ISlugDrafts? drafts = null)
{
    public async Task<SlugCheck> CheckAsync(SlugQuery q, CancellationToken ct = default)
    {
        var slug = string.IsNullOrWhiteSpace(q.Slug) ? Slug.FromName(q.Name) : q.Slug.Trim();
        if (!SlugKinds.IsKnown(q.Kind)) return new SlugCheck(slug, false, null, SlugProblem.NoParent);
        var module = Clean(q.Module);
        var model = Clean(q.Model);
        var parent = Clean(q.Parent);
        var needsModule = q.Kind != SlugKinds.Module;
        var needsModel = q.Kind is SlugKinds.Field or SlugKinds.Workflow or SlugKinds.Status or SlugKinds.Transition or SlugKinds.Choice;
        if (needsModule && module is null || needsModel && model is null || q.Kind == SlugKinds.Choice && parent is null)
            return new SlugCheck(slug, false, null, SlugProblem.NoParent);

        var taken = new HashSet<string>(StringComparer.Ordinal);
        var workflowExists = false;
        switch (q.Kind)
        {
            case SlugKinds.Module:
                foreach (var key in await KeysAsync(SlugKinds.Module, ct)) if (Slug.TryParseKey(SlugKinds.Module, key, out var m, out _, out _)) taken.Add(m);
                break;
            case SlugKinds.Model:
                taken.UnionWith(await ChildrenAsync(SlugKinds.Model, module!, null, ct));
                taken.UnionWith(await ChildrenAsync(SlugKinds.Screen, module!, null, ct));   // module screens live at /m/<slug> like the models
                break;
            case SlugKinds.Screen:
                taken.UnionWith(await ChildrenAsync(SlugKinds.Screen, module!, model, ct));
                if (model is null) taken.UnionWith(await ChildrenAsync(SlugKinds.Model, module!, null, ct));
                break;
            case SlugKinds.Field:
                foreach (var payload in await PayloadsAsync(SlugKinds.Model, module!, model!, ct)) taken.UnionWith(Slug.SlugsIn(payload["fields"]));
                break;
            case SlugKinds.Workflow:
                var flow = Slug.Address(module, model);
                workflowExists = q.Self is null && (await store.GetPublishedAsync(SlugKinds.Workflow, flow, "core", ct) is not null
                    || drafts is not null && (await drafts.KeysAsync(SlugKinds.Workflow, "core", ct)).Contains(flow, StringComparer.Ordinal));
                break;
            case SlugKinds.Status:
                foreach (var payload in await PayloadsAsync(SlugKinds.Workflow, module!, model!, ct)) taken.UnionWith(Slug.SlugsIn(payload["statuses"]));
                break;
            case SlugKinds.Transition:
                foreach (var payload in await PayloadsAsync(SlugKinds.Workflow, module!, model!, ct)) taken.UnionWith(Slug.SlugsIn(payload["transitions"]));
                break;
            case SlugKinds.Choice:
                foreach (var payload in await PayloadsAsync(SlugKinds.Model, module!, model!, ct))
                {
                    var field = (payload["fields"] as JsonArray ?? []).OfType<JsonObject>()
                        .FirstOrDefault(f => f["slug"] is JsonValue v && v.TryGetValue<string>(out var s) && s == parent);
                    taken.UnionWith(Slug.SlugsIn(field?["choices"]));
                }
                break;
        }
        if (q.Self is { Length: > 0 } self) taken.Remove(self.Trim());
        if (q.Taken is not null) taken.UnionWith(q.Taken.Select(t => t.Trim()).Where(t => t.Length > 0 && t != q.Self?.Trim()));
        return Slug.Check(q.Kind, slug, taken, workflowExists);
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>The keys of the definitions of a kind: the published ones, and (SCRUM-1265) every one that exists only as a draft.</summary>
    private async Task<IEnumerable<string>> KeysAsync(string kind, CancellationToken ct)
    {
        var keys = (await store.ListPublishedAsync(kind, "core", ct)).Select(d => d.Key).ToHashSet(StringComparer.Ordinal);
        if (drafts is not null) keys.UnionWith(await drafts.KeysAsync(kind, "core", ct));
        return keys;
    }

    /// <summary>The slugs of the definitions of a kind under a module (and a model; null = directly under the module).</summary>
    private async Task<IEnumerable<string>> ChildrenAsync(string kind, string module, string? model, CancellationToken ct)
    {
        var found = new List<string>();
        foreach (var key in await KeysAsync(kind, ct))
            if (Slug.TryParseKey(kind, key, out var m, out var x, out var s) && m == module && x == model) found.Add(s);
        return found;
    }

    /// <summary>The published payload of a model or workflow and (SCRUM-1265) its open draft: a slug either of them holds is taken (a published one keeps its column or status).</summary>
    private async Task<IReadOnlyList<JsonObject>> PayloadsAsync(string kind, string module, string model, CancellationToken ct)
    {
        var key = Slug.Address(module, model);
        var found = new List<JsonObject>();
        if (Parse((await store.GetPublishedAsync(kind, key, "core", ct))?.PayloadJson) is { } published) found.Add(published);
        if (drafts is not null && Parse(await drafts.DraftPayloadAsync(kind, key, "core", ct)) is { } draft) found.Add(draft);
        return found;
    }

    private static JsonObject? Parse(string? json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try { return JsonNode.Parse(json) as JsonObject; }
        catch (JsonException) { return null; }
    }
}

/// <summary>SCRUM-1265: the definitions the slug check counts besides the published ones: every key of a kind that exists in the store (a draft that was never published included) and the
/// payload of a definition's open draft.</summary>
public interface ISlugDrafts
{
    Task<IReadOnlyList<string>> KeysAsync(string kind, string appKey, CancellationToken ct = default);

    /// <summary>The payload of the open draft of the definition, or null when it has none.</summary>
    Task<string?> DraftPayloadAsync(string kind, string key, string appKey, CancellationToken ct = default);
}

/// <summary>SCRUM-1265: <see cref="ISlugDrafts"/> over the definition service (the store's write side, where drafts live).</summary>
public sealed class DefinitionSlugDrafts(IDefinitionService definitions) : ISlugDrafts
{
    private const int PageSize = 500;

    public async Task<IReadOnlyList<string>> KeysAsync(string kind, string appKey, CancellationToken ct = default)
    {
        var keys = new List<string>();
        for (var page = 1; ; page++)
        {
            var found = await definitions.ListAsync(new DefinitionListQuery(kind, appKey, null, null, [], page, PageSize), ct);
            keys.AddRange(found.Items.Where(d => d.Kind == kind && d.AppKey == appKey).Select(d => d.Key));
            if (found.Items.Count < PageSize || page * PageSize >= found.Total) return keys;
        }
    }

    public async Task<string?> DraftPayloadAsync(string kind, string key, string appKey, CancellationToken ct = default)
    {
        var item = (await definitions.ListAsync(new DefinitionListQuery(kind, appKey, key, null, [], 1, 50), ct)).Items
            .FirstOrDefault(d => d.Kind == kind && d.Key == key && d.AppKey == appKey);
        if (item is not { HasDraft: true }) return null;
        var draft = await definitions.GetDraftAsync(item.Id, ct);
        return draft.Success ? draft.Value!.PayloadJson : null;
    }
}
