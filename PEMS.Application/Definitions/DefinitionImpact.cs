using System.Text.Json;
using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>One finding of an impact check: <c>Severity</c> is <c>safe</c>, <c>warning</c> or <c>blocked</c>; <c>Path</c> points into the payload or names the
/// missing target.</summary>
public sealed record ImpactItem(string Severity, string Path, string Message, string? MessageFa = null);

/// <summary>The verdict of a precheck: <c>allowed</c>, <c>warnings</c> (listed, the caller may go on) or <c>blocked</c> (reasons listed, nothing
/// changes).</summary>
public sealed record ImpactReport(string Verdict, IReadOnlyList<ImpactItem> Items)
{
    public bool Blocked => Verdict == "blocked";

    public static ImpactReport From(IReadOnlyList<ImpactItem> items)
        => new(items.Any(i => i.Severity == "blocked") ? "blocked" : items.Any(i => i.Severity == "warning") ? "warnings" : "allowed", items);

    /// <summary>The report as one line per finding, for a message to a person.</summary>
    public string Text() => string.Join(" ", Items.Where(i => i.Severity != "safe").Select(i => i.Message));

    /// <summary>The same with the Persian message of each finding that has one.</summary>
    public string TextFa() => string.Join(" ", Items.Where(i => i.Severity != "safe").Select(i => i.MessageFa ?? i.Message));
}

/// <summary>What a definition points at: the <c>Kind</c> and <c>Key</c> of the target, the <c>Role</c> of the reference and whether the target <c>Exists</c> as
/// a published definition (components of the interface registry and links to code routes are always reported as existing).</summary>
public sealed record DefinitionTarget(string Kind, string Key, string Role, bool Exists);

/// <summary>A published definition that points at another one: <c>Kind</c> and <c>Key</c> of the user, and the <c>Role</c> of the reference.</summary>
public sealed record DefinitionUsage(string Kind, string Key, string Role);

/// <summary>The impact of a change to a definition: references must exist and be published, a newer payload must keep what stored data needs, a retired version
/// may be published again only if it passes the same check against today's definitions.</summary>
public interface IDefinitionImpact
{
    /// <summary>Who uses this definition: the published definitions whose published version points at <paramref name="kind"/>/<paramref name="key"/>.</summary>
    Task<IReadOnlyList<DefinitionUsage>> UsedByAsync(string kind, string key, CancellationToken ct = default);

    /// <summary>What the published version of the definition points at, with whether each target exists and is published.</summary>
    Task<IReadOnlyList<DefinitionTarget>> ReferencesAsync(int id, CancellationToken ct = default);

    /// <summary>The check before publishing the open draft: its references and its changes against the published version.</summary>
    Task<ImpactReport> PrecheckPublishAsync(int id, CancellationToken ct = default);

    /// <summary>The same check for a draft that is published together with others (a change set): what any of <paramref name="drafts"/> gives counts as there,
    /// what one of them removed counts as missing.</summary>
    Task<ImpactReport> PrecheckPublishAsync(int id, DraftedDefinitions drafts, CancellationToken ct = default) => PrecheckPublishAsync(id, ct);

    /// <summary>The open drafts of the given definitions as one set, for the check above (a definition without a draft is left out).</summary>
    Task<DraftedDefinitions> DraftsOfAsync(IReadOnlyCollection<int> ids, CancellationToken ct = default) => Task.FromResult(DraftedDefinitions.None);

    /// <summary>The check before publishing a retired version again: its references against today's definitions and its changes against the published
    /// version.</summary>
    Task<ImpactReport> PrecheckRollbackAsync(int id, int toVersion, CancellationToken ct = default);

    /// <summary>The same check for one old definition a stored container holds, when only it goes back to what <paramref name="toVersion"/> of its container
    /// holds (<see cref="IDefinitionService.RollbackHeldAsync"/>).</summary>
    Task<ImpactReport> PrecheckHeldRollbackAsync(HeldDefinition held, int toVersion, CancellationToken ct = default)
        => Task.FromResult(ImpactReport.From([new ImpactItem("blocked", "/", "This definition cannot be rolled back on its own.")]));

    /// <summary>The two checks above for several versions, by their number: the definition <paramref name="id"/>, or only <paramref name="held"/> of
    /// it.</summary>
    async Task<IReadOnlyDictionary<int, ImpactReport>> PrecheckRollbacksAsync(int id, HeldDefinition? held, IReadOnlyCollection<int> toVersions,
        CancellationToken ct = default)
    {
        var reports = new Dictionary<int, ImpactReport>();
        foreach (var version in toVersions)
            reports[version] = held is null ? await PrecheckRollbackAsync(id, version, ct) : await PrecheckHeldRollbackAsync(held, version, ct);
        return reports;
    }
}

