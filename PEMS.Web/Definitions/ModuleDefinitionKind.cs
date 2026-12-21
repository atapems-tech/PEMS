using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1030 (ADR-0017): the switch of a module as a definition: <c>module/core/{module}.json</c>, key = the module key, payload <c>{ "enabled": true | false }</c>.
/// <see cref="ModuleSwitch"/> reads the published ones; an administrator switches a module by publishing its definition (no setting in env).
/// SCRUM-1252 (design §3.4c): a module of the redesign keeps the same kind and key (its slug) and may also carry <c>order</c> (its place in the menu) and <c>license</c> (the licence key that
/// switches it on); publishing it creates its SQL schema (<see cref="ModelSchemaOnPublish"/>).
/// SCRUM-1250 (wave 2f, Help): <c>settings</c> are the groups the shell reads (<see cref="ModuleSettings"/>): <c>context</c> and <c>topbarLinks</c>.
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

    /// <summary>SCRUM-1250 (wave 2f, Help): the settings groups the shell reads: <c>context</c> (addresses of the context drawer, its icon and texts) and <c>topbarLinks</c> (links of the topbar).</summary>
    private static void CheckSettings(JsonNode settings, List<DefinitionFieldError> errors)
    {
        if (settings is not JsonObject groups) { errors.Add(new("/settings", "wrong-type", "Def_Err_Type", "settings is an object of groups (context, topbarLinks).")); return; }
        KindChecks.UnknownProperties(groups, "/settings", new HashSet<string>(StringComparer.Ordinal) { ModuleSettings.Context, ModuleSettings.TopbarLinks, ModuleSettings.LinkTargets }, errors);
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
