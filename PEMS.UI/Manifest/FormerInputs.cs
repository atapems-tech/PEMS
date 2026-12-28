using System.Text.Json.Nodes;

namespace PEMS.UI.Manifest;

/// <summary>Inputs that components no longer have. A stored definition that still names one keeps working: the component is drawn without the input, and the
/// check of an edited definition asks to take it out.</summary>
internal static class FormerInputs
{
    /// <summary>By component, each as a path of names; a list on the way means every item of it.</summary>
    private static readonly Dictionary<string, string[]> Paths = new(StringComparer.OrdinalIgnoreCase)
    {
        ["alert"] = ["skin", "traceId", "traceLabel", "copyLabel", "dismissLabel"],
        ["badge"] = ["skin"],
        ["breadcrumb"] = ["skin"],
        ["button"] = ["skin", "opens", "rowKey"],
        ["comments-thread"] = ["expandAll", "collapseAll"],
        ["context-drawer"] = ["loadingLabel"],
        ["data-grid"] = ["rowDetail", "dockLinks.to", "dockLinks.nav"],
        ["drawer"] = ["skin"],
        ["page-filters"] = ["reset"],
        ["pems-org-chart"] = ["presentation"],
        ["record-view"] = ["fields.itemHrefTemplate", "fields.itemLabelKey"],
        ["row"] = ["gapX", "gapY"],
        ["secret-reveal"] = ["copyLabel", "copiedText", "printLabel", "downloadLabel"],
        ["stepper"] = ["orientation"],
        ["tab-pane"] = ["fade"],
    };

    /// <summary>Takes the former inputs of a component out of its options and names each by its JSON pointer.</summary>
    public static List<string> TakeOut(string component, JsonObject options)
    {
        var found = new List<string>();
        foreach (var path in Paths.GetValueOrDefault(component, [])) TakeOut(options, path.Split('.'), "", found);
        return found;
    }

    private static void TakeOut(JsonNode? node, ReadOnlySpan<string> path, string pointer, List<string> found)
    {
        if (node is JsonArray items)
            for (var i = 0; i < items.Count; i++) TakeOut(items[i], path, $"{pointer}/{i}", found);
        else if (node is JsonObject holder && path.Length > 1) TakeOut(holder[path[0]], path[1..], $"{pointer}/{path[0]}", found);
        else if (node is JsonObject owner && owner.Remove(path[0])) found.Add($"{pointer}/{path[0]}");
    }
}
