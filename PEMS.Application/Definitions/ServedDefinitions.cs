using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PEMS.Application.Definitions;

/// <summary>Where a reference <c>appKey:kind:key</c> is stored: the row that is read and changed, and, when a stored container holds the definition, what it
/// holds there.</summary>
/// <param name="Row">The row: the container, or the definition's own row.</param>
/// <param name="Held">The definition inside the container <paramref name="Row"/> (a member, or its head); null for a row that is read as it is.</param>
public sealed record ServedDefinition(DefinitionSummary Row, HeldDefinition? Held)
{
    /// <summary>True for a definition inside a container under another kind or key; false for a row of its own, also when that row is a container that is its
    /// own head.</summary>
    public bool IsMember => Held is { SameRow: false };

    /// <summary>The definition as the caller asked for it: the row's state (its id, versions, draft and revision) under the definition's own kind, key and
    /// title.</summary>
    public DefinitionSummary Summary => !IsMember ? Row : Row with
    {
        Kind = Held!.Definition.Kind, Key = Held.Definition.Key, AppKey = Held.Definition.AppKey, TitleJson = Held.Definition.TitleJson
            ?? Row.TitleJson, DescriptionJson = Held.DescriptionJson,
    };

    /// <summary>
    /// The definition's own document in a payload of the row: what the container holds for it (null when that payload does not hold it). A flat payload over a
    /// container is the head's alone: the other definitions are still as they are published.
    /// </summary>
    public string? DocumentIn(string payloadJson)
    {
        if (Held is null) return payloadJson;
        if (ServedDefinitions.Parse(payloadJson) is not { } root || !DefinitionSections.IsSectioned(Row.Kind, root))
            return IsMember ? Held.Definition.PayloadJson : payloadJson;
        return DefinitionSections.Locate(Row.Kind, Row.Key, root, Held.Definition.Kind, Held.Definition.Key)?.PayloadJson;
    }
}

/// <summary>The open draft of a served definition, otherwise its published version: the row's payload, and the definition's own document in it.</summary>
public sealed record ServedPayload(DefinitionVersionInfo Info, string RowPayload, string? OwnJson, bool IsDraft)
{
    /// <summary>The definition's own document as JSON; null when the payload does not hold it.</summary>
    public JsonObject? Root => ServedDefinitions.Parse(OwnJson);
}

/// <summary>
/// the one lookup by which a definition is read and changed under its own kind and key, wherever it is stored. The editor, the designers, the workbench, the
/// history, the export and the preview ask it, so what is shown and what is changed is always the same document: a definition a container holds is read from
/// the container and put back at its place there, and a container that is its own head (a model, screen or module kept under its old key) is shown and changed
/// as that old document; the other definitions it holds are opened by their own references.
/// </summary>
public static class ServedDefinitions
{
    public const string BadReference = "The reference is appKey:kind:key.";

    /// <summary>
    /// the mark at the end of a reference (<c>appKey:kind:key@stored</c>) that asks for the row as it is stored: a container with all its sections, not the old
    /// document it gives back as its head. The editor, its forms and the designer operations get the reference from each other, so the whole editor then shows
    /// and changes the sections themselves (a model's <c>import</c>, a screen's <c>replaces</c>, a module's <c>contents</c>: places no old document has). Every
    /// check of the container still runs when the draft is saved, validated and published.
    /// </summary>
    public const string StoredMark = "@stored";

    /// <summary>True when the reference asks for the row as it is stored.</summary>
    public static bool IsStored(string? reference) => reference is not null && reference.EndsWith(StoredMark, StringComparison.Ordinal);

    /// <summary>The reference without the mark.</summary>
    public static string Plain(string? reference)
    {
        var plain = reference ?? "";
        while (plain.EndsWith(StoredMark, StringComparison.Ordinal)) plain = plain[..^StoredMark.Length];
        return plain;
    }

    /// <summary>
    /// The stored place of <c>appKey:kind:key</c>, or null. With <paramref name="drafts"/> the archived old row of a member comes first while it has an open
    /// draft and its container has none (a draft made before the move, or an imported one: its publish goes into the container); without, always the container,
    /// whose version numbers the history shows.
    /// </summary>
    public static Task<ServedDefinition?> FindAsync(IDefinitionService definitions, string? reference, bool drafts = true, CancellationToken ct = default)
        => Plain(reference).Split(':', 3) is [var appKey, var kind, { Length: > 0 } key]
            ? IsStored(reference) ? StoredAsync(definitions, appKey, kind, key, ct) : FindAsync(definitions, appKey, kind, key, drafts, ct)
            : Task.FromResult<ServedDefinition?>(null);