/// <summary>The compatibility rules between two payloads of one kind. Pure: JSON in, findings out, so every kind gets the rule without its own code.</summary>
public static class DefinitionCompatibility
{
    public static IReadOnlyList<ImpactItem> Analyze(string kind, string fromJson, string toJson)
    {
        JsonNode? from, to;
        try { from = JsonNode.Parse(fromJson); to = JsonNode.Parse(toJson); }
        catch (JsonException) { return [new ImpactItem("blocked", "/", "A payload is not valid JSON.")]; }
        if (from is not JsonObject f || to is not JsonObject t) return [];
        var items = new List<ImpactItem>();
        if (kind == "form" && f["fields"] is JsonArray ff && t["fields"] is JsonArray tf)
        {
            var before = ByName(ff);
            var after = ByName(tf);
            foreach (var (name, old) in before)
            {
                if (!after.TryGetValue(name, out var now))
                    { items.Add(new ImpactItem("blocked", $"/fields/{name}", "The field was removed; values stored under it would be lost.")); continue; }
                var oldKind = old["kind"]?.ToString();
                var newKind = now["kind"]?.ToString();
                if (oldKind != newKind)
                    items.Add(new ImpactItem("warning", $"/fields/{name}/kind",
                        $"The type changed from '{oldKind}' to '{newKind}'; stored values may not fit."));
                if (On(now["required"]) && !On(old["required"]))
                    items.Add(new ImpactItem("warning", $"/fields/{name}/required", "The field became required; older records may be empty."));
            }
            foreach (var (name, added) in after.Where(a => !before.ContainsKey(a.Key)))
                if (On(added["required"])) items.Add(new ImpactItem("warning", $"/fields/{name}", "A new required field; existing records have no value."));
        }
        else
        {
            foreach (var (name, _) in f.Where(p => !t.ContainsKey(p.Key)))
                items.Add(new ImpactItem("warning", "/" + name, "The property was removed."));
            if (kind == SlugKinds.Model) items.AddRange(OfFields(f, t));
        }
        return items;
    }

    private static ImpactItem Warning(string path, (string En, string Fa) text) => new("warning", path, text.En, text.Fa);

    private static IEnumerable<ImpactItem> OfFields(JsonObject from, JsonObject to)
    {
        var (before, after) = (ByName(from["fields"] as JsonArray ?? [], "slug"), ByName(to["fields"] as JsonArray ?? [], "slug"));
        var adopt = to["adopt"] as JsonObject;
        foreach (var (slug, now) in after)
        {
            var mapped = (adopt?["columns"] as JsonObject)?.ContainsKey(slug) == true;
            if (!before.TryGetValue(slug, out var old))
            {
                if (adopt is not null && !mapped && !On(adopt["write"]))
                    yield return Warning($"/fields/{slug}", InBoth("impact.columnNothingFills", slug));
                continue;
            }
            var (was, type) = (old["type"]?.ToString() ?? "", now["type"]?.ToString() ?? "");
            var change = (to["changed"] as JsonObject)?[slug] as JsonObject;
            var isNew = change is not null && !JsonNode.DeepEquals(change, (from["changed"] as JsonObject)?[slug]);
            if (mapped || (was == type && !isNew)) continue;
            var (en, fa) = was == type ? InBoth("impact.sizeChanges", slug) : InBoth("impact.typeChanges", slug, was, type);
            var (then, thenFa) = InBoth(change?["values"]?.ToString() switch
            {
                "convert" => "impact.valuesConverted",
                "empty" => "impact.valuesEmpty",
                _ => "impact.valuesUndecided",
            });
            yield return Warning($"/fields/{slug}/type", ($"{en} {then}", $"{fa} {thenFa}"));
        }
    }

    private static Dictionary<string, JsonObject> ByName(JsonArray fields, string property = "name")
    {
        var map = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var node in fields)
            if (node is JsonObject o && o[property]?.ToString() is { Length: > 0 } name) map[name] = o;
        return map;
    }
}

/// <summary>The two-person publish rule: a protected definition is published by a person other than the one who made the draft, so a critical page never
/// changes by one person alone. Pure.</summary>
public static class TwoPersonPublish
{
    public static bool IsProtected(string? setting, string kind, string key)
        => (setting ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(e => string.Equals(e, kind + ":" + key, StringComparison.OrdinalIgnoreCase)
                || string.Equals(e, kind + ":*", StringComparison.OrdinalIgnoreCase));

    /// <summary>True when the publish must wait for another person: the definition is protected and the publisher made the draft.</summary>
    public static bool NeedsSecondApprover(string? setting, string kind, string key, string? draftCreatedBy, string publisher)
        => IsProtected(setting, kind, key) && !string.IsNullOrWhiteSpace(draftCreatedBy)
            && string.Equals(draftCreatedBy, publisher, StringComparison.OrdinalIgnoreCase);

    public const string Message = "This definition is protected: another person with the permission to publish must publish it, not the person who made the "
        + "draft.";

    /// <summary>The protected definition (<c>kind key</c>) that keeps <paramref name="publisher"/> from publishing the open draft of <paramref name="id"/>, or
    /// null.</summary>
    public static async Task<string?> WaitsForAsync(IDefinitionService definitions, string? setting, int id, string publisher, bool membersOnly = false,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(setting)) return null;
        var detail = await definitions.GetAsync(id, ct);
        var draft = await definitions.GetDraftAsync(id, ct);
        if (!detail.Success || !draft.Success) return null;
        var (summary, author) = (detail.Value!.Summary, draft.Value!.Info.CreatedBy);
        if (!membersOnly && NeedsSecondApprover(setting, summary.Kind, summary.Key, author, publisher)) return summary.Kind + " " + summary.Key;
        var published = summary.PublishedVersion is { } number && await definitions.GetVersionAsync(id, number, ct) is { Success: true } current
            ? current.Value!.PayloadJson : null;
        // a workflow of a model and a screen of a module are protected under their own name too, whatever in them is changed
        return DefinitionMembers.Changed(summary.Kind, summary.Key, published, draft.Value.PayloadJson).Select(c => (c.Kind, c.Key))
            .Concat(NestedDefinitions.Changed(summary.Kind, published, draft.Value.PayloadJson))
            .Where(c => !membersOnly || !DefinitionSections.IsContainerKind(c.Kind))
            .Where(c => NeedsSecondApprover(setting, c.Kind, c.Key, author, publisher)).Select(c => c.Kind + " " + c.Key).FirstOrDefault();
    }
}
