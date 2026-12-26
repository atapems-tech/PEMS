using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Services;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1419, <c>definition-cards</c>: the items of a list of a definition as cards (<c>bindings.fill</c> into <c>items</c>): the fields of a model, the effects of a step, the rules of a model. Filters:
/// <c>ref</c> and <c>list</c> (with <c>item</c>, its owner) or <c>pointer</c>. Parameters: <c>url</c> (template with <c>{slug}</c>, <c>{item}</c>, <c>{pointer}</c>), <c>types</c> (the type of an item to its
/// <c>icon</c> and <c>title</c>), <c>icon</c> (of the others) and <c>buttons</c> (card buttons, their values templates too). The key of a card is the row id the designer operations take.
/// </summary>
public sealed class DefinitionCardsProvider(IServiceScopeFactory scopes) : StudioProvider(scopes)
{
    public override string Key => "definition-cards";

    protected override async Task<IReadOnlyList<JsonObject>> RowsAsync(IServiceProvider services, StudioView view, GridDataRequest request, CancellationToken ct)
    {
        var (list, item, pointer) = (WorkbenchRows.FilterValue(request, "list"), WorkbenchRows.FilterValue(request, "item"), WorkbenchRows.FilterValue(request, "pointer"));
        if (pointer.Length == 0) pointer = KindDesigner.ListOf(view.Current, list, item).Pointer;
        if (pointer.Length == 0 || JsonPointer.Resolve(view.Current, pointer) is not JsonArray items) return [];
        var words = new EffectWords(list == "effects" ? await ModelAsync(services, view, ct) : null, view.Culture);
        var cards = items.Select((node, at) => (Item: node as JsonObject, At: at)).Where(x => x.Item is not null).ToList();
        IReadOnlyList<PublishedDefinition> models = [];
        if (cards.Any(x => x.Item!["target"] is not null) && services.GetService<IDefinitionStore>() is { } store) models = await store.ListPublishedAsync(SlugKinds.Model, "core", ct);
        return cards.Select(x => Card(view, x.Item!, list, item, $"{pointer}/{x.At}", words, request, models)).ToList();
    }

    /// <summary>The model of a flow: it has the same key.</summary>
    private static async Task<JsonObject?> ModelAsync(IServiceProvider services, StudioView view, CancellationToken ct)
        => (await DefinitionEditorPayload.LoadAsync(services.GetRequiredService<IDefinitionService>(), KindDesigner.ModelOf(view.Reference), ct)).Payload?.Root;

    private static JsonObject Card(StudioView view, JsonObject item, string list, string owner, string pointer, EffectWords words, GridDataRequest request,
        IReadOnlyList<PublishedDefinition> models)
    {
        var slug = KindChecks.Str(item["slug"]) ?? KindChecks.Str(item["name"]) ?? "";
        var type = KindChecks.Str(item["type"]) is { } named ? Json(request, "types")?[named] as JsonObject : null;
        (string, string)[] values = [("slug", slug), ("item", owner), ("pointer", pointer)];
        var card = new JsonObject
        {
            ["key"] = $"{view.Reference}|{JsonPointer.Parent(pointer)}|{JsonPointer.Segments(pointer)[^1]}",
            ["title"] = list == "effects" ? words.Of(item) : view.TextOf(item["title"]) ?? view.TextOf(item["message"]) ?? slug,
            ["subtitle"] = Subtitle(view, item, type, models), ["icon"] = KindChecks.Str(type?["icon"]) ?? request.Parameters.GetValueOrDefault("icon"),
            ["url"] = view.Address(request.Parameters.GetValueOrDefault("url"), values), ["marks"] = Marks(view, item, list, slug), ["muted"] = DefinitionChecks.On(item["retired"]),
            ["problem"] = view.ProblemAt(pointer), ["buttons"] = Buttons(view, Json(request, "buttons"), values),
        };
        return card;
    }

    /// <summary>The type in words with what belongs to it, or the condition of a rule.</summary>
    private static string? Subtitle(StudioView view, JsonObject item, JsonObject? type, IReadOnlyList<PublishedDefinition> models)
    {
        var target = KindChecks.Str(item["target"]);
        var pointsTo = target is null ? null : view.TextOf(ModelTargets.Title(target, models));
        string?[] parts = [view.TextOf(type?["title"]) ?? KindChecks.Str(item["type"]), pointsTo, item["maxLength"]?.ToString(), KindChecks.Str(item["when"])];
        return parts.Any(p => p is not null) ? string.Join(" · ", parts.OfType<string>()) : null;
    }

    private static JsonArray Marks(StudioView view, JsonObject item, string list, string slug)
    {
        var marks = new JsonArray();
        if (DefinitionChecks.On(item["required"])) marks.Add(StudioView.Mark(view.Say("Must be filled", "الزامی"), "primary"));
        if (item["formula"] is not null) marks.Add(StudioView.Mark(view.Say("Worked out", "محاسبه‌ای"), "neutral"));
        if (DefinitionChecks.On(item["retired"])) marks.Add(StudioView.Mark(view.Say("No longer used", "دیگر به کار نمی‌رود"), "neutral"));
        if (view.ChangeMark(list, slug) is { } changed) marks.Add(changed);
        return marks;
    }

    /// <summary>The buttons of the source with their values filled for this card; an older definition has none.</summary>
    internal static JsonArray Buttons(StudioView view, JsonNode? written, params (string, string)[] values)
    {
        var buttons = view.Older || written is not JsonArray named ? [] : (JsonArray)named.DeepClone();
        foreach (var filled in buttons.OfType<JsonObject>().Select(b => b["values"]).OfType<JsonObject>())
            foreach (var (name, value) in filled.ToList())
                if (KindChecks.Str(value) is { } template) filled[name] = view.Fill(template, text => text, values);
        return buttons;
    }
}