    // the row itself, read and changed as it is stored (nothing is held: the document is the row's payload); The row that holds the definition, when it is held
    // by another
    private static async Task<ServedDefinition?> StoredAsync(IDefinitionService definitions, string appKey, string kind, string key, CancellationToken ct)
    {
        var holder = await definitions.HolderAsync(appKey, kind, key, ct) is { SameRow: false } held
            ? await definitions.FindAsync(held.ContainerAppKey, held.ContainerKind, held.ContainerKey, ct) : null;
        var row = holder ?? await definitions.FindAsync(appKey, kind, key, ct);
        // a container whose head keeps an old key is found by its own key too
        if (row is null && DefinitionSections.DefaultOrigin.FirstOrDefault(o => o.Value == kind).Key is { } container)
            row = await definitions.FindAsync(appKey, container, key, ct);
        return row is null ? null : new(row, null);
    }

    public static async Task<ServedDefinition?> FindAsync(IDefinitionService definitions, string appKey, string kind, string key, bool drafts = true,
        CancellationToken ct = default)
    {
        if (await definitions.HolderAsync(appKey, kind, key, ct) is { } held
            && await definitions.FindAsync(held.ContainerAppKey, held.ContainerKind, held.ContainerKey, ct) is { } container)
        {
            if (drafts && !held.SameRow && !container.HasDraft && await definitions.FindAsync(appKey, kind, key, ct) is { HasDraft: true } archived)
                return new(archived, null);
            return new(container, held);
        }
        return await definitions.FindAsync(appKey, kind, key, ct) is { } own ? new(own, null) : null;
    }

    /// <summary>The open draft of a served definition, otherwise its published version; null when the row has neither.</summary>
    public static async Task<ServedPayload?> CurrentAsync(IDefinitionService definitions, ServedDefinition served, CancellationToken ct = default)
    {
        var draft = await definitions.GetDraftAsync(served.Row.Id, ct);
        var version = draft.Success ? draft.Value : await PublishedAsync(definitions, served.Row, ct);
        return version is null ? null : new(version.Info, version.PayloadJson, served.DocumentIn(version.PayloadJson), draft.Success);
    }

    /// <summary>The published version of a row, or null.</summary>
    public static async Task<DefinitionVersionPayload?> PublishedAsync(IDefinitionService definitions, DefinitionSummary row, CancellationToken ct = default)
        => row.PublishedVersion is { } v && await definitions.GetVersionAsync(row.Id, v, ct) is { Success: true } published ? published.Value : null;

    /// <summary>
    /// Changes the definition's own document in the open draft of its row (opened from the published version when there is none) and saves it.
    /// <paramref name="change"/> gets the document and the published one (null when there is none) and answers the first problem or null; every other
    /// definition of a container stays as it is.
    /// </summary>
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
        // the sections are changed in a draft that has them; a flat draft over a container is its head's old document alone
        if (IsStored(reference) && DefinitionSections.IsContainerKind(row.Kind) && !DefinitionSections.IsSectioned(row.Kind, root)
            && Parse(published) is { } stored && DefinitionSections.IsSectioned(row.Kind, stored))
            return (false, $"The draft of the {row.Kind} {row.Key} is its old document alone: publish or discard it, then change the sections.");
        string? problem;
        if (served.IsMember && !DefinitionSections.IsSectioned(row.Kind, root))
        {
            // a flat draft over a container is its head's: it goes into the head first, so the member has its place
            if (Parse(published) is not { } container || DefinitionSections.Head(row.Kind, row.Key, container) is not { } head)
                return (false, $"The {row.Kind} {row.Key} has no place for this definition in its draft.");
            if (DefinitionSections.Replace(row.Kind, container, head, root) is { } misplaced) return (false, misplaced);
            root = container;
        }
        var shown = published is null ? null : Parse(served.DocumentIn(published));
        if (served.Held is { } held && DefinitionSections.IsSectioned(row.Kind, root))
            problem = DefinitionSections.Edit(row.Kind, row.Key, root, held.Definition.Kind, held.Definition.Key, document => change(document, shown));
        else problem = change(root, shown);
        if (problem != null) return (false, problem);
        return Answer(await definitions.SaveDraftAsync(row.Id, root.ToJsonString(), summary, draft.Value.Info.Revision, actor, ct));
    }

    /// <summary>The refusal of a reference that names nothing.</summary>
    public static string Missing(string? reference)
        => Plain(reference).Split(':', 3) is [_, var kind, var key] ? $"The definition {kind}/{key} does not exist." : BadReference;

    /// <summary>An outcome of the definition service as success and the text of its first problem.</summary>
    public static (bool Success, string? Error) Answer<T>(DefinitionOutcome<T> outcome)
    {
        if (outcome.Success) return (true, null);
        var first = outcome.Errors?.FirstOrDefault();
        return (false, first is null ? outcome.Code ?? "The definition could not be saved." : $"{first.Pointer} {TextOf(first)}".Trim());
    }

    /// <summary>What a check found, in the language of the person who is signed in when it has a Persian text.</summary>
    public static string TextOf(DefinitionFieldError error)
        => error.MessageFa is { } persian && CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa" ? persian : error.Message;

    /// <summary>The payload as an object; null when it is not one.</summary>
    public static JsonObject? Parse(string? payloadJson)
    {
        if (payloadJson is null) return null;
        try { return JsonNode.Parse(payloadJson) as JsonObject; }
        catch (JsonException) { return null; }
    }
}
