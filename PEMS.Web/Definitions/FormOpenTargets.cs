using System.Text.Json;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>Every form chooses where a link to it opens, its own page (the default) or the shared form dialog (<c>"openIn": "dialog"</c> in
/// the form definition).</summary>
public static class FormOpenTargets
{
    public const string Dialog = "dialog";

    private static (string Version, string Keys) _cache = ("", "");

    /// <summary>The keys of the published forms that open in the dialog, separated by spaces, in ordinal order; empty when there are none or the store cannot
    /// answer.</summary>
    public static async Task<string> DialogFormsAsync(IDefinitionStore store, CancellationToken ct = default)
    {
        IReadOnlyList<PublishedDefinition> forms;
        try { forms = await store.ListPublishedAsync("form", "core", ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { return ""; }   // the page still renders; every form then opens as a page

        var version = string.Join('|', forms.Select(f => f.Key + ":" + f.ContentHash));
        var cached = _cache;
        if (cached.Version == version) return cached.Keys;

        var keys = new List<string>();
        foreach (var form in forms) keys.AddRange(DialogKeys(form.Key, form.PayloadJson));
        keys.Sort(StringComparer.Ordinal);
        var joined = string.Join(' ', keys);
        _cache = (version, joined);
        return joined;
    }

    /// <summary>The entries of the dialog list for one form. A form with modes: its key and its old <c>{key}-create</c> / <c>{key}-edit</c> keys when every
    /// mode opens in the dialog.</summary>
    public static IEnumerable<string> DialogKeys(string key, string? payloadJson)
    {
        System.Text.Json.Nodes.JsonNode? node = null;
        try { if (!string.IsNullOrWhiteSpace(payloadJson)) node = System.Text.Json.Nodes.JsonNode.Parse(payloadJson); }
        catch (JsonException) { }
        if (!FormModes.HasModes(node)) { if (OpensInDialog(payloadJson)) yield return key; yield break; }
        // of the modes the form offers
        var dialogModes = FormModes.Offered(node).Where(m => OpensInDialog(FormModes.Apply(node!, m).ToJsonString())).ToList();
        if (dialogModes.Count == 2) yield return key;
        foreach (var mode in dialogModes)
        {
            if (dialogModes.Count < 2) yield return key + "/" + mode;
            yield return key + "-" + mode;
        }
    }

    /// <summary>True when a form payload says <c>"openIn": "dialog"</c>; any other value, a missing one or a payload that is not JSON keeps the page.</summary>
    public static bool OpensInDialog(string? payloadJson)
    {
        if (string.IsNullOrWhiteSpace(payloadJson)) return false;
        try
        {
            using var doc = JsonDocument.Parse(payloadJson);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("openIn", out var v)
                && v.ValueKind == JsonValueKind.String
                && string.Equals(v.GetString(), Dialog, StringComparison.Ordinal);
        }
        catch (JsonException) { return false; }
    }
}
