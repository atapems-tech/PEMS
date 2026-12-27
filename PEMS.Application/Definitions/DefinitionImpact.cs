using System.Text.Json;
using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>One finding of an impact check: <c>Severity</c> is <c>safe</c>, <c>warning</c> or <c>blocked</c>; <c>Path</c> points into the payload or names the
/// missing target; <c>MessageFa</c> is the message in Persian when the finding has one .</summary>
public sealed record ImpactItem(string Severity, string Path, string Message, string? MessageFa = null);

/// <summary>The verdict of a precheck: <c>allowed</c>, <c>warnings</c> (listed, the caller may go on) or <c>blocked</c> (reasons listed, nothing
/// changes).</summary>
public sealed record ImpactReport(string Verdict, IReadOnlyList<ImpactItem> Items)
{
    public bool Blocked => Verdict == "blocked";

    public static ImpactReport From(IReadOnlyList<ImpactItem> items)
        => new(items.Any(i => i.Severity == "blocked") ? "blocked" : items.Any(i => i.Severity == "warning") ? "warnings" : "allowed", items);

    /// <summary>The report as one line per finding, for a message to a person.</summary>
    public string Text() => string.Join(" ", Items.Where(i => i.Severity != "safe").Select(i => $"[{i.Severity}] {i.Path}: {i.Message}"));

    /// <summary>The same with the Persian message of each finding that has one.</summary>
    public string TextFa() => string.Join(" ", Items.Where(i => i.Severity != "safe").Select(i => $"[{i.Severity}] {i.Path}: {i.MessageFa ?? i.Message}"));
}

/// <summary>What a definition points at: the <c>Kind</c> and <c>Key</c> of the target, the <c>Role</c> of the reference and whether the target <c>Exists</c> as
/// a published definition (components of the interface registry and links to code routes are always reported as existing).</summary>
public sealed record DefinitionTarget(string Kind, string Key, string Role, bool Exists);

/// <summary>A published definition that points at another one: <c>Kind</c> and <c>Key</c> of the user, and the <c>Role</c> of the reference.</summary>
public sealed record DefinitionUsage(string Kind, string Key, string Role);

/// <summary>
/// The impact of a change to a definition: references must exist and be published, a newer payload must keep what stored data needs, a retired version may be
/// published again only if it passes the same check against today's definitions. Read-only: nothing is changed by asking.
/// </summary>
public interface IDefinitionImpact
{
    /// <summary>Who uses this definition: the published definitions whose published version points at <paramref name="kind"/>/<paramref name="key"/>.</summary>
    Task<IReadOnlyList<DefinitionUsage>> UsedByAsync(string kind, string key, CancellationToken ct = default);

    /// <summary>What the published version of the definition points at, with whether each target exists and is published .</summary>
    Task<IReadOnlyList<DefinitionTarget>> ReferencesAsync(int id, CancellationToken ct = default);

    /// <summary>The check before publishing the open draft: its references and its changes against the published version.</summary>
    Task<ImpactReport> PrecheckPublishAsync(int id, CancellationToken ct = default);

    /// <summary>
    /// the same check for a draft that is published together with others (a change set): what any of <paramref name="drafts"/> gives counts as there, what one
    /// of them removed counts as missing. The default: the draft alone.
    /// </summary>
    Task<ImpactReport> PrecheckPublishAsync(int id, DraftedDefinitions drafts, CancellationToken ct = default) => PrecheckPublishAsync(id, ct);

    /// <summary>The open drafts of the given definitions as one set, for the check above (a definition without a draft is left out). The default:
    /// none.</summary>
    Task<DraftedDefinitions> DraftsOfAsync(IReadOnlyCollection<int> ids, CancellationToken ct = default) => Task.FromResult(DraftedDefinitions.None);

    /// <summary>The check before publishing a retired version again: its references against today's definitions and its changes against the published
    /// version.</summary>
    Task<ImpactReport> PrecheckRollbackAsync(int id, int toVersion, CancellationToken ct = default);

    /// <summary>
    /// the same check for one old definition a stored container holds, when only it goes back to what <paramref name="toVersion"/> of its container holds
    /// (<see cref="IDefinitionService.RollbackHeldAsync"/>): what its own document needs and changes. The default refuses.
    /// </summary>
    Task<ImpactReport> PrecheckHeldRollbackAsync(HeldDefinition held, int toVersion, CancellationToken ct = default)
        => Task.FromResult(ImpactReport.From([new ImpactItem("blocked", "/", "This definition cannot be rolled back on its own.")]));
}

