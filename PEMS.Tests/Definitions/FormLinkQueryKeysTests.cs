using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-894: a link into a form (<c>/f/key?name=value</c>) only carries a value when the form reads that name: a field of the same name (the form host
/// pre-fills it) or a <c>param:</c> source of the form's own load. The engineering document summary once sent <c>?id=</c> to forms that read
/// <c>documentId</c>, so the form opened empty. This checks every shipped page against every shipped form.
/// </summary>
public sealed class FormLinkQueryKeysTests
{
    private static readonly Regex FormLink = new("\"/f/([a-z0-9-]+)\\?([^\"]*)\"", RegexOptions.CultureInvariant);
    private static readonly Regex QueryKey = new("(?:^|&)([A-Za-z0-9_-]+)=", RegexOptions.CultureInvariant);

    private static string SystemDefinitions()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AGENTS.md"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "PEMS.Persistence", "Definitions", "System");
    }

    private static void Names(JsonNode? node, HashSet<string> into)
    {
        switch (node)
        {
            case JsonObject o:
                if (o["name"] is JsonValue v && v.TryGetValue<string>(out var name)) into.Add(name);
                foreach (var (_, child) in o) Names(child, into);
                break;
            case JsonArray a:
                foreach (var child in a) Names(child, into);
                break;
        }
    }

    /// <summary>The query names each shipped form reads: its field names, the <c>param:</c> sources of its load and, for a form with modes, <c>formMode</c>.</summary>
    private static Dictionary<string, HashSet<string>> FormsAndTheirKeys()
    {
        var forms = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var shipped in PEMS.Tests.TestSupport.ShippedDefinitions.All("form", SystemDefinitions()))   // SCRUM-1313: its own file or its container
        {
            var root = shipped.Envelope;
            var payload = root["payload"]?.AsObject();
            if (payload?["fieldsFrom"] is not null) continue;   // the source of its fields reads the whole address
            var keys = new HashSet<string>(StringComparer.Ordinal);
            Names(payload?["fields"], keys);
            Names(payload?["sections"], keys);
            if (payload?["load"]?["args"] is JsonObject args)
                foreach (var (_, source) in args)
                    if (source is JsonValue s && s.TryGetValue<string>(out var text) && text.StartsWith("param:", StringComparison.Ordinal)) keys.Add(text[6..]);
            // SCRUM-1425: a field is also filled by the name it had before its model was converted
            var written = JsonNode.Parse(File.ReadAllText(shipped.File))!;
            if (written["payload"]?["model"]?["legacy"]?.DeepClone() is { } said
                && PEMS.Application.Definitions.LegacyShapes.OfModel(said, written["payload"]!["fields"], (string)written["key"]!)?["columns"] is JsonObject old)
                keys.UnionWith(old.Where(c => keys.Contains((string)c.Value!)).Select(c => c.Key).ToList());
            // SCRUM-1225: a form with modes also reads formMode, the request value that names its mode (create or edit)
            if (payload?[PEMS.Application.Definitions.FormModes.Property] is JsonObject) keys.Add(PEMS.Application.Definitions.FormModes.Parameter);
            forms[(string)root["key"]!] = keys;
        }
        return forms;
    }

    [Fact]
    public void Every_link_into_a_form_names_query_keys_the_form_reads()
    {
        var forms = FormsAndTheirKeys();
        var wrong = new List<string>();
        var checkedLinks = 0;
        foreach (var shipped in PEMS.Tests.TestSupport.ShippedDefinitions.All("page", SystemDefinitions()))   // SCRUM-1313: its own file or its container
            foreach (Match link in FormLink.Matches(PEMS.Persistence.Definitions.ShippedDefinitionFiles.Text(shipped)))
            {
                if (!forms.TryGetValue(link.Groups[1].Value, out var reads)) continue;   // a form shipped elsewhere is not this check's business
                checkedLinks++;
                foreach (Match key in QueryKey.Matches(link.Groups[2].Value))
                    if (!reads.Contains(key.Groups[1].Value)) wrong.Add($"{shipped.Key}.json: /f/{link.Groups[1].Value}?{key.Groups[1].Value}=");
            }
        Assert.True(checkedLinks > 100, "the scan found the form links");
        Assert.Empty(wrong);
    }

    [Fact]
    public void The_engineering_document_summary_carries_the_document_into_Comment_and_Upload()
    {
        var page = PEMS.Tests.TestSupport.ShippedDefinitions.Text("page", "eng-doc-details", SystemDefinitions());
        Assert.Contains("\"/f/eng-doc-comment-add?documentId={{params.id|url}}\"", page, StringComparison.Ordinal);
        Assert.Contains("\"/f/eng-doc-upload-attachment?documentId={{params.id|url}}\"", page, StringComparison.Ordinal);
    }
}
