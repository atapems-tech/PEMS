using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using LateApexEarlySpeed.Json.Schema;
using LateApexEarlySpeed.Json.Schema.Common;
using PEMS.UI.Abstractions;
using PEMS.UI.Rendering;
using JsonPointer = PEMS.UI.Abstractions.JsonPointer;   // the schema library has a type of this name too

namespace PEMS.UI.Manifest;

/// <summary>One field error in the shape of the API error contract: JSON Pointer, constraint code, message key, parameters.</summary>
public sealed record OptionsError(string Pointer, string Code, string MessageKey, string Message);

public sealed record OptionsValidationResult(bool IsValid, IReadOnlyList<OptionsError> Errors)
{
    public static OptionsValidationResult Ok { get; } = new(true, []);
}

/// <summary>
/// The manifests of every registered component, plus validation of stored options JSON against them and conversion of valid options to
/// component parameters. The page host and the designers go through this class; components never see raw JSON.
/// </summary>
public sealed class ComponentManifestCatalog(IPemsComponentRegistry registry)
{
    private readonly ConcurrentDictionary<string, (ComponentManifest Manifest, JsonValidator Validator, JsonValidator Drawn, Type Component)> _cache =
        new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<ComponentManifest> All() => registry.Keys.OrderBy(k => k, StringComparer.Ordinal).Select(Get).ToList();

    public ComponentManifest Get(string key) => Entry(key).Manifest;

    private (ComponentManifest Manifest, JsonValidator Validator, JsonValidator Drawn, Type Component) Entry(string key) => _cache.GetOrAdd(key, k =>
    {
        var type = registry.Resolve(k);
        var manifest = ComponentManifestGenerator.Generate(k, type);
        return (manifest, new JsonValidator(manifest.Options.ToJsonString()), new JsonValidator(AnyWord(manifest.Options.DeepClone()).ToJsonString()), type);
    });

    /// <summary>The schema without its lists of known words (<see cref="KnownWordsAttribute"/>): a stored page with another word is still drawn. Such a list
    /// stands beside the type of a text; the values of an enum stand alone.</summary>
    private static JsonNode AnyWord(JsonNode schema)
    {
        if (schema is JsonObject o && o["type"] is JsonValue or JsonArray) o.Remove("enum");
        var parts = schema is JsonObject named ? named.Select(p => p.Value) : (schema as JsonArray)?.AsEnumerable() ?? [];
        foreach (var part in parts.OfType<JsonNode>()) AnyWord(part);
        return schema;
    }

    /// <summary>The schema of a component without the required properties a binding of the page supplies at render time (the steps of a
    /// stepper, the rows and columns of a matrix).</summary>
    private JsonValidator Relaxed(ComponentManifest manifest, IReadOnlyCollection<string> supplied)
    {
        var copy = JsonNode.Parse(manifest.Options.ToJsonString())!.AsObject();
        if (copy["required"] is JsonArray req)
            copy["required"] = new JsonArray(req.Where(r => r is not null && !supplied.Contains((string?)r ?? ""))
                .Select(r => (JsonNode?)JsonValue.Create((string?)r)).ToArray());
        return new JsonValidator(copy.ToJsonString());
    }

    public OptionsValidationResult Validate(string key, string optionsJson, IReadOnlyCollection<string>? suppliedByBindings = null)
        => Check(key, optionsJson, suppliedByBindings, drawn: false);

