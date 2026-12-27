using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;

namespace PEMS.Persistence.Services;

/// <summary>What a customer's version of a shipped definition differs in, and whether the product changed since.</summary>
public sealed partial class DefinitionService
{
    private const int MaxDiffEntries = 200;

    public async Task<DefinitionOutcome<DefinitionUpstream>> GetUpstreamAsync(int id, CancellationToken ct = default)
    {
        var def = await LoadAsync(id, tracking: false, ct);
        if (def == null) return DefinitionOutcome<DefinitionUpstream>.NotFound();
        var shipped = ShippedOf(def);
        if (def.Origin != DefinitionOrigin.System || shipped == null || def.PublishedVersion is not { } published)
            return DefinitionOutcome<DefinitionUpstream>.NotFound();

        // the shipped version the customer's published version descends from: follow ClonedFromVersionId back to a version made by shipping
        var basedOn = BasedOnShipped(def, published);
        var upstreamChanged = def.IsCustomized && basedOn != null && basedOn != shipped.VersionNumber;
        return Upstream(def.IsCustomized, upstreamChanged, shipped.VersionNumber, basedOn, published.VersionNumber, published.PayloadJson, shipped.PayloadJson);
    }

    private static DefinitionOutcome<DefinitionUpstream> Upstream(bool customized, bool upstreamChanged, int shippedVersion, int? basedOn, int publishedVersion,
        string publishedJson, string shippedJson)
    {
        var diff = new List<DefinitionDiffEntry>();
        if (customized) DiffNode("", JsonNode.Parse(publishedJson), JsonNode.Parse(shippedJson), diff, MaxDiffEntries);
        return DefinitionOutcome<DefinitionUpstream>.Ok(new DefinitionUpstream(customized, upstreamChanged, shippedVersion, basedOn, publishedVersion, diff,
            diff.Count >= MaxDiffEntries));
    }

    private static int? BasedOnShipped(Definition def, DefinitionVersion from)
    {
        var seen = new HashSet<int>();
        for (var v = from; v != null && seen.Add(v.DefinitionVersionId);
            v = v.ClonedFromVersionId is { } id ? def.Versions.FirstOrDefault(x => x.DefinitionVersionId == id) : null)
            // the summary: a version of before SCRUM-1273
            if (v.IsShipped || v.ChangeSummary?.StartsWith(ShippedSummary, StringComparison.Ordinal) == true) return v.VersionNumber;
        return null;
    }

    /// <summary>Leaf-level structural difference between two JSON values: objects by property, arrays by index.</summary>
    internal static void DiffNode(string pointer, JsonNode? published, JsonNode? shipped, List<DefinitionDiffEntry> into, int cap)
    {
        if (into.Count >= cap) return;
        if (published is JsonObject po && shipped is JsonObject so)
        {
            foreach (var key in po.Select(p => p.Key).Union(so.Select(p => p.Key)).OrderBy(k => k, StringComparer.Ordinal))
                DiffNode(pointer + "/" + key.Replace("~", "~0").Replace("/", "~1"), po[key], so[key], into, cap);
            return;
        }
        if (published is JsonArray pa && shipped is JsonArray sa)
        {
            for (var i = 0; i < Math.Max(pa.Count, sa.Count); i++)
                DiffNode(pointer + "/" + i, i < pa.Count ? pa[i] : null, i < sa.Count ? sa[i] : null, into, cap);
            return;
        }
        var a = published?.ToJsonString();
        var b = shipped?.ToJsonString();
        if (a == b) return;
        into.Add(new DefinitionDiffEntry(pointer.Length == 0 ? "/" : pointer,
            published is null ? "added-upstream" : shipped is null ? "removed-upstream" : "changed", a, b));
    }
}
