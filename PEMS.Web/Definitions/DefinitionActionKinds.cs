using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

/// <summary>The data source definition kind: <c>{ "kind": "static", "items": [...] }</c> or <c>{ "kind": "provider", "provider": "departments", "parameters":
/// {...}, "permission": "Module.Action" }</c>.</summary>
public sealed class DataSourceDefinitionKind(IEnumerable<IDataSourceProvider> providers, IEnumerable<IGridDataProvider>? grids = null) : IDefinitionKind
{
    private static readonly CatalogInputs Allowed = CatalogInputs.Of("source");
    private readonly Dictionary<string, IDataSourceProvider> _providers = providers.ToDictionary(p => p.Key, StringComparer.Ordinal);
    private readonly Dictionary<string, IGridDataProvider> _grids = (grids ?? []).ToDictionary(p => p.Key, StringComparer.Ordinal);

    public string Key => "data-source";

    public IReadOnlyList<DefinitionFieldError> Validate(string payloadJson, DefinitionLimits limits)
    {
        var errors = new List<DefinitionFieldError>();
        if (JsonNode.Parse(payloadJson) is not JsonObject root) return [new("", "wrong-type", "Def_Err_Type", "A data source is an object.")];
        root = DefinitionRoles.CheckHead(root, Allowed, "a data source", errors);
        var kind = Str(root["kind"]);
        if (kind != "grid" && root[OpenedAction.Property] is not null) errors.Overlap("/opened", "Only a grid data source has opened.");
        switch (kind)
        {
            case "static":
                if (root["items"] is not JsonArray items || items.Count == 0) { errors.Required("/items", "A static data source needs items."); break; }
                var seen = new HashSet<string>(StringComparer.Ordinal);
                for (var i = 0; i < items.Count; i++)
                {
                    var value = items[i] is JsonObject o ? Str(o["value"]) : null;
                    if (string.IsNullOrEmpty(value)) errors.Required($"/items/{i}/value", "An item needs a value.");
                    else if (!seen.Add(value)) errors.Duplicate($"/items/{i}/value", $"The value '{value}' is used twice.");
                    if (items[i] is JsonObject lo) CheckLabel(lo["label"], $"/items/{i}/label", errors);
                }
                if (root["provider"] is not null) errors.Overlap("/provider", "A static data source has no provider.");
                break;
            case "provider":
                CheckProvider(root, _providers, p => p.ValidateParameters(root["parameters"] as JsonObject), "provider data source", "data source provider",
                    errors);
                if (root["items"] is not null) errors.Overlap("/items", "A provider data source has no inline items.");
                break;
            case "grid":
                CheckProvider(root, _grids, p => p.ValidateParameters(root["parameters"] as JsonObject), "grid data source", "grid data provider", errors);
                if (root["items"] is not null) errors.Overlap("/items", "A grid data source has no inline items.");
                if (root[OpenedAction.Property] is { } opened && string.IsNullOrEmpty(Str(opened)))
                    errors.WrongType("/opened", "opened is the key of an action.");
                break;
            default:
                errors.Add(new("/kind", "unknown-kind", "Def_Err_Kind", "kind is static, provider or grid."));
                break;
        }
        return errors;
    }

    /// <summary>The provider a data source names is a registered one, and its parameters are right for it.</summary>
    private static void CheckProvider<T>(JsonObject root, IReadOnlyDictionary<string, T> registered, Func<T, IReadOnlyList<DefinitionFieldError>> check,
        string source, string what, List<DefinitionFieldError> errors)
    {
        var key = Str(root["provider"]);
        if (string.IsNullOrEmpty(key)) errors.Required("/provider", $"A {source} needs a provider key.");
        else if (!registered.TryGetValue(key, out var provider))
            errors.Add(new("/provider", "unknown-provider", "Def_Err_UnknownProvider", $"'{key}' is not a registered {what}."));
        else errors.AddRange(CatalogCheck.With(check(provider), "source:" + key, root["parameters"] as JsonObject)
            .Select(e => e with { Pointer = "/parameters" + e.Pointer }));
    }

    internal static void CheckLabel(JsonNode? label, string at, List<DefinitionFieldError> errors)
    {
        try
        {
            var text = label?.Deserialize<TranslatableText>(PemsJson.Options);
            if (text is null || text.MissingLanguages(["fa", "en"]).Count > 0)
                errors.Add(new(at, "missing-translation", "Def_Err_Translation", "A text needs both fa and en."));
        }
        catch (JsonException) { errors.WrongType(at, "A text is an object with fa and en."); }
    }

    public IReadOnlyList<DefinitionRef> References(string payloadJson) => [];
}

/// <summary>The action definition kind: <c>{ "kind": "handler", "handler": "department.create", "permission": "Module.Action", "success": {fa,en}, "redirect":
/// "/Department" }</c>.</summary>
public sealed class ActionDefinitionKind(IEnumerable<IActionHandler> handlers) : IDefinitionKind
{
    private static readonly CatalogInputs Allowed = CatalogInputs.Of("action");
    private readonly Dictionary<string, IActionHandler> _handlers = handlers.ToDictionary(h => h.Key, StringComparer.Ordinal);

