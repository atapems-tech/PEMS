using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// What a page shows of a module that is switched off: nothing, and no problem (SwitchedOff). Without a switched-off module nothing is asked.
public sealed partial class PageRenderer
{
    /// <summary>The parts of a region without those of a switched-off module, and without a heading that stood over them alone.</summary>
    private async Task<IReadOnlyList<JsonObject>> LiveAsync(JsonArray instances, CancellationToken ct)
    {
        var all = instances.OfType<JsonObject>().ToList();
        if (store.Switch is not { Any: true }) return all;
        var live = new List<JsonObject>();
        var left = false;   // the part after this one is left out
        foreach (var part in Enumerable.Reverse(all))
        {
            left = await IsOffPartAsync(part, ct) || left && IsHeading(part)
                && (live.LastOrDefault() is not { } next || IsHeading(next) || TabOf(next) != TabOf(part));
            if (!left) live.Add(part);
        }
        live.Reverse();
        return live;
    }

    private static string? TabOf(JsonObject part) => Str((part["tab"] as JsonObject)?["key"]);

    private static bool IsHeading(JsonObject part)
        => ComponentSettings.Options(part)["blocks"] is JsonArray { Count: > 0 } blocks && Objects(blocks).All(b => b["level"] is not null);

    /// <summary>A shared part is of the module that keeps it. Any other part is of the module its rows come from; one that reads no rows is of the module it leads to, or all its buttons lead to.</summary>
    private async Task<bool> IsOffPartAsync(JsonObject part, CancellationToken ct)
    {
        if (Str(part["component"]) is { } component && ComponentTemplate.IsDefinitionRef(component) && store.Switch!.IsDisabledPart(ComponentTemplate.KeyOf(component))) return true;
        var options = ComponentSettings.Options(part);
        var bindings = (part["bindings"] as JsonObject ?? []).Select(b => b.Value).OfType<JsonObject>().ToList();
        var sources = bindings.Select(b => Str(b["source"])).Append(Str(options["url"])).OfType<string>().ToList();
        foreach (var address in sources)
            if (store.IsOff(address) || PageFilterChoices.KeyOf(address) is { } key && await store.IsOffSourceAsync(key, null, ct)) return true;
        if (store.IsOff(Str(((part["bindings"] as JsonObject)?["navItems"] as JsonObject)?["href"]))) return true;
        return sources.Count == 0 && (store.IsOff(AddressOf(options) ?? ActionOf(options))
            || options["blocks"] is JsonArray { Count: > 0 } blocks && Objects(blocks).All(b => store.IsOff(AddressOf(b))));
    }

    /// <summary>The address of the action a part runs, which it names by its key.</summary>
    private static string? ActionOf(JsonObject options) => Str(options["action"]) is { Length: > 0 } key ? "/a/" + key : null;

    /// <summary>Leaves out every button that leads into a switched-off module and the link of what else does, at any depth; false when a part that is only a
    /// list of buttons has none left.</summary>
    private bool KeepLive(JsonObject options)
    {
        if (store.Switch is not { Any: true }) return true;
        var filled = Filled(options);
        KeepIn(options);
        return filled.All(list => list.Count > 0);

        void KeepIn(JsonObject node)
        {
            foreach (var (name, value) in node.ToList())
            {
                if (name != "url" && store.IsOff(Str(value))) node.Remove(name);
                if (value is JsonObject inner) KeepIn(inner);
                foreach (var entry in Objects(value).ToList())   // an array, or none
                    // an entry of items keeps its text: a step of a trail, a value
                    if (name != "items" && Buttons.Contains(name) && store.IsOff(AddressOf(entry))) ((JsonArray)value!).Remove(entry);
                    else
                    {
                        KeepIn(entry);
                        // a column of row buttons that has none left
                        if (Str(entry["type"]) == "actions" && entry["actions"] is JsonArray { Count: 0 }) ((JsonArray)value!).Remove(entry);
                    }
            }
        }
    }
}
