using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using static PEMS.Persistence.Services.KindDesigner;

namespace PEMS.Persistence.Services;

/// <summary>SCRUM-1419: see <see cref="IDefinitionStudio"/>. Every change is one save of the open draft (<see cref="ServedDefinitions.EditAsync"/>); the
/// kinds check it again when it is published.</summary>
public sealed partial class DefinitionStudio(IDefinitionService definitions, IFieldTypeChanges changes, DraftSteps? steps = null) : IDefinitionStudio
{
    private const string Gone = "It is no longer in the draft: read the page again.";

    public Task<(bool Success, string? Error)> MoveToAsync(string rowId, int to, string actor)
    {
        if (Row(rowId) is not { } row) return Task.FromResult((false, (string?)Gone));
        return ServedDefinitions.EditAsync(definitions, row.Reference, actor, "Designer: order of " + row.Pointer, (root, _) =>
        {
            if (JsonPointer.Resolve(root, row.Pointer) is not JsonArray list || row.Index >= list.Count) return Gone;
            var item = list[row.Index];
            list.RemoveAt(row.Index);
            list.Insert(Math.Clamp(to, 0, list.Count), item);
            return null;
        });
    }

    public Task<(bool Success, string? Error)> RemoveItemAsync(string reference, string list, string slug, string actor)
        => ServedDefinitions.EditAsync(definitions, reference, actor, $"Designer: remove {slug}", (root, published) =>
        {
            if (ListOf(root, list, null).Items is not { } items || BySlug(items, slug) is not { } item) return Gone;
            if (published is not null && Slug.SlugsIn(ListOf(published, list, null).Items).Contains(slug, StringComparer.Ordinal))
            {
                if (Bool(item["retired"])) item.Remove("retired"); else item["retired"] = true;
                return null;
            }
            items.Remove(item);
            if (list == "statuses") Forget(root["transitions"] as JsonArray ?? [], slug);
            return null;
        });

    /// <summary>Steps no longer leave or reach a status that is gone; one that has no other end goes with it.</summary>
    private static void Forget(JsonArray steps, string status)
    {
        foreach (var step in steps.OfType<JsonObject>().ToList())
        {
            var from = step["from"] as JsonArray ?? [];
            foreach (var left in from.Where(f => Str(f) == status).ToList()) from.Remove(left);
            if (from.Count == 0 || Str(step["to"]) == status) steps.Remove(step);
        }
    }

    public async Task<(bool Success, string? Error)> SaveNextStatusAsync(string reference, string after, string titleEn, string titleFa, string? final,
        string? tone, string stepEn, string stepFa,
        string? roles, string actor)
    {
        if (new[] { titleEn, titleFa, stepEn, stepFa }.Any(t => Clean(t) is null))
            return (false, "The status and the step have their names in English and in Persian.");
        return await ServedDefinitions.EditAsync(definitions, reference, actor, "Designer: status after " + after, (root, _) =>
        {
            if (root["statuses"] is not JsonArray statuses || BySlug(statuses, after) is not { } before) return Gone;
            if (root["transitions"] is not JsonArray transitions) root["transitions"] = transitions = [];
            string? reached = null;
            var wrong = SaveNamed(statuses, SlugKinds.Status, "the statuses of the workflow", null, null, titleEn, titleFa, status =>
            {
                if (IsOn(final)) status["final"] = true;
                if (Clean(tone) is { } colour) SetTone(status, colour);
                reached = Str(status["slug"]);
                return null;
            });
            if (wrong is not null) return wrong;
            before.Remove("final");   // something follows it now
            return SaveNamed(transitions, SlugKinds.Transition, "the transitions of the workflow", null, null, stepEn, stepFa, step =>
            {
                step["from"] = new JsonArray(JsonValue.Create(after));
                step["to"] = reached;
                return SetRoles(step, "roles", roles);
            });
        });
    }

    public async Task<(bool Success, string? Error)> UndoDraftAsync(string reference, string actor)
    {
        if (await ServedDefinitions.FindAsync(definitions, reference) is not { } served) return (false, ServedDefinitions.Missing(reference));
        if (await definitions.GetDraftAsync(served.Row.Id) is not { Success: true, Value: { } draft }) return (false, "There is no draft: nothing to undo.");
        if (steps?.Back(served.Row, draft.Info.Number, draft.PayloadJson) is not { } before)
            return (false, "There is no earlier step of this draft to go back to.");
        return Answer(await definitions.SaveDraftAsync(served.Row.Id, before, "Designer: undo", draft.Info.Revision, actor));
    }

    public async Task<List<PublishSummary>> PublishSummaryAsync(string reference, string? culture = null)
    {
        if (await ServedDefinitions.FindAsync(definitions, reference) is not { } served) return [];
        var (module, model) = Address(served.Row.Key);
        var changes = await ChangesAsync(definitions, served, culture);
        return [new(reference, module, model, changes.Count, string.Join("\n", changes.Select(c => c.Text)))];
    }

    /// <summary>What the open draft of a definition changes, over its whole stored row; nothing when it has no draft.</summary>
    public static async Task<IReadOnlyList<DefinitionChange>> ChangesAsync(IDefinitionService definitions, ServedDefinition served, string? culture,
        CancellationToken ct = default)
    {
        if (await definitions.GetDraftAsync(served.Row.Id, ct) is not { Success: true, Value: { } draft }
            || ServedDefinitions.Parse(draft.PayloadJson) is not { } current) return [];
        return DefinitionChanges.Of(ServedDefinitions.Parse((await ServedDefinitions.PublishedAsync(definitions, served.Row, ct))?.PayloadJson), current,
            culture);
    }

    /// <summary>The module and the rest of a key <c>module.name</c>.</summary>
    private static (string Module, string Name) Address(string key) => key.Split('.', 2) is [var module, var name] ? (module, name) : (key, "");

    private static JsonObject? BySlug(JsonArray items, string slug) => items.OfType<JsonObject>().FirstOrDefault(o => Str(o["slug"]) == slug);

    private static (string Reference, string Pointer, int Index)? Row(string? rowId)
        => (rowId ?? "").Split('|') is [var reference, var pointer, var at] && pointer.StartsWith('/')
            && int.TryParse(at, NumberStyles.None, CultureInfo.InvariantCulture, out var index)
            ? (reference, pointer, index) : null;
}