    private OptionsValidationResult Check(string key, string optionsJson, IReadOnlyCollection<string>? suppliedByBindings, bool drawn)
    {
        JsonNode? instance;
        try { instance = JsonNode.Parse(optionsJson); }
        catch (JsonException ex) { return new OptionsValidationResult(false, [new OptionsError("", "malformed", "validation.malformed", ex.Message)]); }
        if (instance is null)
            return new OptionsValidationResult(false, [new OptionsError("", "type", "validation.type", "The options must be a JSON object.")]);

        var (manifest, validator, open, _) = Entry(key);
        if (drawn) validator = open;
        // Typed Baseline: every component takes a variant and a size (before: type); one whose options do not declare
        // them gets them checked here and stamped by the page engine
        var errors = new List<OptionsError>();
        if (instance is JsonObject withLook)
        {
            // One name check for every component, also those that declare the option as their own look (data grid, stepper); null means none.
            // A declared option with its own fixed values (a size enum) is left to the component's schema.
            foreach (var option in ComponentLook.Options)
                if (withLook[option] is not null && (!Declares(manifest, option) || IsFreeText(manifest, option))
                    && !ComponentLook.IsValid(ComponentLook.Of(withLook, option)))
                    errors.Add(new OptionsError("/" + option, "pattern", "validation.pattern", ComponentLook.NameRule));
            // An engine-provided css setting is class names only
            if (withLook[ComponentLook.Css] is not null && !Declares(manifest, ComponentLook.Css)
                && !ComponentLook.IsValidCss(ComponentLook.Of(withLook, ComponentLook.Css)))
                errors.Add(new OptionsError("/" + ComponentLook.Css, "pattern", "validation.pattern", "css is class names separated by spaces."));
            optionsJson = WithoutLook(manifest, withLook);
        }
        if (suppliedByBindings is { Count: > 0 }) validator = Relaxed(manifest, suppliedByBindings);
        var result = validator.Validate(optionsJson, new JsonSchemaOptions { OutputFormat = OutputFormat.List, GenerateErrorMessages = true });
        if (result.IsValid) return errors.Count == 0 ? OptionsValidationResult.Ok : new OptionsValidationResult(false, errors);

        foreach (var e in result.ValidationErrors)
        {
            var pointer = e.InstanceLocation.ToString();
            var keyword = e.Keyword ?? "";
            if (keyword == "enum" && !drawn && JsonPointer.Resolve(instance, pointer) is JsonValue filled && filled.ToString().Contains("{{", StringComparison.Ordinal))
                continue;   // filled at the request
            if (keyword == "type" && FitsAnother(manifest.Options, e, result.ValidationErrors)) continue;
            if (keyword == "required" && TryMissing(manifest.Options, e, instance, pointer, out var missing))
            {
                foreach (var name in missing) errors.Add(Make(pointer + "/" + name, "required", e.ErrorMessage));
                continue;
            }
            errors.Add(Make(pointer, keyword.Length == 0 && (e.ErrorMessage ?? "").StartsWith("Boolean false", StringComparison.Ordinal) ? "unknown-property"
                : Code(keyword), e.ErrorMessage));
        }
        return new OptionsValidationResult(false, errors.DistinctBy(x => (x.Pointer, x.Code)).ToList());
    }

    /// <summary>Validates, then turns the options JSON into the parameter dictionary the component renderer takes.</summary>
    public IDictionary<string, object?> ToParameters(string key, string optionsJson)
    {
        var check = Check(key, optionsJson, null, drawn: true);
        if (!check.IsValid) throw new ArgumentException("The options are not valid for '" + key + "': "
            + string.Join("; ", check.Errors.Select(e => e.Pointer + " " + e.Code)), nameof(optionsJson));
        var (manifest, _, _, type) = Entry(key);
        if (JsonNode.Parse(optionsJson) is JsonObject withLook)
            optionsJson = WithoutLook(manifest, withLook);   // An undeclared variant or size is stamped by the page engine, not a parameter
        var result = new Dictionary<string, object?>();
        var parameters = ComponentManifestGenerator.ParametersOf(type);
        if (manifest.OptionsParameter is { } name)
        {
            var p = parameters.First(x => x.Name == name);
            result[name] = JsonSerializer.Deserialize(optionsJson, p.PropertyType, PemsJson.Options);
            return result;
        }
        var obj = JsonNode.Parse(optionsJson)!.AsObject();
        foreach (var p in parameters)
            if (obj.TryGetPropertyValue(ComponentManifestGenerator.CamelCase(p.Name), out var v) && v is not null)
                result[p.Name] = JsonSerializer.Deserialize(v.ToJsonString(), p.PropertyType, PemsJson.Options);
        return result;
    }

