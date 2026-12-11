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
/// </summary>
public sealed class SlugAvailability(IDefinitionStore store)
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
                taken.UnionWith(Slug.SlugsIn((await PayloadAsync(SlugKinds.Model, module!, model!, ct))?["fields"]));
                break;
            case SlugKinds.Workflow:
                workflowExists = await store.GetPublishedAsync(SlugKinds.Workflow, Slug.Address(module, model), "core", ct) is not null && q.Self is null;
                break;
            case SlugKinds.Status:
                taken.UnionWith(Slug.SlugsIn((await PayloadAsync(SlugKinds.Workflow, module!, model!, ct))?["statuses"]));
                break;
            case SlugKinds.Transition:
                taken.UnionWith(Slug.SlugsIn((await PayloadAsync(SlugKinds.Workflow, module!, model!, ct))?["transitions"]));
                break;
            case SlugKinds.Choice:
                var field = ((await PayloadAsync(SlugKinds.Model, module!, model!, ct))?["fields"] as JsonArray ?? []).OfType<JsonObject>()
                    .FirstOrDefault(f => f["slug"] is JsonValue v && v.TryGetValue<string>(out var s) && s == parent);
                taken.UnionWith(Slug.SlugsIn(field?["choices"]));
                break;
        }
        if (q.Self is { Length: > 0 } self) taken.Remove(self.Trim());
        if (q.Taken is not null) taken.UnionWith(q.Taken.Select(t => t.Trim()).Where(t => t.Length > 0 && t != q.Self?.Trim()));
        return Slug.Check(q.Kind, slug, taken, workflowExists);
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private async Task<IEnumerable<string>> KeysAsync(string kind, CancellationToken ct)
        => (await store.ListPublishedAsync(kind, "core", ct)).Select(d => d.Key);

    /// <summary>The slugs of the definitions of a kind under a module (and a model; null = directly under the module).</summary>
    private async Task<IEnumerable<string>> ChildrenAsync(string kind, string module, string? model, CancellationToken ct)
    {
        var found = new List<string>();
        foreach (var key in await KeysAsync(kind, ct))
            if (Slug.TryParseKey(kind, key, out var m, out var x, out var s) && m == module && x == model) found.Add(s);
        return found;
    }

    private async Task<JsonObject?> PayloadAsync(string kind, string module, string model, CancellationToken ct)
    {
        var published = await store.GetPublishedAsync(kind, Slug.Address(module, model), "core", ct);
        if (published is null) return null;
        try { return JsonNode.Parse(published.PayloadJson) as JsonObject; }
        catch (JsonException) { return null; }
    }
}
