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
    private static readonly CatalogInputs Properties = CatalogInputs.Of("module");

    public string Key => ModuleSwitch.Kind;

    public IReadOnlyList<DefinitionFieldError> Validate(string payloadJson, DefinitionLimits limits)
    {
        if (JsonNode.Parse(payloadJson) is not JsonObject root) return [new("", "wrong-type", "Def_Err_Type", "A module definition is an object.")];
        var errors = new List<DefinitionFieldError>();
        KindChecks.UnknownProperties(root, "", Properties, errors);
        if (root["enabled"] is not JsonValue v || !v.TryGetValue<bool>(out _)) errors.Required("/enabled", "enabled is true (the module is on) or false (its definitions are hidden).");
        if (root["enabledFrom"] is { } from && !ModuleSwitch.IsSettingName(from)) errors.WrongType("/enabledFrom", $"enabledFrom is the name of a feature switch of the installation ({ModuleSwitch.SettingPrefix}...).");
        if (root["order"] is { } order && (order is not JsonValue o || !o.TryGetValue<int>(out var n) || n < 0)) errors.WrongType("/order", "order is a whole number, 0 or more.");
        if (root["license"] is { } license && (KindChecks.Str(license) is not { Length: > 0 and <= 100 })) errors.WrongType("/license", "license is the licence key of the module (at most 100 characters).");
        if (root["settings"] is { } settings) CheckSettings(settings, errors);
        return errors;
    }

    private static readonly CatalogInputs ContextProperties = CatalogInputs.Of("module.context");
    private static readonly CatalogInputs ContextTexts = CatalogInputs.Of("module.context.texts");

    /// <summary>SCRUM-1250 (wave 2f): the settings groups the shell reads: <c>context</c> (addresses of the context drawer, its icon and texts) and <c>topbarLinks</c> (links of the topbar).</summary>
    private static void CheckSettings(JsonNode settings, List<DefinitionFieldError> errors)
    {
        if (settings is not JsonObject groups) { errors.WrongType("/settings", "settings is an object of groups (context, topbarLinks)."); return; }
        KindChecks.UnknownProperties(groups, "/settings", CatalogInputs.Of("module.settings"), errors);
        static bool Address(JsonNode? n) => KindChecks.Str(n) is { Length: > 0 and <= 300 } url && url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal);
        static bool Label(JsonNode? n) => n is JsonObject o && !string.IsNullOrWhiteSpace(KindChecks.Str(o["fa"])) && !string.IsNullOrWhiteSpace(KindChecks.Str(o["en"])) && o.Count == 2;
        static bool Icon(JsonNode? n) => System.Text.RegularExpressions.Regex.IsMatch(KindChecks.Str(n) ?? "", "^bi-[a-z0-9-]{1,40}$");
        if (groups[ModuleSettings.Context] is { } context)
        {
            const string at = "/settings/context";
            if (context is not JsonObject c) errors.WrongType(at, "context is an object: contextUrl, articleUrl, indexUrl, icon, texts.");
            else
            {
                KindChecks.UnknownProperties(c, at, ContextProperties, errors);
                foreach (var name in new[] { "contextUrl", "articleUrl", "indexUrl" })
                    if (!Address(c[name])) errors.Required($"{at}/{name}", $"{name} is a local address starting with a slash.");
                if (c["articleUrl"] is { } article && !(KindChecks.Str(article) ?? "").Contains("{code}", StringComparison.Ordinal)) errors.WrongType($"{at}/articleUrl", "articleUrl holds {code}, replaced by the code of the article.");
                foreach (var iconName in new[] { "icon", "buttonIcon" })
                    if (c[iconName] is { } icon && !Icon(icon)) errors.WrongType($"{at}/{iconName}", "icon is a bootstrap icon name, bi-....");
                if (c["texts"] is { } texts)
                {
                    if (texts is not JsonObject map) errors.WrongType($"{at}/texts", "texts maps a text name to { fa, en }.");
                    else
                    {
                        KindChecks.UnknownProperties(map, $"{at}/texts", ContextTexts, errors);
                        foreach (var (name, value) in map) if (!Label(value)) errors.WrongType($"{at}/texts/{name}", "A text is { fa, en }, both filled.");
                    }
                }
            }
        }
        if (groups[ModuleSettings.LinkTargets] is { } targets)
        {
            if (targets is not JsonObject map || map.Count > 200) errors.WrongType("/settings/linkTargets", "linkTargets maps a flow beside a record to the address of its page.");
            else foreach (var (name, value) in map)
            {
                if (!RecordSql.IsModelKey(name, out _, out _)) errors.InvalidName($"/settings/linkTargets/{name}", "linkTargets names the address of a flow beside a record.");
                if (!Address(value) || (KindChecks.Str(value) ?? "").Split("{id}").Length != 2) errors.WrongType($"/settings/linkTargets/{name}", "An address is local, starts with a slash and holds {id} once.");
            }
        }
        // SCRUM-1250 (wave 2g): codeMatchers (a code list a raw text is matched against), documentTargets (the page of each document type) and paletteActions (actions of the command palette)
        static bool PlainName(string? name) => System.Text.RegularExpressions.Regex.IsMatch(name ?? "", "^[A-Za-z][A-Za-z0-9]{0,63}$");
        if (groups[ModuleSettings.CodeMatchers] is { } matchers)
        {
            if (matchers is not JsonObject map || map.Count > 20) errors.WrongType("/settings/codeMatchers", "codeMatchers maps a matcher key to { entity, code, name, aliases, active, steps }.");
            else foreach (var (key, value) in map)
            {
                var at = $"/settings/codeMatchers/{key}";
                if (!System.Text.RegularExpressions.Regex.IsMatch(key, "^[a-z][a-z0-9-]{0,39}$")) errors.InvalidName(at, "A matcher key is lower-case letters, digits and dashes.");
                if (value is not JsonObject m) { errors.WrongType(at, "A matcher is { entity, code, name, aliases, active, steps }."); continue; }
                KindChecks.UnknownProperties(m, at, CatalogInputs.Of("module.codeMatcher"), errors);
                foreach (var property in new[] { "entity", "code", "name" }) if (!PlainName(KindChecks.Str(m[property]))) errors.Required($"{at}/{property}", $"{property} is a plain name.");
                foreach (var property in new[] { "aliases", "active" }) if (m[property] is { } optional && !PlainName(KindChecks.Str(optional))) errors.WrongType($"{at}/{property}", $"{property} is a plain name.");
                var steps = m["steps"] is JsonArray list ? list.Select(KindChecks.Str).ToList() : null;
                if (steps is not { Count: > 0 } || steps.Any(x => x is null || !PEMS.Application.Numbering.CodeListSteps.All.Contains(x)))
                    errors.WrongType($"{at}/steps", $"steps is a list of {string.Join(", ", PEMS.Application.Numbering.CodeListSteps.All)}, tried in that order.");
                else if (steps.Contains("alias") && m["aliases"] is null) errors.Required($"{at}/aliases", "The alias step reads the aliases property.");
            }
        }
        if (groups[ModuleSettings.NumberingTypes] is { } types && (types is not JsonObject numbered || numbered.Any(p => !PlainName(p.Key) || KindChecks.Str(p.Value) is not { Length: > 0 and <= 100 })))
            errors.WrongType("/settings/numberingTypes", "numberingTypes maps a document type to its first number pattern.");
        if (groups[ModuleSettings.PermissionMatrix] is { } rows && (rows is not JsonArray names || names.Any(n => !PlainName(KindChecks.Str(n)))))
            errors.WrongType("/settings/permissionMatrix", "permissionMatrix is a list of resource names.");
        ModelLinks.Validate(groups[ModuleSettings.DocumentTargets], "/settings/documentTargets", errors);   // SCRUM-1250 (wave 3, E6): the same shape as a model's link section
        ModelLinks.ValidatePalette(groups[ModuleSettings.PaletteActions], "/settings/paletteActions", errors);   // SCRUM-1250 (wave 3, E6): the same shape as a model's palette
        if (groups[ModuleSettings.TopbarLinks] is { } links)
        {
            if (links is not JsonArray list || list.Count > 20) errors.WrongType("/settings/topbarLinks", "topbarLinks is a list of at most 20 links: { url, icon, title }.");
            else for (var i = 0; i < list.Count; i++)
            {
                var at = $"/settings/topbarLinks/{i}";
                if (list[i] is not JsonObject link) { errors.WrongType(at, "A link is { url, icon, title }."); continue; }
                KindChecks.UnknownProperties(link, at, CatalogInputs.Of("module.topbarLink"), errors);
                if (!Address(link["url"])) errors.Required($"{at}/url", "url is a local address starting with a slash.");
                if (!Icon(link["icon"])) errors.Required($"{at}/icon", "icon is a bootstrap icon name, bi-....");
                if (!Label(link["title"])) errors.Required($"{at}/title", "title is { fa, en }, both filled.");
            }
        }
    }

    public IReadOnlyList<DefinitionRef> References(string payloadJson) => [];
}
