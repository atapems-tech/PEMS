using System.Reflection;
using System.Text.Json.Nodes;

namespace PEMS.UI.Abstractions;

/// <summary>
/// SCRUM-1217 (guideline 10 section 0.4a): sorts a component's options into <b>settings</b> (how a rendered component looks and behaves: fixed
/// values, never text) and <b>inputs</b> (what it shows: texts, values, items, bindings, state). The sorting is data, <c>component-settings.json</c>
/// next to this file (an embedded resource), read the same way by tools/definitions/split_settings_inputs.py. A definition writes a rendered component as
/// <c>{ "component": "button", "settings": { ... }, "inputs": { ... } }</c>.
/// </summary>
public static class ComponentSettings
{
    public const string SettingsKey = "settings";
    public const string InputsKey = "inputs";
    public const string Css = "css";

    private static readonly (HashSet<string> Shared, HashSet<string> Names, Dictionary<string, (HashSet<string> Settings, HashSet<string> Inputs)> Components) Data = Load();

    /// <summary>The three settings every component has: variant, size and css.</summary>
    public static IReadOnlyCollection<string> Shared => Data.Shared;

    /// <summary>Whether the option is a setting of the component (otherwise it is an input).</summary>
    public static bool IsSetting(string componentKey, string option)
    {
        if (Data.Components.TryGetValue(componentKey, out var own))
        {
            if (own.Settings.Contains(option)) return true;
            if (own.Inputs.Contains(option)) return false;
        }
        return Data.Shared.Contains(option) || Data.Names.Contains(option);
    }

    /// <summary>The options of a rendered component as one object for the component: its settings, then its inputs (a copy; the instance is not changed).</summary>
    public static JsonObject Options(JsonObject instance)
    {
        var all = new JsonObject();
        foreach (var group in new[] { SettingsKey, InputsKey })
            if (instance[group] is JsonObject values)
                foreach (var (name, value) in values) all[name] = value?.DeepClone();
        return all;
    }

    /// <summary>The prefix of a component-definition reference (<c>def:key</c>): its options are the template's arguments, all inputs.</summary>
    public const string DefinitionRefPrefix = "def:";

    /// <summary>
    /// Converts every rendered component under the node from the old one-list form <c>"options": { ... }</c> to <c>"settings"</c> and
    /// <c>"inputs"</c>, in the place the options had; an empty group is left out. A rendered component is an object with a text
    /// <c>component</c>. Returns how many were converted; an already converted definition gives 0.
    /// </summary>
    public static int Split(JsonNode? node)
    {
        var count = 0;
        if (node is JsonArray array)
            foreach (var item in array) count += Split(item);
        else if (node is JsonObject obj)
        {
            if (obj["component"] is JsonValue c && c.TryGetValue<string>(out var component) && obj["options"] is JsonObject options)
            {
                var settings = new JsonObject();
                var inputs = new JsonObject();
                foreach (var (name, value) in options.ToList())
                {
                    options.Remove(name);
                    var isSetting = !component.StartsWith(DefinitionRefPrefix, StringComparison.Ordinal) && IsSetting(component, name);
                    (isSetting ? settings : inputs)[name] = value;
                }
                var pairs = obj.ToList();
                obj.Clear();
                foreach (var (name, value) in pairs)
                {
                    if (name != "options") { obj[name] = value; continue; }
                    if (settings.Count > 0) obj[SettingsKey] = settings;
                    if (inputs.Count > 0) obj[InputsKey] = inputs;
                }
                count++;
            }
            foreach (var (_, value) in obj.ToList()) count += Split(value);
        }
        return count;
    }

    private static (HashSet<string>, HashSet<string>, Dictionary<string, (HashSet<string>, HashSet<string>)>) Load()
    {
        using var stream = typeof(ComponentSettings).Assembly.GetManifestResourceStream("PEMS.UI.Abstractions.component-settings.json")
            ?? throw new InvalidOperationException("The embedded component-settings.json is missing.");
        var root = JsonNode.Parse(stream)!.AsObject();
        static HashSet<string> Names(JsonNode? n) => new((n as JsonArray ?? []).Select(v => (string)v!), StringComparer.Ordinal);
        var components = new Dictionary<string, (HashSet<string>, HashSet<string>)>(StringComparer.Ordinal);
        if (root["components"] is JsonObject map)
            foreach (var (key, value) in map) components[key] = (Names(value?["settings"]), Names(value?["inputs"]));
        return (Names(root["shared"]), Names(root["settings"]), components);
    }
}
