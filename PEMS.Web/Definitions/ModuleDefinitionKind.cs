using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1030 (ADR-0017): the switch of a module as a definition: <c>module/core/{module}.json</c>, key = the module key, payload <c>{ "enabled": true | false }</c>.
/// <see cref="ModuleSwitch"/> reads the published ones; an administrator switches a module by publishing its definition (no setting in env).
/// SCRUM-1252 (design §3.4c): a module of the redesign keeps the same kind and key (its slug) and may also carry <c>order</c> (its place in the menu) and <c>license</c> (the licence key that
/// switches it on); publishing it creates its SQL schema (<see cref="ModelSchemaOnPublish"/>).
/// SCRUM-1250 (wave 2f): <c>settings</c> are the groups the shell reads (<see cref="ModuleSettings"/>): <c>context</c> and <c>topbarLinks</c>.
/// </summary>
public sealed class ModuleDefinitionKind : IDefinitionKind
{
    private static readonly HashSet<string> Properties = new(StringComparer.Ordinal) { "enabled", "order", "license", "settings" };

    public string Key => ModuleSwitch.Kind;

    public IReadOnlyList<DefinitionFieldError> Validate(string payloadJson, DefinitionLimits limits)
    {
        if (JsonNode.Parse(payloadJson) is not JsonObject root) return [new("", "wrong-type", "Def_Err_Type", "A module definition is an object.")];
        var errors = new List<DefinitionFieldError>();
        KindChecks.UnknownProperties(root, "", Properties, errors);
        if (root["enabled"] is not JsonValue v || !v.TryGetValue<bool>(out _)) errors.Add(new("/enabled", "required", "Def_Err_Required", "enabled is true (the module is on) or false (its definitions are hidden)."));
        if (root["order"] is { } order && (order is not JsonValue o || !o.TryGetValue<int>(out var n) || n < 0)) errors.Add(new("/order", "wrong-type", "Def_Err_Type", "order is a whole number, 0 or more."));
        if (root["license"] is { } license && (KindChecks.Str(license) is not { Length: > 0 and <= 100 })) errors.Add(new("/license", "wrong-type", "Def_Err_Type", "license is the licence key of the module (at most 100 characters)."));
        if (root["settings"] is { } settings) CheckSettings(settings, errors);
        return errors;
    }

    private static readonly HashSet<string> ContextProperties = new(StringComparer.Ordinal) { "contextUrl", "articleUrl", "indexUrl", "icon", "buttonIcon", "texts" };
    private static readonly HashSet<string> ContextTexts = new(StringComparer.Ordinal) { "title", "label", "hint", "noContent", "browse", "diagram", "related", "open", "error" };

