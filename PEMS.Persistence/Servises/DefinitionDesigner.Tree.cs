using System.Globalization;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;

namespace PEMS.Persistence.Services;

/// <summary>The modules and models beside the work: what belongs to what, and where a change waits to be published.</summary>
public sealed partial class DefinitionDesigner
{
    public async Task<List<TreeRow>> TreeAsync(string? module = null, string? culture = null)
    {
        var persian = DefinitionChanges.IsPersian(culture);
        var modules = await ModulesAsync();
        if (Clean(module) is not { } only)
        {
            var waiting = await WaitingAsync();
            return modules.Select(m => Row(m, m.Draft || waiting.Any(k => ModuleOf(k) == m.Module))).ToList();
        }
        var rows = new List<TreeRow> { new("", "", "", Say(persian, "studio.allModules"), "bi-arrow-90deg-up", 0, false) };
        if (modules.FirstOrDefault(m => m.Module == only) is not { } chosen) return rows;
        rows.Add(Row(chosen, chosen.Draft));
        rows.AddRange(await ModelRowsAsync(only, culture));
        return rows;

        TreeRow Row(ModuleRow m, bool draft) => new(m.Module, m.Module, "", persian ? m.Fa : m.En, "bi-box", 0, draft);
        static string ModuleOf(string key) => key.Split('.')[0];
    }

    private async Task<List<TreeRow>> ModelRowsAsync(string module, string? culture)
    {
        var models = (await OfModuleAsync(module, SlugKinds.Model)).ToDictionary(d => d.Key, d => TitleOr(d.Key, ParseOrNull(d.TitleJson), culture));
        var parents = await ParentsAsync(models.Keys);
        var waiting = await WaitingAsync();
        var byName = StringComparer.Create(CultureInfo.GetCultureInfo(DefinitionChanges.IsPersian(culture) ? "fa" : "en"), ignoreCase: true);
        var (rows, seen) = (new List<TreeRow>(), new HashSet<string>(StringComparer.Ordinal));
        void Add(IEnumerable<string> keys, int depth)
        {
            foreach (var key in keys.OrderBy(k => models[k], byName))
            {
                if (!seen.Add(key)) continue;
                rows.Add(new(key, module, key, models[key], depth == 1 ? "bi-table" : "bi-list-nested", depth, waiting.Contains(key)));
                Add(models.Keys.Where(k => parents.GetValueOrDefault(k) == key), depth + 1);
            }
        }
        Add(models.Keys.Where(k => !parents.ContainsKey(k)), 1);
        Add(models.Keys, 1);   // models that point to each other stand under none
        return rows;
    }

    /// <summary>The model each of these models is a line of: one without a place in the menu whose records need a record of that model.</summary>
    private async Task<Dictionary<string, string>> ParentsAsync(IReadOnlyCollection<string> models)
    {
        if (store is null) return [];
        var menus = (await store.ListPublishedAsync(MenuSection.Kind)).Select(m => m.Key).ToHashSet(StringComparer.Ordinal);
        var parents = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var model in (await store.ListPublishedAsync(SlugKinds.Model)).Where(m => models.Contains(m.Key)
            && !menus.Contains(MenuSection.KeyOf(SlugKinds.Model, m.Key))))
        {
            var needed = Items(ServedDefinitions.Parse(model.PayloadJson), "fields").FirstOrDefault(f => Str(f["type"]) == "lookup" && On(f["required"]));
            if (Str(needed?["target"]) is { } target && target != model.Key && models.Contains(target)) parents[model.Key] = target;
        }
        return parents;
    }

    /// <summary>The models with changes nobody published, in themselves or in a workflow of theirs.</summary>
    private async Task<HashSet<string>> WaitingAsync()
    {
        var waiting = (await AllAsync(SlugKinds.Model)).Where(d => d.HasDraft).Select(d => d.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var flow in (await AllAsync(SlugKinds.Flow)).Where(d => d.HasDraft))
            waiting.Add((await FlowsOfModel.ModelOfAsync(definitions, $"{flow.AppKey}:{SlugKinds.Flow}:{flow.Key}")).Split(':', 3)[^1]);
        return waiting;
    }

    /// <summary>The definitions of a kind that belong to a module: by their key, or because the module lists them.</summary>
    private async Task<List<DefinitionSummary>> OfModuleAsync(string module, string kind)
    {
        var contents = new ModuleContents();
        if (await ReadAsync(Stored(module)) is { Current: { } root }) contents.Add(module, root);
        return (await AllAsync(kind)).Where(d => contents.ModuleOf(kind, d.Key) == module).OrderBy(d => d.Key, StringComparer.Ordinal).ToList();
    }
}
