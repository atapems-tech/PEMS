using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Services;

namespace PEMS.Web.Definitions;

/// <summary><c>definition-cards</c>: the items of a list of a definition as cards (<c>bindings.fill</c> into <c>items</c>): the fields of a model, the effects
/// of a step, the statuses of a workflow, the rules of a model, the places of a menu. An object in place of a list is one card.</summary>
public sealed class DefinitionCardsProvider(IServiceScopeFactory scopes) : StudioProvider(scopes, "definition-cards")
{
    protected override bool ReadsFlow(GridDataRequest request) => WorkbenchRows.FilterValue(request, "list") is "statuses" or "transitions" or "effects";

    protected override async Task<IReadOnlyList<JsonObject>> RowsAsync(IServiceProvider services, StudioView view, GridDataRequest request,
        CancellationToken ct)
    {
        var (list, item, pointer) = (WorkbenchRows.FilterValue(request, "list"), WorkbenchRows.FilterValue(request, "item"),
            WorkbenchRows.FilterValue(request, "pointer"));
        if (pointer.Length == 0) pointer = DefinitionDesigner.ListOf(view.Current, list, item).Pointer;
        var found = pointer.Length == 0 ? null : JsonPointer.Resolve(view.Current, pointer);
        var single = found is JsonObject;   // it is the part itself, no item that can be taken out
        var cards = found is JsonObject one ? [(Item: one, Pointer: pointer)]
            : (found as JsonArray ?? []).Select((node, at) => (Item: (node as JsonObject)!, Pointer: $"{pointer}/{at}")).Where(x => x.Item is not null).ToList();
        if (cards.Count == 0) return [];
        var words = new EffectWords(list == "effects" ? await ModelAsync(services, view, ct) : null, view.Culture);
        IReadOnlyList<PublishedDefinition> models = [];
        if (cards.Any(x => x.Item["target"] is not null) && services.GetService<IDefinitionStore>() is { } store)
            models = await store.ListPublishedAsync(SlugKinds.Model, "core", ct);
        return cards.Select(x => Card(view, x.Item, list, item, x.Pointer, words, request, models, single)).ToList();
    }

    private static async Task<JsonObject?> ModelAsync(IServiceProvider services, StudioView view, CancellationToken ct)
        => (await DefinitionEditorPayload.LoadAsync(services.GetRequiredService<IDefinitionService>(), await FlowsOfModel.ModelOfAsync(
            services.GetRequiredService<IDefinitionService>(), view.Reference, ct), ct)).Payload?.Root;

    private static JsonObject Card(StudioView view, JsonObject item, string list, string owner, string pointer, EffectWords words, GridDataRequest request,
        IReadOnlyList<PublishedDefinition> models, bool single)
    {
        var slug = Str(item["slug"]) ?? Str(item["name"]) ?? "";
        var type = Str(item["type"]) is { } named ? Json(request, "types")?[named] as JsonObject : null;
        (string, string)[] values = [("slug", slug), ("item", owner), ("pointer", pointer), ("inModule", WorkbenchRows.FilterValue(request, "module")),
            ("inModel", WorkbenchRows.FilterValue(request, "model"))];
        var card = new JsonObject
        {
            ["key"] = $"{view.Reference}|{JsonPointer.Parent(pointer)}|{JsonPointer.Segments(pointer)[^1]}",
            ["title"] = list == "effects" ? words.Of(item) : view.TextOf(item["title"]) ?? view.TextOf(item["message"])
                ?? (slug.Length > 0 ? slug : Str(item["key"]) ?? Str(item["page"]) ?? Str(item["in"]) ?? ""),
            ["subtitle"] = Subtitle(view, item, type, models), ["icon"] = Str(type?["icon"]) ?? request.Parameters.GetValueOrDefault("icon"),
            ["url"] = view.Address(request.Parameters.GetValueOrDefault("url"), values), ["marks"] = Marks(view, item, list, slug),
                ["muted"] = On(item["retired"]),
            ["problem"] = view.ProblemAt(pointer), ["buttons"] = Buttons(view, single ? null : Json(request, "buttons"), values),
        };
        return card;
    }

    private static string? Subtitle(StudioView view, JsonObject item, JsonObject? type, IReadOnlyList<PublishedDefinition> models)
    {
        var target = Str(item["target"]);
        var pointsTo = target is null ? null : view.TextOf(ModelTargets.Title(target, models));
        string?[] parts = [Str(item["in"]), view.TextOf(type?["title"]) ?? Str(item["type"]), pointsTo, item["maxLength"]?.ToString(), Str(item["when"]),
            item["fields"] is JsonArray fields ? view.Join(fields.Select(f => FieldTitle(view, Str(f)))) : null];
        return parts.Any(p => p is not null) ? string.Join(" · ", parts.OfType<string>()) : null;
    }

    private static string FieldTitle(StudioView view, string? slug) => (view.Current["fields"] as JsonArray)?.OfType<JsonObject>()
        .FirstOrDefault(f => Str(f["slug"]) == slug) is { } field && view.TextOf(field["title"]) is { } title ? title : slug ?? "";

    private static JsonArray Marks(StudioView view, JsonObject item, string list, string slug)
    {
        var marks = new JsonArray();
        if (On(item["required"])) marks.Add(StudioView.Mark(view.Say(EngineText("definition.mustFilled")), "primary"));
        if (item["formula"] is not null) marks.Add(StudioView.Mark(view.Say(EngineText("definition.workedOut")), "neutral"));
        if (On(item["initial"])) marks.Add(StudioView.Mark(view.Say(EngineText("flow.recordsStartHere")), "primary"));
        if (On(item["final"])) marks.Add(StudioView.Mark(view.Say(EngineText("flow.end")), "neutral"));
        if (On(item["retired"])) marks.Add(StudioView.Mark(view.Say(EngineText("definition.noLongerUsed")), "neutral"));
        if (view.ChangeMark(list, slug) is { } changed) marks.Add(changed);
        return marks;
    }

    /// <summary>The buttons of the source with their values filled for this card; an older definition has none.</summary>
    internal static JsonArray Buttons(StudioView view, JsonNode? written, params (string, string)[] values)
    {
        var buttons = view.Older || written is not JsonArray named ? [] : (JsonArray)named.DeepClone();
        foreach (var filled in buttons.OfType<JsonObject>().Select(b => b["values"]).OfType<JsonObject>())
            foreach (var (name, value) in filled.ToList())
                if (Str(value) is { } template) filled[name] = view.Fill(template, text => text, values);
        return buttons;
    }
}
