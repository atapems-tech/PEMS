using System.Text.Json;
using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>Where a reference <c>appKey:kind:key</c> is stored: the row that is read and changed, and the part of it that is meant (its head, or a member);
/// <c>Held</c> is null for the whole row with all its sections.</summary>
public sealed record ServedDefinition(DefinitionSummary Row, HeldDefinition? Held)
{
    /// <summary>True for a part under another kind or key than the row's own; false for the row itself and for a head of the same name.</summary>
    public bool IsMember => Held is { SameRow: false };

    /// <summary>The definition as the caller asked for it: the row's state (its id, versions, draft and revision) under the definition's own kind, key and
    /// title.</summary>
    public DefinitionSummary Summary => !IsMember ? Row : Row with
    {
        Kind = Held!.Definition.Kind, Key = Held.Definition.Key, AppKey = Held.Definition.AppKey, TitleJson = Held.Definition.TitleJson
            ?? Row.TitleJson, DescriptionJson = Held.DescriptionJson,
    };

    /// <summary>The document that is meant in a payload of the row; null when that payload does not hold it. What a shared piece writes stands in it as if it
    /// were written there.</summary>
    public string? DocumentIn(string payloadJson)
        => ServedDefinitions.Parse(payloadJson) is not { } root ? null : Held is null ? SharedPieces.Shown(root).ToJsonString()
            : DefinitionSections.Locate(Row.Kind, Row.Key, root, Held.Definition.Kind, Held.Definition.Key)?.PayloadJson;
}

/// <summary>The open draft of a served definition, otherwise its published version: the row's payload, and the definition's own document in it.</summary>
public sealed record ServedPayload(DefinitionVersionInfo Info, string RowPayload, string? OwnJson, bool IsDraft)
{
    /// <summary>The definition's own document as JSON; null when the payload does not hold it.</summary>
    public JsonObject? Root => ServedDefinitions.Parse(OwnJson);

    /// <summary>The keys of the workflows or screens the row holds in its published version; the others are only being made.</summary>
    public IReadOnlySet<string> Published { get; init; } = new HashSet<string>();
}

/// <summary>The one lookup by which a definition is read and changed under its own kind and key, wherever it is stored. The editor, the designers, the
/// workbench, the history, the export and the preview ask it, so what is shown and what is changed is always the same document.</summary>
public static class ServedDefinitions
{
    public const string BadReference = "The reference is appKey:kind:key.";

    /// <summary>The mark at the end of a reference (<c>appKey:kind:key@stored</c>) that asks for the row as it is stored: with all its sections, not its head
    /// alone. The editor, its forms and the designer operations get the reference from each other, so the whole editor then shows and changes the sections
    /// themselves (a model's <c>import</c>, a module's <c>contents</c>: places the head does not have).</summary>
    public const string StoredMark = "@stored";

    public static bool IsStored(string? reference) => reference is not null && reference.EndsWith(StoredMark, StringComparison.Ordinal);

    public static string Plain(string? reference)
    {
        var plain = reference ?? "";
        while (plain.EndsWith(StoredMark, StringComparison.Ordinal)) plain = plain[..^StoredMark.Length];
        return plain;
    }

    /// <summary>The stored place of <c>appKey:kind:key</c>, or null.</summary>
    public static Task<ServedDefinition?> FindAsync(IDefinitionService definitions, string? reference, bool drafts = true, CancellationToken ct = default)
        => Plain(reference).Split(':', 3) is [var appKey, var kind, { Length: > 0 } key]
            ? IsStored(reference) ? StoredAsync(definitions, appKey, kind, key, ct) : FindAsync(definitions, appKey, kind, key, drafts, ct)
            : Task.FromResult<ServedDefinition?>(null);

    // The row itself, or the row that holds the part, read and changed as it is stored
    private static async Task<ServedDefinition?> StoredAsync(IDefinitionService definitions, string appKey, string kind, string key, CancellationToken ct)
    {
        var holder = await definitions.HolderAsync(appKey, kind, key, ct) is { SameRow: false } held
            ? await definitions.FindAsync(held.ContainerAppKey, held.ContainerKind, held.ContainerKey, ct) : null;
        var row = holder ?? await definitions.FindAsync(appKey, kind, key, ct);
        return row is null ? null : new(row, null);
    }

