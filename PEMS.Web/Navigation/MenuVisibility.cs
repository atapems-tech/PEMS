using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Web.Navigation;

/// <summary>
/// SCRUM-1387: which entries of the side menu a set of roles sees. It is worked out, never written: a link shows when the check that guards its address
/// lets the roles in
/// (<see cref="DefinitionPipeline.MayOpenAsync"/>) and, for a page that is open to everyone, when they may read one of the sources it shows; a submenu
/// shows when it has a link to show. The own condition of an entry comes on top, for what the page cannot know. What an administrator set per role is asked
/// last: Hide takes the entry (and all under it) from that role, Show lifts the own condition of an entry, never the check of its page. Hidden is not
/// refused: nothing here decides about a request. The rights are read once.
/// </summary>
public sealed class MenuVisibility(DefinitionPipeline pipeline, DataSourceExecutor sources, IDefinitionStore store, IDefinitionAccess access,
    INavigationVisibilityOverrideService overrides,
    PEMSDbContext db, IServiceProvider services)
{
    /// <summary>The levels of the menu below the top (submenu, subheading, link); a wrong parent chain ends there.</summary>
    public const int MaxDepth = 3;

    private static readonly IReadOnlyCollection<string> Nobody = [];

    /// <summary>The keys of the entries <paramref name="roles"/> see.</summary>
    /// <param name="withOverrides">False: as if no administrator had set anything for a role (the default the visibility page shows).</param>
    public async Task<HashSet<string>> KeysAsync(IReadOnlyList<NavigationMenuItemDto> items, IReadOnlyCollection<string> roles, bool withOverrides = true,
        CancellationToken ct = default)
    {
        var set = (withOverrides ? await overrides.GetOverridesForRoleNamesAsync(roles) : []).Where(o => o.ItemKey is null)
            .ToLookup(o => o.ModuleKey, StringComparer.Ordinal);
        var byParent = items.ToLookup(i => i.ParentKey ?? "");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        using var _ = (await RoleRights.ReadAsync(db, roles, ct)).Use();

        async Task<bool> LevelAsync(string parent, IReadOnlyCollection<string> left, IReadOnlyCollection<string> lifting, int depth)
        {
            var any = false;
            foreach (var item in byParent[parent])
            {
                var mine = set[item.Key].ToLookup(o => o.IsVisible, o => o.RoleName);
                var may = left.Except(mine[false], StringComparer.Ordinal).ToList();
                if (may.Count == 0 && left.Count > 0) continue;   // hidden for every role that is left
                var lifts = lifting.Concat(mine[true]).ToList();
                var shows = item.Kind == NavigationMenuItemKinds.Link
                    ? await ShowsAsync(item, may, lifts.Any(may.Contains), ct)
                    : depth < MaxDepth && item.VisibilityRule.Length > 0 && await LevelAsync(item.Key, may, lifts, depth + 1);
                if (shows) any = keys.Add(item.Key);
            }
            return any;
        }

        await LevelAsync("", roles, Nobody, 0);
        return keys;
    }

    private async Task<bool> ShowsAsync(NavigationMenuItemDto item, IReadOnlyCollection<string> roles, bool lifted, CancellationToken ct)
    {
        var opens = await OpensAsync(item, ct);
        if (!(lifted && opens is not null) && !await ConditionAsync(item.VisibilityRule, roles, ct)) return false;
        // no page of a definition: only its own condition can say something; a shipped entry without one leads nowhere (its module is switched off)
        if (opens is null) return !item.IsSystem || item.VisibilityRule != NavigationVisibilityRules.Always;
        if (!await pipeline.MayOpenAsync(opens with { Roles = roles }, ct)) return false;
        return opens.Kind != "page" || !await pipeline.MayOpenAsync(opens, ct) || await ReadsAsync(opens, roles, ct);
    }

    /// <summary>
    /// For a page everyone may open: whether these roles find something on it. They do when they may read a source that not everyone reads; else no source
    /// may be guarded, and a list whose model gives its rows to some roles only is no reason to come when nothing beside it is open.
    /// </summary>
    private async Task<bool> ReadsAsync(PipelineRequest page, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        if (await store.GetPublishedAsync(page.Kind, page.Key, page.AppKey, ct) is not { } published
            || JsonNode.Parse(published.PayloadJson) is not JsonObject payload) return false;
        payload.Remove(PageDetails.Property);   // the page of one record is another address
        var (guarded, open, empty) = (false, false, false);
        foreach (var source in await SourcesAsync(payload, page.AppKey, ct))
        {
            var forbidden = await sources.AccessAsync(source, page.Culture, Nobody, null, page.AppKey, ct) == DataStatus.Forbidden;
            if (!forbidden && await HasRowsForAsync(source, page.AppKey, Nobody, ct)) { open = true; continue; }
            if (await sources.AccessAsync(source, page.Culture, roles, null, page.AppKey, ct) == DataStatus.Ok
                && await HasRowsForAsync(source, page.AppKey, roles, ct)) return true;
            guarded |= forbidden;
            empty = true;
        }
        return !guarded && (open || !empty);
    }

    /// <summary>False when the source lists the rows of a model whose row access has nothing for these roles, so it is always empty for them.</summary>
    private async Task<bool> HasRowsForAsync(string source, string app, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        if (await store.GetPublishedAsync("data-source", source, app, ct) is not { } published) return true;
        var parameters = DataSourceExecutor.ParametersOf(JsonNode.Parse(published.PayloadJson)?["parameters"]);
        return !parameters.ContainsKey("recordType") || RecordAccess.AllRows(parameters)
            || (await RecordFieldGrants.GateAsync(services, parameters, roles, ct)).Type is not { } type || RecordRowAccess.Opens(type, roles);
    }

    /// <summary>The sources a page shows: those of its parts, and those of the tables of the models that stand in it (<c>def:&lt;key&gt;</c>,
    /// SCRUM-1428).</summary>
    private async Task<IEnumerable<string>> SourcesAsync(JsonObject page, string app, CancellationToken ct)
    {
        var (seen, left) = (new HashSet<DefinitionRef>(), new Queue<DefinitionRef>(PageDefinitionKind.ReferencesOf(page.ToJsonString())));
        while (left.TryDequeue(out var used))
            if (seen.Add(used) && used.ToKind == "component-definition" && await store.GetPublishedAsync("component", used.ToKey, app, ct) is { } table)
                foreach (var its in ComponentDefinitionKind.ReferencesOf(table.PayloadJson)) left.Enqueue(its);
        return seen.Where(r => r.ToKind == "data-source").Select(r => r.ToKey).Distinct(StringComparer.Ordinal);
    }

    /// <summary>What the address of a link opens, asked for nobody; null when it is no page or form of a definition.</summary>
    private async Task<PipelineRequest?> OpensAsync(NavigationMenuItemDto item, CancellationToken ct)
    {
        var path = item.ExternalPath?.Split('?')[0];
        var parts = (await ModelAddresses.HostOfAsync(services, path, ct: ct) ?? path)?.Split('?')[0].Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts is not ["p" or "f", _, ..]) return null;
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (parts.Length > 2) values["id"] = parts[2];
        return new PipelineRequest(parts[0] == "p" ? "page" : "form", parts[1], "core",
            CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, Nobody, null, values);
    }

    /// <summary>The own condition of an entry (<see cref="MenuDefinitions.Condition"/>): <c>|</c> = any of them, <c>&amp;</c> = all of them; a term nobody
    /// knows is false.</summary>
    private async Task<bool> ConditionAsync(string rule, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        async Task<bool> HoldsAsync(string term) => term.Split(':', 2) switch
        {
            [NavigationVisibilityRules.Always] => true,
            ["Role", var role] => roles.Contains(role, StringComparer.OrdinalIgnoreCase),
            ["Perm" or "RoleAction", var permission] => await access.CanOpenAsync(permission, roles, ct),
            _ => false,
        };
        foreach (var any in rule.Split('|', StringSplitOptions.TrimEntries))
        {
            var all = true;
            foreach (var term in any.Split('&', StringSplitOptions.TrimEntries)) all = all && await HoldsAsync(term);
            if (all) return true;
        }
        return false;
    }
}