    /// <summary>SCRUM-1250 (wave 2f): the settings groups the shell reads: <c>context</c> (addresses of the context drawer, its icon and texts) and <c>topbarLinks</c> (links of the topbar).</summary>
    private static void CheckSettings(JsonNode settings, List<DefinitionFieldError> errors)
    {
        if (settings is not JsonObject groups) { errors.Add(new("/settings", "wrong-type", "Def_Err_Type", "settings is an object of groups (context, topbarLinks).")); return; }
        KindChecks.UnknownProperties(groups, "/settings", new HashSet<string>(StringComparer.Ordinal) { ModuleSettings.Context, ModuleSettings.TopbarLinks, ModuleSettings.LinkTargets, ModuleSettings.CodeMatchers, ModuleSettings.DocumentTargets, ModuleSettings.PaletteActions, ModuleSettings.Roles }, errors);
        static bool Address(JsonNode? n) => KindChecks.Str(n) is { Length: > 0 and <= 300 } url && url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal);
        static bool Label(JsonNode? n) => n is JsonObject o && !string.IsNullOrWhiteSpace(KindChecks.Str(o["fa"])) && !string.IsNullOrWhiteSpace(KindChecks.Str(o["en"])) && o.Count == 2;
        static bool Icon(JsonNode? n) => System.Text.RegularExpressions.Regex.IsMatch(KindChecks.Str(n) ?? "", "^bi-[a-z0-9-]{1,40}$");
        if (groups[ModuleSettings.Context] is { } context)
        {
            const string at = "/settings/context";
            if (context is not JsonObject c) errors.Add(new(at, "wrong-type", "Def_Err_Type", "context is an object: contextUrl, articleUrl, indexUrl, icon, texts."));
            else
            {
                KindChecks.UnknownProperties(c, at, ContextProperties, errors);
                foreach (var name in new[] { "contextUrl", "articleUrl", "indexUrl" })
                    if (!Address(c[name])) errors.Add(new($"{at}/{name}", "required", "Def_Err_Required", $"{name} is a local address starting with a slash."));
                if (c["articleUrl"] is { } article && !(KindChecks.Str(article) ?? "").Contains("{code}", StringComparison.Ordinal)) errors.Add(new($"{at}/articleUrl", "wrong-type", "Def_Err_Type", "articleUrl holds {code}, replaced by the code of the article."));
                foreach (var iconName in new[] { "icon", "buttonIcon" })
                    if (c[iconName] is { } icon && !Icon(icon)) errors.Add(new($"{at}/{iconName}", "wrong-type", "Def_Err_Type", "icon is a bootstrap icon name, bi-...."));
                if (c["texts"] is { } texts)
                {
                    if (texts is not JsonObject map) errors.Add(new($"{at}/texts", "wrong-type", "Def_Err_Type", "texts maps a text name to { fa, en }."));
                    else
                    {
                        KindChecks.UnknownProperties(map, $"{at}/texts", ContextTexts, errors);
                        foreach (var (name, value) in map) if (!Label(value)) errors.Add(new($"{at}/texts/{name}", "wrong-type", "Def_Err_Type", "A text is { fa, en }, both filled."));
                    }
                }
            }
        }
        if (groups[ModuleSettings.LinkTargets] is { } targets)
        {
            if (targets is not JsonObject map || map.Count > 200) errors.Add(new("/settings/linkTargets", "wrong-type", "Def_Err_Type", "linkTargets maps a business object type to the address of its record page."));
            else foreach (var (name, value) in map)
            {
                if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[A-Za-z][A-Za-z0-9]{0,63}$")) errors.Add(new($"/settings/linkTargets/{name}", "invalid-name", "Def_Err_Key", "A business object type is a plain name."));
                if (!Address(value) || (KindChecks.Str(value) ?? "").Split("{id}").Length != 2) errors.Add(new($"/settings/linkTargets/{name}", "wrong-type", "Def_Err_Type", "An address is local, starts with a slash and holds {id} once."));
            }
        }
        // SCRUM-1250 (wave 2g): codeMatchers (a code list a raw text is matched against), documentTargets (the page of each document type) and paletteActions (actions of the command palette)
        static bool PlainName(string? name) => System.Text.RegularExpressions.Regex.IsMatch(name ?? "", "^[A-Za-z][A-Za-z0-9]{0,63}$");
        if (groups[ModuleSettings.CodeMatchers] is { } matchers)
        {
            if (matchers is not JsonObject map || map.Count > 20) errors.Add(new("/settings/codeMatchers", "wrong-type", "Def_Err_Type", "codeMatchers maps a matcher key to { entity, code, name, aliases, active, steps }."));
            else foreach (var (key, value) in map)
            {
                var at = $"/settings/codeMatchers/{key}";
                if (!System.Text.RegularExpressions.Regex.IsMatch(key, "^[a-z][a-z0-9-]{0,39}$")) errors.Add(new(at, "invalid-name", "Def_Err_Key", "A matcher key is lower-case letters, digits and dashes."));
                if (value is not JsonObject m) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A matcher is { entity, code, name, aliases, active, steps }.")); continue; }
                KindChecks.UnknownProperties(m, at, new HashSet<string>(StringComparer.Ordinal) { "entity", "code", "name", "aliases", "active", "steps" }, errors);
                foreach (var property in new[] { "entity", "code", "name" }) if (!PlainName(KindChecks.Str(m[property]))) errors.Add(new($"{at}/{property}", "required", "Def_Err_Required", $"{property} is a plain name."));
                foreach (var property in new[] { "aliases", "active" }) if (m[property] is { } optional && !PlainName(KindChecks.Str(optional))) errors.Add(new($"{at}/{property}", "wrong-type", "Def_Err_Type", $"{property} is a plain name."));
                var steps = m["steps"] is JsonArray list ? list.Select(KindChecks.Str).ToList() : null;
                if (steps is not { Count: > 0 } || steps.Any(x => x is null || !PEMS.Application.Numbering.CodeListSteps.All.Contains(x)))
                    errors.Add(new($"{at}/steps", "wrong-type", "Def_Err_Type", $"steps is a list of {string.Join(", ", PEMS.Application.Numbering.CodeListSteps.All)}, tried in that order."));
                else if (steps.Contains("alias") && m["aliases"] is null) errors.Add(new($"{at}/aliases", "required", "Def_Err_Required", "The alias step reads the aliases property."));
            }
        }
        if (groups[ModuleSettings.DocumentTargets] is { } documentTargets)
        {
            if (documentTargets is not JsonObject map || map.Count > 50) errors.Add(new("/settings/documentTargets", "wrong-type", "Def_Err_Type", "documentTargets maps a document type to one entry or a list of entries { address | model, id, when }."));
            else foreach (var (type, value) in map)
            {
                var at = $"/settings/documentTargets/{type}";
                if (!PlainName(type.StartsWith("kind:", StringComparison.Ordinal) ? type[5..] : type)) errors.Add(new(at, "invalid-name", "Def_Err_Key", "A document type is a plain name, or kind:<DocumentKind> for a document no entity of the product stands for."));
                var entries = value is JsonArray array ? array.ToList() : [value];
                if (entries.Count is 0 or > 5) errors.Add(new(at, "wrong-type", "Def_Err_Type", "A document type has 1 to 5 entries."));
                foreach (var entry in entries)
                {
                    if (entry is not JsonObject e) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "An entry is { address | model, id, when }.")); continue; }
                    KindChecks.UnknownProperties(e, at, new HashSet<string>(StringComparer.Ordinal) { "address", "model", "id", "when" }, errors);
                    var hasAddress = e["address"] is not null;
                    if (hasAddress == (e["model"] is not null)) errors.Add(new(at, "required", "Def_Err_Required", "An entry names an address or a model, not both."));
                    else if (hasAddress && (!Address(e["address"]) || (KindChecks.Str(e["address"]) ?? "").Split("{id}").Length != 2)) errors.Add(new($"{at}/address", "wrong-type", "Def_Err_Type", "An address is local, starts with a slash and holds {id} once."));
                    else if (!hasAddress && !System.Text.RegularExpressions.Regex.IsMatch(KindChecks.Str(e["model"]) ?? "", "^[a-z][a-z0-9-]*\\.[a-z][a-z0-9-]*$")) errors.Add(new($"{at}/model", "wrong-type", "Def_Err_Type", "model is module.slug."));
                    foreach (var property in new[] { "id", "when" }) if (e[property] is { } named && !PlainName(KindChecks.Str(named))) errors.Add(new($"{at}/{property}", "wrong-type", "Def_Err_Type", $"{property} is a property name of the document."));
                }
            }
        }
        if (groups[ModuleSettings.Roles] is { } roles)
        {
            if (roles is not JsonObject map || map.Count > 50) errors.Add(new("/settings/roles", "wrong-type", "Def_Err_Type", "roles maps a role name to the key the module ships for it (a record type module.model, a data source key or an action key)."));
            else foreach (var (name, value) in map)
            {
                var at = $"/settings/roles/{name}";
                if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[a-z][a-z0-9-]{0,60}$")) errors.Add(new(at, "invalid-name", "Def_Err_Key", "A role is a plain lower-case name (letters, digits, hyphens)."));
                if (!System.Text.RegularExpressions.Regex.IsMatch(KindChecks.Str(value) ?? "", "^[a-z][a-z0-9.-]{0,100}$")) errors.Add(new(at, "wrong-type", "Def_Err_Type", "A role's key is a record type module.model, a data source key or an action key."));
            }
        }
        if (groups[ModuleSettings.PaletteActions] is { } actions)
        {
            if (actions is not JsonArray list || list.Count > 20) errors.Add(new("/settings/paletteActions", "wrong-type", "Def_Err_Type", "paletteActions is a list of at most 20 actions: { url, icon, title, permission }."));
            else for (var i = 0; i < list.Count; i++)
            {
                var at = $"/settings/paletteActions/{i}";
                if (list[i] is not JsonObject action) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "An action is { url, icon, title, permission }.")); continue; }
                KindChecks.UnknownProperties(action, at, new HashSet<string>(StringComparer.Ordinal) { "url", "icon", "title", "permission" }, errors);
                if (!Address(action["url"])) errors.Add(new($"{at}/url", "required", "Def_Err_Required", "url is a local address starting with a slash."));
                if (!Icon(action["icon"])) errors.Add(new($"{at}/icon", "required", "Def_Err_Required", "icon is a bootstrap icon name, bi-...."));
                if (!Label(action["title"])) errors.Add(new($"{at}/title", "required", "Def_Err_Required", "title is { fa, en }, both filled."));
                if (action["permission"] is { } permission && !System.Text.RegularExpressions.Regex.IsMatch(KindChecks.Str(permission) ?? "", "^[A-Za-z][A-Za-z0-9]*\\.[A-Za-z][A-Za-z0-9]*$")) errors.Add(new($"{at}/permission", "wrong-type", "Def_Err_Type", "permission is Module.Action, the right the page needs; without it every user sees the action."));
            }
        }
        if (groups[ModuleSettings.TopbarLinks] is { } links)
        {
            if (links is not JsonArray list || list.Count > 20) errors.Add(new("/settings/topbarLinks", "wrong-type", "Def_Err_Type", "topbarLinks is a list of at most 20 links: { url, icon, title }."));
            else for (var i = 0; i < list.Count; i++)
            {
                var at = $"/settings/topbarLinks/{i}";
                if (list[i] is not JsonObject link) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A link is { url, icon, title }.")); continue; }
                KindChecks.UnknownProperties(link, at, new HashSet<string>(StringComparer.Ordinal) { "url", "icon", "title" }, errors);
                if (!Address(link["url"])) errors.Add(new($"{at}/url", "required", "Def_Err_Required", "url is a local address starting with a slash."));
                if (!Icon(link["icon"])) errors.Add(new($"{at}/icon", "required", "Def_Err_Required", "icon is a bootstrap icon name, bi-...."));
                if (!Label(link["title"])) errors.Add(new($"{at}/title", "required", "Def_Err_Required", "title is { fa, en }, both filled."));
            }
        }
    }

    public IReadOnlyList<DefinitionRef> References(string payloadJson) => [];
}