    public static async Task<ServedDefinition?> FindAsync(IDefinitionService definitions, string appKey, string kind, string key, bool drafts = true,
        CancellationToken ct = default)
    {
        if (await definitions.HolderAsync(appKey, kind, key, ct) is { } held
            && await definitions.FindAsync(held.ContainerAppKey, held.ContainerKind, held.ContainerKey, ct) is { } container)
            return new(container, held);
        // a part made on its own stands in a screen of its key (DefinitionSections.ScreenOf)
        var row = await definitions.FindAsync(appKey, kind, key, ct)
            ?? await definitions.FindAsync(appKey, DefinitionSections.Screen, key, ct);
        if (row is null) return drafts ? await InDraftOfHomeAsync(definitions, appKey, kind, key, ct) : null;
        // before the first publish the head and the parts are found as the open draft has them
        if (drafts && row.PublishedVersion is null && await definitions.GetDraftAsync(row.Id, ct) is { Success: true, Value: { } draft }
            && PartOf(row, draft.PayloadJson, kind, key) is { } part)
            return new(row, new(new(kind, key, appKey, draft.Info.Number, part, "", row.TitleJson), row.Kind, row.Key, row.AppKey, row.DescriptionJson));
        return row.Kind == kind ? new(row, null) : null;
    }

    /// <summary>Every definition of a kind under its own key: the ones stored alone, the ones another definition holds, and the ones only an open draft
    /// has.</summary>
    public static async Task<IReadOnlyList<DefinitionSummary>> ListAsync(IDefinitionService definitions, string kind, string appKey = "core",
        CancellationToken ct = default)
    {
        async Task<IReadOnlyList<DefinitionSummary>> Rows(string of) => (await definitions.ListAsync(new(of, appKey, null, null, [], 1, int.MaxValue), ct)).Items;
        var rows = await Rows(kind);
        if (NestedDefinitions.HomeOf(kind, "") is not { } home) return rows;
        var found = rows.ToDictionary(r => r.Key, StringComparer.Ordinal);
        var homes = (await Rows(home.Kind)).ToDictionary(h => h.Key, StringComparer.Ordinal);
        foreach (var held in await definitions.HeldAsync(appKey, kind, ct))
            if (homes.TryGetValue(held.ContainerKey, out var row)) found.TryAdd(held.Definition.Key, new ServedDefinition(row, held).Summary);
        foreach (var row in homes.Values.Where(h => h.HasDraft))
            if (await definitions.GetDraftAsync(row.Id, ct) is { Success: true, Value: { } draft } && Parse(draft.PayloadJson) is { } root)
                foreach (var (nest, entry, _) in NestedDefinitions.In(row.Kind, root))
                    found.TryAdd(nest.Key, row with { Kind = kind, Key = nest.Key, TitleJson = entry["title"]!.ToJsonString(),
                        DescriptionJson = entry["description"]?.ToJsonString(), PublishedVersion = null });
        return found.Values.OrderBy(d => d.Key, StringComparer.Ordinal).ToList();
    }

    // a workflow or screen that only the open draft of its model or module has
    private static async Task<ServedDefinition?> InDraftOfHomeAsync(IDefinitionService definitions, string appKey, string kind, string key, CancellationToken ct)
    {
        if (NestedDefinitions.HomeOf(kind, key) is not { } home) return null;
        // the row its name leads to first; a second workflow of a model has a name of its own
        var rows = (await definitions.ListAsync(new(home.Kind, appKey, null, null, [], 1, int.MaxValue), ct)).Items.Where(r => r.HasDraft);
        foreach (var row in rows.OrderBy(r => r.Key != home.Key))
            if (await definitions.GetDraftAsync(row.Id, ct) is { Success: true, Value: { } draft } && Parse(draft.PayloadJson) is { } root
                && DefinitionSections.Locate(row.Kind, row.Key, root, kind, key) is { } own)
                return new(row, new(new(kind, key, appKey, draft.Info.Number, own.PayloadJson, "", own.TitleJson), row.Kind, row.Key, row.AppKey,
                    own.DescriptionJson));
        return null;
    }

