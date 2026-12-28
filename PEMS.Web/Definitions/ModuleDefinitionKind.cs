using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Numbering;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>
/// the switch of a module as a definition: <c>module/core/{module}.json</c>, key = the module key, payload <c>{ "enabled": true | false }</c>.
/// <see cref="ModuleSwitch"/> reads the published ones; an administrator switches a module by publishing its definition (no setting in env).
/// a module of the redesign keeps the same kind and key (its slug) and may also carry <c>order</c> (its place in the menu) and <c>license</c> (the licence key
/// that switches it on); publishing it creates its SQL schema (<see cref="ModelSchemaOnPublish"/>).
/// <c>settings</c> are the groups the shell reads (<see cref="ModuleSettings"/>): <c>context</c> and <c>topbarLinks</c>.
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
        if (root["enabled"] is not JsonValue v || !v.TryGetValue<bool>(out _))
            errors.Required("/enabled", "enabled is true (the module is on) or false (its definitions are hidden).");
        if (root["enabledFrom"] is { } from && !ModuleSwitch.IsSettingName(from))
            errors.WrongType("/enabledFrom", $"enabledFrom is the name of a feature switch of the installation ({ModuleSwitch.SettingPrefix}...).");
        if (root["order"] is { } order && (order is not JsonValue o || !o.TryGetValue<int>(out var n) || n < 0))
            errors.WrongType("/order", "order is a whole number, 0 or more.");
        if (root["license"] is { } license && (Str(license) is not { Length: > 0 and <= 100 }))
            errors.WrongType("/license", "license is the licence key of the module (at most 100 characters).");
        if (root["settings"] is { } settings) CheckSettings(settings, errors);
        return errors;
    }

    private static readonly CatalogInputs ContextProperties = CatalogInputs.Of("module.context");
    private static readonly CatalogInputs ContextTexts = CatalogInputs.Of("module.context.texts");

    private static readonly System.Text.RegularExpressions.Regex Plain = new("^[A-Za-z][A-Za-z0-9]{0,63}$"), MatcherKey = new("^[a-z][a-z0-9-]{0,39}$");

    private static bool PlainName(string? name) => Plain.IsMatch(name ?? "");

    /// <summary>
    /// The settings groups the shell reads: <c>context</c> (addresses of the context drawer, its icon and texts), <c>topbarLinks</c> (links of the topbar),
    /// <c>codeMatchers</c> (a code list a raw text is matched against), <c>documentTargets</c> (the page of each document type), <c>paletteActions</c>
    /// (actions of the command palette) and the others below.
    /// </summary>
    private static void CheckSettings(JsonNode settings, List<DefinitionFieldError> errors)
    {
        if (settings is not JsonObject groups) { errors.WrongType("/settings", "settings is an object of groups (context, topbarLinks)."); return; }
        KindChecks.UnknownProperties(groups, "/settings", CatalogInputs.Of("module.settings"), errors);
        if (groups[ModuleSettings.Context] is { } context) CheckContext(context, "/settings/context", errors);
        if (groups[ModuleSettings.LinkTargets] is { } targets) CheckLinkTargets(targets, "/settings/linkTargets", errors);
        if (groups[ModuleSettings.CodeMatchers] is { } matchers) CheckCodeMatchers(matchers, "/settings/codeMatchers", errors);
        if (groups[ModuleSettings.NumberingTypes] is { } types
            && (types is not JsonObject numbered || numbered.Any(p => !PlainName(p.Key) || Str(p.Value) is not { Length: > 0 and <= 100 })))
            errors.WrongType("/settings/numberingTypes", "numberingTypes maps a document type to its first number pattern.");
        if (groups[ModuleSettings.PermissionMatrix] is { } rows && (rows is not JsonArray names || names.Any(n => !PlainName(Str(n)))))
            errors.WrongType("/settings/permissionMatrix", "permissionMatrix is a list of resource names.");
        ModelLinks.Validate(groups[ModuleSettings.DocumentTargets], "/settings/documentTargets", errors);   // the same shape as a model's link section
        ModelLinks.ValidatePalette(groups[ModuleSettings.PaletteActions], "/settings/paletteActions", errors);   // the same shape as a model's palette
        if (groups[ModuleSettings.Texts] is { } own) CheckTexts(own, "/settings/texts", errors);
        if (groups[ModuleSettings.TopbarLinks] is { } links) CheckTopbarLinks(links, "/settings/topbarLinks", errors);
    }

    private static readonly System.Text.RegularExpressions.Regex Place = new(@"\{[A-Za-z0-9]+(:[^{}]*)?\}");

    /// <summary>The engine texts a module changes: by the key of the text, <c>{ en, fa }</c>; one language alone, or none, keeps the shipped text. A place
    /// ({0}, {max}) is one the shipped text has. A key the program does not know any more is left: it changes nothing.</summary>
    private static void CheckTexts(JsonNode texts, string at, List<DefinitionFieldError> errors)
    {
        if (texts is not JsonObject map) { errors.WrongType(at, "texts maps the key of an engine text to { en, fa }."); return; }
        foreach (var (key, value) in map)
        {
            if (value is not JsonObject text || text.Any(t => !DefaultTexts.Languages.Contains(t.Key) || t.Value is not null && Str(t.Value) is null))
            {
                errors.WrongType($"{at}/{key}", "An engine text is { en, fa }.");
                continue;
            }
            if (DefaultTexts.Shipped(key) is not { } shipped) continue;
            var places = Places(DefaultTexts.In(shipped, "en"));
            foreach (var (language, words) in text)
                if (Places(Str(words) ?? "").Except(places).FirstOrDefault() is { } unknown)
                    errors.WrongType($"{at}/{key}/{language}", EngineBoth("definition.textPlaceUnknown", unknown, string.Join(" ", places)));
        }

        static List<string> Places(string text) => Place.Matches(text).Select(m => m.Value).Distinct(StringComparer.Ordinal).ToList();
    }

    private static void CheckContext(JsonNode context, string at, List<DefinitionFieldError> errors)
    {
        if (context is not JsonObject c) { errors.WrongType(at, "context is an object: contextUrl, articleUrl, indexUrl, icon, texts."); return; }
        KindChecks.UnknownProperties(c, at, ContextProperties, errors);
        foreach (var name in new[] { "contextUrl", "articleUrl", "indexUrl" })
            if (!IsAddress(c[name])) errors.Required($"{at}/{name}", $"{name} is a local address starting with a slash.");
        if (c["articleUrl"] is { } article && !(Str(article) ?? "").Contains("{code}", StringComparison.Ordinal))
            errors.WrongType($"{at}/articleUrl", "articleUrl holds {code}, replaced by the code of the article.");
        foreach (var iconName in new[] { "icon", "buttonIcon" })
            if (c[iconName] is { } icon && !IsIcon(icon)) errors.WrongType($"{at}/{iconName}", "icon is a bootstrap icon name, bi-....");
        if (c["texts"] is not { } texts) return;
        if (texts is not JsonObject map) { errors.WrongType($"{at}/texts", "texts maps a text name to { fa, en }."); return; }
        KindChecks.UnknownProperties(map, $"{at}/texts", ContextTexts, errors);
        foreach (var (name, value) in map) if (!IsInBoth(value)) errors.WrongType($"{at}/texts/{name}", "A text is { fa, en }, both filled.");
    }

    private static void CheckLinkTargets(JsonNode targets, string at, List<DefinitionFieldError> errors)
    {
        if (targets is not JsonObject map || map.Count > 200)
        {
            errors.WrongType(at, "linkTargets maps a flow beside a record to the address of its page.");
            return;
        }
        foreach (var (name, value) in map)
        {
            if (!RecordSql.IsModelKey(name, out _, out _)) errors.InvalidName($"{at}/{name}", "linkTargets names the address of a flow beside a record.");
            if (!IsAddress(value) || (Str(value) ?? "").Split("{id}").Length != 2)
                errors.WrongType($"{at}/{name}", "An address is local, starts with a slash and holds {id} once.");
        }
    }

    private static void CheckCodeMatchers(JsonNode matchers, string at, List<DefinitionFieldError> errors)
    {
        if (matchers is not JsonObject map || map.Count > 20)
        {
            errors.WrongType(at, "codeMatchers maps a matcher key to { entity, code, name, aliases, active, steps }.");
            return;
        }
        foreach (var (key, value) in map)
        {
            if (!MatcherKey.IsMatch(key)) errors.InvalidName($"{at}/{key}", "A matcher key is lower-case letters, digits and dashes.");
            CheckCodeMatcher(value, $"{at}/{key}", errors);
        }
    }

    private static void CheckCodeMatcher(JsonNode? matcher, string at, List<DefinitionFieldError> errors)
    {
        if (matcher is not JsonObject m) { errors.WrongType(at, "A matcher is { entity, code, name, aliases, active, steps }."); return; }
        KindChecks.UnknownProperties(m, at, CatalogInputs.Of("module.codeMatcher"), errors);
        foreach (var property in new[] { "entity", "code", "name" })
            if (!PlainName(Str(m[property]))) errors.Required($"{at}/{property}", $"{property} is a plain name.");
        foreach (var property in new[] { "aliases", "active" })
            if (m[property] is { } optional && !PlainName(Str(optional))) errors.WrongType($"{at}/{property}", $"{property} is a plain name.");
        var steps = m["steps"] is JsonArray list ? list.Select(Str).ToList() : null;
        if (steps is not { Count: > 0 } || steps.Any(x => x is null || !CodeListSteps.All.Contains(x)))
            errors.WrongType($"{at}/steps", $"steps is a list of {string.Join(", ", CodeListSteps.All)}, tried in that order.");
        else if (steps.Contains("alias") && m["aliases"] is null) errors.Required($"{at}/aliases", "The alias step reads the aliases property.");
    }

    private static void CheckTopbarLinks(JsonNode links, string at, List<DefinitionFieldError> errors)
    {
        if (links is not JsonArray list || list.Count > 20)
        {
            errors.WrongType(at, "topbarLinks is a list of at most 20 links: { url, icon, title }.");
            return;
        }
        foreach (var (link, place) in errors.EachObject(list, at, "A link is { url, icon, title }."))
        {
            KindChecks.UnknownProperties(link, place, CatalogInputs.Of("module.topbarLink"), errors);
            errors.ExpectLink(link, place);
        }
    }

    public IReadOnlyList<DefinitionRef> References(string payloadJson) => [];
}