/// <summary>
/// The compatibility rules between two payloads of one kind: a form field that disappears is a data loss (stored values have no place), a field that changes
/// its type or becomes required is breaking, a property of another kind that disappears is breaking, everything else is safe. A model tells in plain words what
/// becomes of the values of a field whose type changed. Pure: JSON in, findings out, so every kind gets the rule without its own code.
/// </summary>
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
                if (IsTrue(now["required"]) && !IsTrue(old["required"]))
                    items.Add(new ImpactItem("warning", $"/fields/{name}/required", "The field became required; older records may be empty."));
            }
            foreach (var (name, added) in after.Where(a => !before.ContainsKey(a.Key)))
                if (IsTrue(added["required"])) items.Add(new ImpactItem("warning", $"/fields/{name}", "A new required field; existing records have no value."));
        }
        else
        {
            foreach (var (name, _) in f.Where(p => !t.ContainsKey(p.Key)))
                items.Add(new ImpactItem("warning", "/" + name, "The property was removed."));
            if (kind == SlugKinds.Model) items.AddRange(OfFields(f, t));
        }
        return items;
    }

    /// <summary>The fields of a model whose type changed (<c>changed</c>, or without it: the column stays as it was), and new fields of a table the model only
    /// reads.</summary>
    private static IEnumerable<ImpactItem> OfFields(JsonObject from, JsonObject to)
    {
        var (before, after) = (ByName(from["fields"] as JsonArray ?? [], "slug"), ByName(to["fields"] as JsonArray ?? [], "slug"));
        var adopt = to["adopt"] as JsonObject;
        foreach (var (slug, now) in after)
        {
            var mapped = (adopt?["columns"] as JsonObject)?.ContainsKey(slug) == true;
            if (!before.TryGetValue(slug, out var old))
            {
                if (adopt is not null && !mapped && !IsTrue(adopt["write"]))
                    yield return new("warning", $"/fields/{slug}", $"'{slug}' gets a column of its own in a table this model only reads, so nothing fills it.",
                        $"«{slug}» ستونی از خودش در جدولی می‌گیرد که این مدل فقط آن را می‌خواند، پس چیزی آن را پر نمی‌کند.");
                continue;
            }
            var (was, type) = (old["type"]?.ToString() ?? "", now["type"]?.ToString() ?? "");
            var change = (to["changed"] as JsonObject)?[slug] as JsonObject;
            var isNew = change is not null && !JsonNode.DeepEquals(change, (from["changed"] as JsonObject)?[slug]);
            if (mapped || (was == type && !isNew)) continue;
            var (en, fa) = was == type ? ($"The size of '{slug}' changes.", $"اندازه «{slug}» تغییر می‌کند.")
                : ($"The type of '{slug}' changes from {was} to {type}.", $"نوع «{slug}» از {was} به {type} تغییر می‌کند.");
            var (then, thenFa) = change?["values"]?.ToString() switch
            {
                "convert" => ("Every value that fits is taken over. A value that does not fit leaves the field empty; it stays in the old column and comes "
                    + "back when the change is undone.",
                    "هر مقداری که جا شود منتقل می‌شود. مقداری که جا نشود فیلد را خالی می‌گذارد؛ در ستون پیشین می‌ماند و با برگرداندنِ تغییر بازمی‌گردد."),
                "empty" => ("The field starts empty in every record; the old values stay in the old column.",
                    "فیلد در همه رکوردها خالی شروع می‌کند؛ مقدارهای پیشین در ستون پیشین می‌مانند."),
                _ => ("The database keeps the old column until the model says what becomes of the values (convert or empty).",
                    "پایگاه داده ستون پیشین را نگه می‌دارد تا مدل بگوید با مقدارها چه شود (convert یا empty)."),
            };
            yield return new("warning", $"/fields/{slug}/type", $"{en} {then}", $"{fa} {thenFa}");
        }
    }

    private static bool IsTrue(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    private static Dictionary<string, JsonObject> ByName(JsonArray fields, string property = "name")
    {
        var map = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var node in fields)
            if (node is JsonObject o && o[property]?.ToString() is { Length: > 0 } name) map[name] = o;
        return map;
    }
}

/// <summary>
/// The two-person publish rule: a protected definition is published by a person other than the one who made the draft, so a critical page never changes by one
/// person alone. Protected definitions are the setting <c>Definitions:ProtectedDefinitions</c>: a comma separated list of <c>kind:key</c> or <c>kind:*</c>
/// (every definition of a kind). The rule is enforced by the REST publish and by the workbench alike; the permission to publish (Definitions.Approve) is still
/// needed. Pure.
/// </summary>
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

    /// <summary>
    /// the protected definition (<c>kind key</c>) that keeps <paramref name="publisher"/> from publishing the open draft of <paramref name="id"/>, or null. A
    /// container holds many old definitions, so besides the row itself every definition the draft changes, adds or removes in it is tested by its old kind and
    /// key, as before the containers; a protected one the draft does not touch is no reason. <paramref name="membersOnly"/>: a change set, where a module,
    /// model, screen or workflow itself has no two-person rule (its administrator may publish an own edit).
    /// </summary>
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
        return DefinitionMembers.Changed(summary.Kind, summary.Key, published, draft.Value.PayloadJson)
            .Where(c => !membersOnly || !SlugKinds.DefinitionKinds.Contains(c.Kind, StringComparer.Ordinal))
            .Where(c => NeedsSecondApprover(setting, c.Kind, c.Key, author, publisher)).Select(c => c.Kind + " " + c.Key).FirstOrDefault();
    }
}