    private static string? PartOf(DefinitionSummary row, string payloadJson, string kind, string key)
        => row.Kind == kind ? DefinitionSections.HeadOf(row.Kind, row.Key, payloadJson)
            : Parse(payloadJson) is { } root ? DefinitionSections.Locate(row.Kind, row.Key, root, kind, key)?.PayloadJson : null;

    /// <summary>The open draft of a served definition, otherwise its published version; null when the row has neither.</summary>
    public static async Task<ServedPayload?> CurrentAsync(IDefinitionService definitions, ServedDefinition served, CancellationToken ct = default)
    {
        var draft = await definitions.GetDraftAsync(served.Row.Id, ct);
        var version = draft.Success ? draft.Value : await PublishedAsync(definitions, served.Row, ct);
        if (version is null) return null;
        var row = served.Row;
        var held = NestedDefinitions.KindIn(row.Kind) is { } kind ? await definitions.HeldAsync(row.AppKey, kind, ct) : [];
        return new(version.Info, version.PayloadJson, served.DocumentIn(version.PayloadJson), draft.Success)
        {
            Published = held.Where(h => h.ContainerKind == row.Kind && h.ContainerKey == row.Key).Select(h => h.Definition.Key).ToHashSet(StringComparer.Ordinal),
        };
    }

    public static async Task<DefinitionVersionPayload?> PublishedAsync(IDefinitionService definitions, DefinitionSummary row, CancellationToken ct = default)
        => row.PublishedVersion is { } v && await definitions.GetVersionAsync(row.Id, v, ct) is { Success: true } published ? published.Value : null;

    /// <summary>Changes the definition's own document in the open draft of its row (opened from the published version when there is none) and saves
    /// it.</summary>
    public static async Task<(bool Success, string? Error)> EditAsync(IDefinitionService definitions, string reference, string actor, string? summary,
        Func<JsonObject, JsonObject?, string?> change,
        CancellationToken ct = default)
    {
        if (await FindAsync(definitions, reference, ct: ct) is not { } served) return (false, Missing(reference));
        var row = served.Row;
        var draft = await definitions.GetDraftAsync(row.Id, ct);
        if (!draft.Success)
        {
            draft = await definitions.CreateDraftAsync(row.Id, null, row.Revision, actor, ct);
            if (!draft.Success) return Answer(draft);
        }
        if (Parse(draft.Value!.PayloadJson) is not { } root) return (false, "The draft is not a JSON object.");
        var published = (await PublishedAsync(definitions, row, ct))?.PayloadJson;
        var shown = published is null ? null : Parse(served.DocumentIn(published));
        var problem = served.Held is { Definition: var part }
            ? DefinitionSections.Edit(row.Kind, row.Key, root, part.Kind, part.Key, document => change(document, shown))
            : SharedPieces.Edit(root, document => change(document, shown));
        if (problem != null) return (false, problem);
        return Answer(await definitions.SaveDraftAsync(row.Id, root.ToJsonString(), summary, draft.Value.Info.Revision, actor, ct));
    }

    public static string Missing(string? reference)
        => Plain(reference).Split(':', 3) is [_, var kind, var key] ? Say("workbench.definitionDoesNotExist", kind, key) : BadReference;

    /// <summary>An outcome of the definition service as success and the text of its first problem.</summary>
    public static (bool Success, string? Error) Answer<T>(DefinitionOutcome<T> outcome)
    {
        if (outcome.Success) return (true, null);
        var first = outcome.Errors?.FirstOrDefault();
        return (false, first is null ? outcome.Code ?? Say("workbench.notSaved") : $"{first.Pointer} {first.In(IsPersian)}".Trim());
    }

    public static JsonObject? Parse(string? payloadJson)
    {
        if (payloadJson is null) return null;
        try { return JsonNode.Parse(payloadJson) as JsonObject; }
        catch (JsonException) { return null; }
    }
}