    /// <summary>
    /// Whether the component's own options declare the option (<c>variant</c> or <c>size</c>: it then maps it itself, its variant table; <c>type</c>: its
    /// own meaning, such as a button's HTML type).
    /// The <c>variant</c> the generator adds to every other manifest is marked engine-provided and does not count, so the page engine keeps
    /// stamping it.
    /// </summary>
    public static bool Declares(ComponentManifest manifest, string option) =>
        manifest.Options["properties"] is JsonObject properties && properties[option] is { } schema
            && !(schema is JsonObject o && o[ComponentLook.EngineProvided] is not null);

    /// <summary>Whether a declared look option is free text (no enum): its value then takes the look-name check.</summary>
    private static bool IsFreeText(ComponentManifest manifest, string option) =>
        manifest.Options["properties"] is JsonObject properties && properties[option] is JsonObject schema && schema["enum"] is null
            && option == ComponentLook.Variant;

    private static string WithoutLook(ComponentManifest manifest, JsonObject options)
    {
        var undeclared = ComponentLook.Options.Append(ComponentLook.Css).Where(o => options.ContainsKey(o) && !Declares(manifest, o)).ToList();
        if (undeclared.Count == 0) return options.ToJsonString();
        var copy = (JsonObject)options.DeepClone();
        foreach (var o in undeclared) copy.Remove(o);
        return copy.ToJsonString();
    }

    private static OptionsError Make(string pointer, string code, string? detail) => new(pointer, code, "validation." + code, detail ?? "");

    private static string Code(string keyword) => keyword switch
    {
        "additionalProperties" or "unevaluatedProperties" => "unknown-property",
        "minimum" or "exclusiveMinimum" => "min",
        "maximum" or "exclusiveMaximum" => "max",
        "minLength" => "min-length",
        "maxLength" => "max-length",
        "minItems" => "min-items",
        "maxItems" => "max-items",
        "oneOf" or "anyOf" => "shape",
        "" => "invalid",
        _ => keyword
    };

    /// <summary>For a failed "required" keyword, finds which property names are absent so each missing field gets its own pointer.</summary>
    // of the shapes a value may have, one it does not have is no error while it has another: only when every shape refuses it
    private static bool FitsAnother(JsonNode schema, ValidationError error, IEnumerable<ValidationError> all)
    {
        var path = error.RelativeKeywordLocation?.ToString() ?? "";
        var at = path.LastIndexOf("/oneOf/", StringComparison.Ordinal);
        if (at < 0) return false;
        var shapes = path[..(at + "/oneOf/".Length)];
        var refused = all.Where(e => e.InstanceLocation.ToString() == error.InstanceLocation.ToString()).Select(e => e.RelativeKeywordLocation?.ToString() ?? "")
            .Where(p => p.StartsWith(shapes, StringComparison.Ordinal)).Select(p => p[shapes.Length..].Split('/')[0]).Distinct().Count();
        return JsonPointer.Resolve(schema, shapes.TrimEnd('/')) is JsonArray given && refused < given.Count;
    }

    private static bool TryMissing(JsonNode schema, ValidationError error, JsonNode instance, string instancePointer, out List<string> missing)
    {
        missing = [];
        try
        {
            var target = JsonPointer.Resolve(instance, instancePointer);
            var node = JsonPointer.Resolve(schema, error.RelativeKeywordLocation?.ToString() ?? "");
            if (target is JsonObject obj && node is JsonArray names)
            {
                foreach (var n in names) { var s = n?.GetValue<string>(); if (s is not null && !obj.ContainsKey(s)) missing.Add(s); }
                return missing.Count > 0;
            }
        }
        catch { /* fall back to the object pointer */ }
        return false;
    }
}
