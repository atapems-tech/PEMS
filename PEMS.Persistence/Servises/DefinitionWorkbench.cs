using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Common;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Definitions;
using PEMS.UI.Abstractions;

namespace PEMS.Persistence.Services;

/// <summary>The definition workbench: resolves a definition by app, kind and key, takes the latest revisions and runs the definition service;
/// see <see cref="IDefinitionWorkbench"/>.</summary>
/// <remarks>
/// The keyed checks of the kind (<see cref="IDefinitionKeyedCheck"/>, the fields of a screen against its model) run inside
/// <c>IDefinitionService.ValidateAsync</c> and <c>PublishAsync</c>, so validate and publish here refuse what the REST API and the change sets refuse.
/// With <paramref name="sets"/>, a module, model, screen or workflow is published through the change set that holds its draft
/// (<see cref="IDefinitionSetPublisher"/>), never on its own. A reference is found by <see cref="ServedDefinitions"/>, the lookup the editor and
/// the designers use, so a form or a page is worked on by its own key. One created on its own starts as a screen that holds it.
/// </remarks>
public sealed class DefinitionWorkbench(IDefinitionService definitions, IDefinitionImpact impact,
    Microsoft.Extensions.Configuration.IConfiguration? configuration = null,
    IDefinitionSetPublisher? sets = null) : IDefinitionWorkbench
{
    public async Task<(bool Success, string? Error)> CreateAsync(string kind, string key, string? appKey, string titleEn, string titleFa, string payloadJson,
        string? changeSummary, string actor)
    {
        var title = JsonSerializer.Serialize(new Dictionary<string, string> { ["en"] = titleEn?.Trim() ?? "", ["fa"] = titleFa?.Trim() ?? "" });
        var screen = ServedDefinitions.Parse(payloadJson) is { } part ? DefinitionSections.ScreenOf(kind, key, part) : null;
        var outcome = await definitions.CreateAsync(new CreateDefinition(screen is null ? kind : DefinitionSections.Screen,
            key, string.IsNullOrWhiteSpace(appKey) ? "core" : appKey.Trim(), title, null, screen?.ToJsonString() ?? payloadJson, changeSummary), actor);
        return ServedDefinitions.Answer(outcome);
    }

    public async Task<OperationAnswer> SaveDraftAsync(string kind, string key, string? appKey, string payloadJson, string? changeSummary, string actor)
    {
        var reference = $"{(string.IsNullOrWhiteSpace(appKey) ? "core" : appKey.Trim())}:{kind}:{key}";
        if (await ServedDefinitions.FindAsync(definitions, reference) is null) return (false, NotFound(kind, ServedDefinitions.Plain(key)));
        JsonObject? document;
        try { document = JsonNode.Parse(payloadJson ?? "") as JsonObject; }
        catch (JsonException ex) { return (false, "/payload " + ex.Message); }
        if (document is null) return (false, "/payload The payload must be a JSON object.");
        return await ServedDefinitions.EditAsync(definitions, reference, actor, changeSummary, (current, _) =>
        {
            current.Clear();
            foreach (var (name, value) in document) current[name] = value?.DeepClone();
            return null;
        });
    }

    public async Task<OperationAnswer> ValidateAsync(string reference, string actor)
    {
        if (await ServedDefinitions.FindAsync(definitions, reference) is not { } served) return (false, ServedDefinitions.Missing(reference));
        var draft = await definitions.GetDraftAsync(served.Row.Id);
        if (!draft.Success) return (false, Say("workbench.noDraftToCheck"));
        var validated = await definitions.ValidateAsync(served.Row.Id, draft.Value!.Info.Revision, actor);
        return validated.Success ? await DoneAsync("workbench.valid", served.Row, draft.Value.PayloadJson) : Answer(validated);
    }

    public async Task<OperationAnswer> PublishAsync(string reference, string actor)
    {
        if (await ServedDefinitions.FindAsync(definitions, reference) is not { } served) return (false, ServedDefinitions.Missing(reference));
        var id = served.Row.Id;
        var draft = await definitions.GetDraftAsync(id);
        if (!draft.Success) return (false, Say("impact.noDraft"));
        // A protected definition is published by a second person, as in the REST API; also one that a container holds
        if (await TwoPersonPublish.WaitsForAsync(definitions, configuration?["Definitions:ProtectedDefinitions"], id, actor) is not null)
            return (false, TwoPersonPublish.Message);
        // A draft whose references are missing or unpublished, or that would drop stored data, is stopped with the report; changes that only warn go on
        var report = await impact.PrecheckPublishAsync(id);
        if (report.Blocked) return Refused(report);
        // publishing a draft that was not validated validates it first: one step for the designer, the same checks as the REST API
        var validated = await definitions.ValidateAsync(id, draft.Value!.Info.Revision, actor);
        if (!validated.Success) return Answer(validated);
        // who publishes one part is told what else goes along in its container
        var alone = served.Held?.Definition is { } part && (part.Kind, part.Key) != (served.Row.Kind, served.Row.Key);
        var done = alone ? await DoneAsync("workbench.partPublished", served.Row, draft.Value.PayloadJson)
            : Told(true, "workbench.published", TitleOf(served.Row));
        // The four kinds are published through their change set (one transaction with the schema and the ledger, undone as a set)
        if (sets is not null && await sets.PublishDefinitionAsync(id, actor) is { } viaSet) return viaSet.Ok ? done : new(false, viaSet.En, viaSet.Fa);
        var published = await definitions.PublishAsync(id, validated.Value!.Info.Revision, actor);
        return published.Success ? done : Answer(published);
    }

    public async Task<OperationAnswer> RollbackAsync(string reference, int toVersion, string actor)
    {
        if (await ServedDefinitions.FindAsync(definitions, reference, drafts: false) is not { } served) return (false, ServedDefinitions.Missing(reference));
        if (served.IsMember)
        {
            if (served.Row.HasDraft) return ContainerDraft(served.Row);
            var held = await impact.PrecheckHeldRollbackAsync(served.Held!, toVersion);
            return held.Blocked ? Refused(held) : Answer(await definitions.RollbackHeldAsync(served.Held!, toVersion, served.Row.Revision, actor));
        }
        // A retired version is published again only if it passes the same check against today's definitions and data shape
        var report = await impact.PrecheckRollbackAsync(served.Row.Id, toVersion);
        if (report.Blocked) return Refused(report);
        return Answer(await definitions.RollbackAsync(served.Row.Id, toVersion, served.Row.Revision, actor));
    }

    public async Task<OperationAnswer> DiscardDraftAsync(string reference, string actor)
    {
        if (await ServedDefinitions.FindAsync(definitions, reference) is not { } served) return (false, ServedDefinitions.Missing(reference));
        var (row, held) = (served.Row, served.Held);
        var draft = await definitions.GetDraftAsync(row.Id);
        if (!draft.Success) return (false, Say("workbench.noDraftToDiscard"));
        var revision = draft.Value!.Info.Revision;
        // Only this definition goes back to what is published; the container's draft stays while it changes anything else
        if (served.IsMember && await ServedDefinitions.PublishedAsync(definitions, row) is { } published)
        {
            var changed = DefinitionMembers.Changed(row.Kind, row.Key, published.PayloadJson, draft.Value.PayloadJson);
            var (kind, key) = (held!.Definition.Kind, held.Definition.Key);
            if (changed.Any(c => (c.Kind, c.Key) != (kind, key)))
            {
                if (changed.All(c => (c.Kind, c.Key) != (kind, key))) return Told(false, "workbench.nothingToDiscard", row.Kind, row.Key, kind, key);
                if (DefinitionMembers.WithMember(row.Kind, row.Key, draft.Value.PayloadJson, published.PayloadJson, kind, key) is { } rest)
                    return Answer(await definitions.SaveDraftAsync(row.Id, rest, $"Discarded the change of {kind} {key}", revision, actor));
            }
        }
        return Answer(await definitions.DiscardDraftAsync(row.Id, revision, actor));
    }

    public async Task<List<DefinitionDraftRow>> DraftAsync(string reference)
    {
        if (await ServedDefinitions.FindAsync(definitions, reference) is not { } served) return [];
        if (await ServedDefinitions.CurrentAsync(definitions, served) is not { OwnJson: { } document } version) return [];
        var summary = served.Summary;
        var key = summary.Key + (ServedDefinitions.IsStored(reference) ? ServedDefinitions.StoredMark : "");   // saved the way it was opened
        return [new DefinitionDraftRow($"{summary.AppKey}:{summary.Kind}:{key}", summary.Kind, key, summary.AppKey, Indented(document),
            version.IsDraft, version.Info.ChangeSummary, version.Root is { } root ? ReadOnlyPlaces.Of(served, version).Told(root, "/") : "")];
    }

    public async Task<OperationAnswer> ResetToShippedAsync(string reference, string actor)
    {
        if (await ServedDefinitions.FindAsync(definitions, reference, drafts: false) is not { } served) return (false, ServedDefinitions.Missing(reference));
        if (served.IsMember)
            return served.Row.HasDraft ? ContainerDraft(served.Row)
                : Answer(await definitions.RollbackHeldAsync(served.Held!, null, served.Row.Revision, actor));
        return await ResetRowAsync(served.Row, actor);
    }

    // the whole row is the product's again: its open draft goes too, or it would bring the own changes back
    private async Task<OperationAnswer> ResetRowAsync(DefinitionSummary row, string actor)
    {
        if (await definitions.GetUpstreamAsync(row.Id) is not { Success: true, Value: { } upstream }) return Told(false, "workbench.noProductVersion");
        if (!upstream.Customized && !row.HasDraft) return Told(false, "workbench.alreadyShipped");
        if (upstream.Customized && await definitions.ResetToShippedAsync(row.Id, row.Revision, actor) is { Success: false } refused) return Answer(refused);
        return await definitions.GetDraftAsync(row.Id) is { Success: true, Value: { } draft }
            ? Answer(await definitions.DiscardDraftAsync(row.Id, draft.Info.Revision, actor)) : new(true);
    }

    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The payload with indentation for reading and editing (Persian text stays readable); a text that is not JSON is answered as it is.</summary>
    private static string Indented(string payloadJson)
    {
        try { return JsonNode.Parse(payloadJson)?.ToJsonString(IndentedJson) ?? payloadJson; }
        catch (JsonException) { return payloadJson; }
    }

    private const int Named = 5;

    /// <summary>A success that names what the draft changes: it may hold changes of other parts than the one it was asked for.</summary>
    private async Task<OperationAnswer> DoneAsync(string text, DefinitionSummary row, string draftJson)
    {
        var changed = DefinitionMembers.Changed(row.Kind, row.Key, (await ServedDefinitions.PublishedAsync(definitions, row))?.PayloadJson, draftJson)
            .Select(c => c.Kind + " " + c.Key).ToList();
        if (changed.Count == 0) return new(true);
        return Told(true, text, row.Kind, row.Key, string.Join(", ", changed.Take(Named)) + (changed.Count > Named ? $" (+{changed.Count - Named})" : ""));
    }

    private static object TitleOf(DefinitionSummary row)
        => row.TitleJson is { } title && JsonSerializer.Deserialize<TranslatableText>(title, PemsJson.Options) is { } text ? text : row.Key;

    private static OperationAnswer ContainerDraft(DefinitionSummary row) => Told(false, "workbench.containerDraft", row.Kind, row.Key);

    private static OperationAnswer Told(bool success, string text, params object?[] args)
    {
        var message = DefaultTexts.Format(text, args);
        return new(success, DefaultTexts.In(message, "en"), DefaultTexts.In(message, "fa"));
    }

    private static OperationAnswer Refused(ImpactReport report) => new(false, report.Text(), report.TextFa());

    private static string NotFound(string kind, string key) => Say("workbench.definitionDoesNotExist", kind, key);

    private static OperationAnswer Answer<T>(DefinitionOutcome<T> outcome)
    {
        var (success, error) = ServedDefinitions.Answer(outcome);
        return new(success, error, success || outcome.Errors?.FirstOrDefault() is not { } first ? null : $"{first.Pointer} {first.In(persian: true)}".Trim());
    }
}
