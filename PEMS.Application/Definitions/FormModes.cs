using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PEMS.Application.Definitions;

/// <summary>
/// one form serves both the new record and the saved one. The payload holds what both modes share and
/// <c>"modes": { "create": {...}, "edit": {...} }</c> holds what one mode changes: any top-level property of the form (title, submitLabel, actionKey, load,
/// sections, ...) replaced as a JSON merge patch (null removes it), and <c>"fields": { "name": {...} | null }</c>, a merge patch for that field
/// (readOnly, hidden, required, default, label, ...) or null when the field is not part of that mode. The field order is the payload's.
/// The mode is the explicit <c>formMode</c> value of the request, else <c>edit</c> when the request carries a record id and <c>create</c> without one.
/// A form without <c>modes</c> is returned unchanged, byte for byte.
/// a mode set to <c>false</c> (<c>"modes": { "create": false }</c>) is a mode the form does not offer: the pipeline answers it as not found (the new address of
/// an edit-only form, say), and the checks and references of the form skip it. At least one mode stays offered.
/// </summary>
public static class FormModes
{
    public const string Create = "create";
    public const string Edit = "edit";
    /// <summary>The request value that names the mode explicitly (a form may have a field named <c>mode</c>, so the name is longer).</summary>
    public const string Parameter = "formMode";
    public const string Property = "modes";

    /// <summary>Top-level properties a mode may not change: the identity of the form and what the pipeline reads before the mode is known.</summary>
    public static readonly IReadOnlySet<string> Fixed = new HashSet<string>(StringComparer.Ordinal) { "id", "permission", Property };

    private static readonly Regex OldKey = new("^(?<base>[a-z0-9][a-z0-9._-]*)-(?<mode>create|edit)$", RegexOptions.Compiled);

    public static bool IsMode(string? mode) => mode is Create or Edit;

    /// <summary>The mode of a request: the explicit <see cref="Parameter"/>, else edit with a record id and create without.</summary>
    public static string ModeOf(IReadOnlyDictionary<string, string>? parameters, string? forced = null)
    {
        if (IsMode(forced)) return forced!;
        if (parameters is not null && parameters.TryGetValue(Parameter, out var explicitMode) && IsMode(explicitMode)) return explicitMode;
        return parameters is not null && parameters.TryGetValue("id", out var id) && !string.IsNullOrWhiteSpace(id) ? Edit : Create;
    }

    /// <summary>The merged key and the mode an old <c>{base}-create</c> / <c>{base}-edit</c> key stands for; false for any other key.</summary>
    public static bool TryOldKey(string key, out string mergedKey, out string mode)
    {
        var m = OldKey.Match(key ?? "");
        mergedKey = m.Success ? m.Groups["base"].Value : "";
        mode = m.Success ? m.Groups["mode"].Value : "";
        return m.Success;
    }

    public static bool HasModes(JsonNode? payload) => payload is JsonObject o && o[Property] is JsonObject;

    /// <summary>False when the form's <c>modes</c> set <paramref name="mode"/> to <c>false</c> (the form does not offer it); true otherwise, a form without
    /// modes included.</summary>
    public static bool Offers(JsonNode? payload, string mode)
        => !(payload is JsonObject o && o[Property] is JsonObject modes && modes[mode] is JsonValue v && v.GetValueKind() == JsonValueKind.False);

    /// <summary>The modes <paramref name="payload"/> offers, of create and edit (both for a form without modes).</summary>
    public static IReadOnlyList<string> Offered(JsonNode? payload) => new[] { Create, Edit }.Where(m => Offers(payload, m)).ToList();

    /// <summary>The form as it is in <paramref name="mode"/>: a new node; the payload itself is not changed. Without <c>modes</c> the payload node itself is
    /// returned.</summary>
    public static JsonNode Apply(JsonNode payload, string mode)
    {
        if (payload is not JsonObject root || root[Property] is not JsonObject modes) return payload;
        var result = (JsonObject)root.DeepClone();
        result.Remove(Property);
        if (modes[mode] is not JsonObject patch) return result;
        foreach (var (name, value) in patch)
        {
            if (Fixed.Contains(name)) continue;   // refused by the validator; never applied
            if (name == "fields") { PatchFields(result, value as JsonObject); continue; }
            Merge(result, name, value);
        }
        return result;
    }

    private static void PatchFields(JsonObject form, JsonObject? patch)
    {
        if (patch is null || form["fields"] is not JsonArray fields) return;
        for (var i = fields.Count - 1; i >= 0; i--)
        {
            if (fields[i] is not JsonObject field || field["name"] is not JsonValue nameValue || !nameValue.TryGetValue<string>(out var name)
                || !patch.TryGetPropertyValue(name, out var fieldPatch)) continue;
            if (fieldPatch is null) { fields.RemoveAt(i); continue; }
            if (fieldPatch is JsonObject p) foreach (var (k, v) in p) Merge(field, k, v);
        }
    }

    /// <summary>RFC 7386: null removes, an object merges into an object, anything else replaces.</summary>
    private static void Merge(JsonObject target, string name, JsonNode? value)
    {
        if (value is null) { target.Remove(name); return; }
        if (value is JsonObject patch && target[name] is JsonObject existing)
        {
            foreach (var (k, v) in patch) Merge(existing, k, v);
            return;
        }
        target[name] = value.DeepClone();
    }

    /// <summary>What is wrong with the <c>modes</c> of a form payload as a shape (the effective forms are checked by the form kind): pointer and
    /// message.</summary>
    public static IReadOnlyList<(string Pointer, string Message)> CheckShape(JsonNode? payload)
    {
        var errors = new List<(string, string)>();
        if (payload is not JsonObject root || !root.TryGetPropertyValue(Property, out var node)) return errors;
        if (node is not JsonObject modes) { errors.Add(("/modes", "modes is an object with create and edit.")); return errors; }
        var names = (root["fields"] as JsonArray)?.OfType<JsonObject>().Select(f => f["name"]?.ToString()).Where(n => n is not null)
            .ToHashSet(StringComparer.Ordinal) ?? [];
        foreach (var (mode, value) in modes)
        {
            var at = "/modes/" + mode;
            if (!IsMode(mode)) { errors.Add((at, "A mode is create or edit.")); continue; }
            if (value is JsonValue off && off.GetValueKind() == JsonValueKind.False) continue;   // the form does not offer this mode
            if (value is not JsonObject patch)
                { errors.Add((at, "A mode is an object of the properties it changes, or false when the form does not offer it.")); continue; }
            foreach (var (name, v) in patch)
            {
                if (Fixed.Contains(name)) errors.Add(($"{at}/{name}", $"'{name}' is the same in every mode; it belongs to the form itself."));
                else if (name == "fields")
                {
                    if (v is not JsonObject fieldPatches)
                        { errors.Add(($"{at}/fields", "fields of a mode map a field name to its changes, or to null when the field is not in that mode."));
                            continue; }
                    foreach (var (field, fp) in fieldPatches)
                    {
                        if (!names.Contains(field)) errors.Add(($"{at}/fields/{field}", $"The form has no field '{field}'."));
                        else if (fp is not null and not JsonObject)
                            errors.Add(($"{at}/fields/{field}", "A field of a mode is an object of its changes, or null."));
                        else if (fp is JsonObject o && o.ContainsKey("name")) errors.Add(($"{at}/fields/{field}/name", "A mode does not rename a field."));
                    }
                }
            }
        }
        if (Offered(root).Count == 0) errors.Add(("/modes", "A form offers at least one mode: create, edit or both."));
        return errors;
    }
}
