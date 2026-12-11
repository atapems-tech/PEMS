using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Persistence.Services;

/// <summary>
/// SCRUM-1259 (design §3.1a): the fields a screen names are fields of its model (key <c>m.x.s</c>, the model <c>m.x</c>), each lookup followed to its target; see
/// <see cref="ScreenFields.UnknownAsync"/>. A model is read as it will be published: its open draft, else its published version. A module screen (<c>m.s</c>) has no model and is not checked here.
/// </summary>
public sealed class ScreenFieldsCheck(IDefinitionService definitions) : IDefinitionKeyedCheck
{
    public string Kind => SlugKinds.Screen;

    public async Task<IReadOnlyList<DefinitionFieldError>> CheckAsync(string appKey, string key, string payloadJson, CancellationToken ct = default)
    {
        if (!Slug.TryParseKey(SlugKinds.Screen, key, out var module, out var model, out _) || model is null) return [];
        JsonObject? screen;
        try { screen = JsonNode.Parse(payloadJson) as JsonObject; } catch (JsonException) { return []; }
        if (screen is null) return [];
        var app = string.IsNullOrWhiteSpace(appKey) ? "core" : appKey.Trim();
        return await ScreenFields.UnknownAsync(screen, Slug.Address(module, model), k => ModelAsync(app, k, ct));
    }

    private async Task<JsonObject?> ModelAsync(string appKey, string key, CancellationToken ct)
    {
        var found = (await definitions.ListAsync(new DefinitionListQuery(SlugKinds.Model, appKey, key, null, [], 1, 50), ct)).Items
            .FirstOrDefault(d => d.Kind == SlugKinds.Model && d.Key == key && d.AppKey == appKey);
        if (found is null) return null;
        string? payload = null;
        if (found.HasDraft && await definitions.GetDraftAsync(found.Id, ct) is { Success: true } draft) payload = draft.Value!.PayloadJson;
        if (payload is null && found.PublishedVersion is { } v && await definitions.GetVersionAsync(found.Id, v, ct) is { Success: true } published) payload = published.Value!.PayloadJson;
        if (payload is null) return null;
        try { return JsonNode.Parse(payload) as JsonObject; } catch (JsonException) { return null; }
    }
}