    public string Key => "action";

    public IReadOnlyList<DefinitionFieldError> Validate(string payloadJson, DefinitionLimits limits)
    {
        var errors = new List<DefinitionFieldError>();
        if (JsonNode.Parse(payloadJson) is not JsonObject root) return [new("", "wrong-type", "Def_Err_Type", "An action is an object.")];
        root = DefinitionRoles.CheckHead(root, Allowed, "an action", errors);
        var kind = Str(root["kind"]);
        var handler = Str(root["handler"]);
        if (kind == ActionConventions.Kind) ValidateOverride(root, errors);   // only what differs from the conventional action of the key
        else if (kind != "handler")
            errors.Add(new("/kind", "unknown-kind", "Def_Err_Kind", "kind is handler, or convention for the standard action of a record type."));
        else if (string.IsNullOrEmpty(handler)) errors.Required("/handler", "An action needs a handler key.");
        else if (!_handlers.TryGetValue(handler, out var registered))
            errors.Add(new("/handler", "unknown-handler", "Def_Err_UnknownHandler", $"'{handler}' is not a registered action handler."));
        else
        {
            if (root["parameters"] is not null and not JsonObject) errors.WrongType("/parameters", "parameters is an object.");
            else errors.AddRange(CatalogCheck.With(registered.ValidateParameters(root["parameters"] as JsonObject), "action:" + handler,
                root["parameters"] as JsonObject).Select(e => e with { Pointer = "/parameters" + e.Pointer }));
        }
        if (root["stepUp"] is { } stepUp)
        {
            if (stepUp is not JsonObject confirmation) errors.WrongType("/stepUp", "stepUp is an object: { resource, action }.");
            else
            {
                errors.ExpectOnly(confirmation, CatalogInputs.Of("action.stepUp"), "/stepUp", "a stepUp setting (resource, action)");
                if (string.IsNullOrWhiteSpace(Str(confirmation["resource"])) || string.IsNullOrWhiteSpace(Str(confirmation["action"])))
                    errors.Required("/stepUp", "stepUp names the resource and the action that are audited when the confirmation is refused (for example Permit "
                        + "and Close).");
            }
        }
        if (root["success"] is { } success) DataSourceDefinitionKind.CheckLabel(success, "/success", errors);
        if (root["confirm"] is { } confirm) DataSourceDefinitionKind.CheckLabel(confirm, "/confirm", errors);
        errors.Expect(root["redirectBack"], IsYesNo, "/redirectBack",
            "redirectBack is true or false: go back to the local address the form posted as returnUrl (else to redirect).");
        var redirect = Str(root["redirect"]);
        if (redirect is not null && (!redirect.StartsWith('/') || redirect.StartsWith("//") || redirect.Contains('\\')))
            errors.Add(new("/redirect", "invalid-redirect", "Def_Err_Redirect", "redirect is a path of this site (starts with one /)."));
        return errors;
    }

    public IReadOnlyList<DefinitionRef> References(string payloadJson) => [];

    /// <summary>
    /// an override of a conventional action names no handler (the key's verb names it) and no record type (the key names it); its parameters are checked as the
    /// record handlers check theirs (names, required, defaults, unique, deny, deactivate, field), with no map required. That the key is conventional and its
    /// record type exists is checked when it runs.
    /// </summary>
    private void ValidateOverride(JsonObject root, List<DefinitionFieldError> errors)
    {
        if (root.ContainsKey("handler")) errors.Unknown("/handler", "An action of kind convention takes its handler from the verb of its key.");
        if (root["parameters"] is null) return;
        if (root["parameters"] is not JsonObject parameters) { errors.WrongType("/parameters", "parameters is an object."); return; }
        if (parameters.ContainsKey("recordType")) errors.Unknown("/parameters/recordType", "An action of kind convention takes its record type from its key.");
        if (!_handlers.TryGetValue("record.delete", out var check)) return;   // the record handlers are not registered (a test host): only the shape above
        var copy = (JsonObject)parameters.DeepClone();
        copy["recordType"] = "convention";   // any valid key: the base check needs one; the real one is the key's
        errors.AddRange(check.ValidateParameters(copy).Select(e => e with { Pointer = "/parameters" + e.Pointer }));
        if (parameters["field"] is { } f && !Regex.IsMatch(Str(f) ?? "", "^[a-zA-Z][a-zA-Z0-9]*$"))
            errors.InvalidName("/parameters/field", "field is a bool field (isActive when omitted).");
    }

    /// <summary>The shipper may retire a System action that is no longer shipped when the convention of its key says the same (a record action of the key's
    /// verb and record type).</summary>
    public bool SupersededByConvention(string key, string payloadJson)
        => JsonNode.Parse(payloadJson) is JsonObject root && ActionConventions.IsRecordActionOfKey(key, root);
}
