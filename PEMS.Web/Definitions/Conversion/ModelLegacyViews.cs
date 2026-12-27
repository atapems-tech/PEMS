using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Initialization;

namespace PEMS.Web.Definitions;

/// <summary>
/// the saved grid views of a converted module's old lists move to the model's list (views key <c>m.x</c>): the views key changes and the column keys of the
/// saved state (columns, sort, filters) take the model's (old field name to field slug through <c>legacy.columns</c> and the view's own <c>columns</c>; a
/// lookup, choice or status field is its label column, which neither sorts nor filters, so its sort and filter are dropped). A view whose name the model's list
/// already has for the same user or role stays where it is. Runs at start, after the schema; once moved, nothing matches the old key any more.
/// </summary>
public static class ModelLegacyViews
{
    /// <summary>Old grid key to new grid key, for a model with its legacy and the view.</summary>
    public static Dictionary<string, (string Key, bool Label)> KeyMap(ModelTable model, ModelLegacy legacy, ModelLegacyView view)
    {
        var map = new Dictionary<string, (string Key, bool Label)>(StringComparer.Ordinal);
        foreach (var (old, slug) in ModelLegacy.SystemColumns) map[char.ToLowerInvariant(old[0]) + old[1..]] = (slug, false);
        foreach (var (old, slug) in legacy.Columns.Concat(view.Columns))
        {
            var field = model.Fields.FirstOrDefault(f => f.Slug == slug);
            var label = field?.Type is "lookup" or "choice" or "status";
            map[old] = (label ? ModelDefaults.LabelColumn(slug) : slug, label);
        }
        foreach (var f in model.Fields)   // a field whose name did not change (title, note): a label column when it has one
            if (!map.ContainsKey(f.Slug) && f.Type is "lookup" or "choice" or "status") map[f.Slug] = (ModelDefaults.LabelColumn(f.Slug), true);
        return map;
    }

    /// <summary>The saved state of a grid view (<c>{ cols: [ { key, ... } ], sort: [ { key, desc } ], filters: { key: value }, search, density }</c>) with its
    /// column keys renamed; the text as it was when it does not parse.</summary>
    public static string Rename(string stateJson, IReadOnlyDictionary<string, (string Key, bool Label)> map)
    {
        JsonObject? state;
        try { state = JsonNode.Parse(stateJson) as JsonObject; }
        catch (JsonException) { return stateJson; }
        if (state is null) return stateJson;
        foreach (var col in Objects(state["cols"]))
            if (Str(col["key"]) is { } k && map.TryGetValue(k, out var to)) col["key"] = to.Key;
        if (state["sort"] is JsonArray sort)
        {
            foreach (var s in sort.OfType<JsonObject>().ToList())
            {
                if (Str(s["key"]) is not { } k || !map.TryGetValue(k, out var to)) continue;
                if (to.Label) sort.Remove(s); else s["key"] = to.Key;
            }
        }
        if (state["filters"] is JsonObject filters)
        {
            foreach (var (k, v) in filters.ToList())
            {
                if (!map.TryGetValue(k, out var to)) continue;
                filters.Remove(k);
                if (!to.Label) filters[to.Key] = v?.DeepClone();
            }
        }
        return state.ToJsonString();
    }

    public static async Task<IReadOnlyList<string>> ApplyAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var problems = new List<string>();
        var db = services.GetRequiredService<PEMSDbContext>();
        var moved = 0;
        foreach (var definition in await services.GetRequiredService<IDefinitionStore>().ListPublishedAsync(SlugKinds.Model, "core", ct))
        {
            if (ModelTable.From(definition) is not { Legacy: { Views.Count: > 0 } legacy } model) continue;
            foreach (var view in legacy.Views)
            {
                var rows = await db.GridSavedViews.Where(v => v.ViewsKey == view.Key).ToListAsync(ct);
                if (rows.Count == 0) continue;
                var map = KeyMap(model, legacy, view);
                foreach (var row in rows)
                {
                    if (await db.GridSavedViews.AnyAsync(v => v.ViewsKey == definition.Key && v.ScopeKind == row.ScopeKind && v.ScopeKey == row.ScopeKey
                        && v.Name == row.Name, ct))
                    {
                        problems.Add(InstallNote.Kept($"model {definition.Key}: the saved view '{row.Name}' of {row.ScopeKind} {row.ScopeKey} on the old list "
                            + $"{view.Key} is kept there; the model's list has a view of that name."));
                        continue;
                    }
                    row.ViewsKey = definition.Key;
                    row.StateJson = Rename(row.StateJson, map);
                    moved++;
                }
            }
        }
        if (moved > 0) await db.SaveChangesAsync(ct);
        if (moved > 0)
            services.GetService<ILoggerFactory>()?.CreateLogger("ModelLegacyViews")
                .LogInformation("Saved grid views moved to the lists of the models: {Count}.", moved);
        return problems;
    }
}
