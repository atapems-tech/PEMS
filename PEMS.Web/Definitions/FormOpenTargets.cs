using System.Text.Json;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-939, G-12 (owner decision 2026-12-03): every form chooses where a link to it opens, its own page (the default, as at the baseline) or the shared form
/// dialog (<c>"openIn": "dialog"</c> in the form definition). The layout writes the keys of the dialog forms on <c>&lt;body data-pems-dialog-forms&gt;</c>; the grid
/// script opens a dialog only for a link to one of them (or a link with its own modal flag). The list is worked out again only when a published form changes.
/// </summary>
public static class FormOpenTargets
{
    /// <summary>The value of <c>openIn</c> that opens the form in the dialog.</summary>
    public const string Dialog = "dialog";

    private static (string Version, string Keys) _cache = ("", "");

    /// <summary>The keys of the published forms that open in the dialog, separated by spaces, in ordinal order; empty when there are none or the store cannot answer.</summary>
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

    /// <summary>
    /// SCRUM-1225: the entries of the dialog list for one form. A plain form: its key when it opens in the dialog. A form with modes: its key and its old
    /// <c>{key}-create</c> / <c>{key}-edit</c> keys when every mode opens in the dialog; otherwise <c>{key}/{mode}</c> and the old key of each mode that does
    /// (pems-grid.js takes the mode of a link from <c>formMode</c>, else a record id in the address means edit).
    /// </summary>
    public static IEnumerable<string> DialogKeys(string key, string? payloadJson)
    {
        System.Text.Json.Nodes.JsonNode? node = null;
        try { if (!string.IsNullOrWhiteSpace(payloadJson)) node = System.Text.Json.Nodes.JsonNode.Parse(payloadJson); }
        catch (JsonException) { }
        if (!FormModes.HasModes(node)) { if (OpensInDialog(payloadJson)) yield return key; yield break; }
        var dialogModes = FormModes.Offered(node).Where(m => OpensInDialog(FormModes.Apply(node!, m).ToJsonString())).ToList();   // SCRUM-1270: of the modes the form offers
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
