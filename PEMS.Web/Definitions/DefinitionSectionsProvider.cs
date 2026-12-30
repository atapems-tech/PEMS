using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Services;
using PEMS.UI.Manifest;

namespace PEMS.Web.Definitions;

/// <summary><c>definition-sections</c>: everything a definition can say, as the inputs of ONE card list (<c>bindings.fill</c>), from the catalog.
/// <c>f.show</c> is <c>tab</c> (the sections of the tab <c>f.tab</c>), <c>held</c> (what stands at the place <c>f.at</c>), <c>more</c> (what can be added
/// there) or <c>way</c> (the way back up from it).</summary>
public sealed class DefinitionSectionsProvider(IServiceScopeFactory scopes, ComponentManifestCatalog? catalog = null)
    : StudioProvider(scopes, "definition-sections")
{
    private const string Payload = "payload";
    private const int Told = 5, Many = 8;   // the values a card tells, and the cards that stand open

    protected override async Task<IReadOnlyList<JsonObject>> RowsAsync(IServiceProvider services, StudioView view, GridDataRequest request,
        CancellationToken ct)
    {
        if (await PartSchemaReader.OpenAsync(services, catalog, view.Reference, view.Culture, ct, examples: false) is not { } reader) return [];
        var (at, show) = (WorkbenchRows.FilterValue(request, "at"), WorkbenchRows.FilterValue(request, "show"));
        var cards = new Cards(view, request);
        if (show == "way") return [Row(cards.Way(at))];
        if (show is not ("held" or "more")) return [Row(cards.OfTab(WorkbenchRows.FilterValue(request, "tab"), reader.At("/")))];

        var part = reader.At(at);
        var found = show == "held" ? cards.Held(at, part) : cards.More(at, part);
        if (part.Node is JsonObject held && held[Payload] is JsonObject)   // a workflow or a screen opens with what it holds
        {
            var inner = JsonPointer.Append(at, Payload);
            found = [.. found, .. show == "held" ? cards.Held(inner, reader.At(inner)) : cards.More(inner, reader.At(inner))];
        }
        var row = Row(found);
        // what can be added stands open where nothing is said yet
        if (show == "more") row["collapsible"] = found.Count > Many && part.Node is JsonObject { Count: > 0 } or JsonArray { Count: > 0 };
        else if (cards.InOrder(at, part)) row["moveUrl"] = request.Parameters.GetValueOrDefault("moveUrl");
        return [row];
    }

    // what a card leaves empty is an option that is not given
    private static JsonObject Row(IEnumerable<JsonObject> cards)
    {
        var items = new JsonArray();
        foreach (var card in cards)
        {
            foreach (var name in card.Where(p => p.Value is null).Select(p => p.Key).ToList()) card.Remove(name);
            items.Add((JsonNode)card);
        }
        return new() { ["items"] = items };
    }

    private sealed class Cards(StudioView view, GridDataRequest request)
    {
        public List<JsonObject> OfTab(string tab, PartSchema whole)
            => whole.Properties.Where(p => DefinitionCatalog.TabOf(view.Served.Row.Kind, p.Name) == tab)
                .OrderBy(p => ObjectOf(whole)?[p.Name] is null).Select(p => Of("/", p, whole, tell: true)).OfType<JsonObject>().ToList();

        /// <summary>The place itself: its own values in one card (they are one form), then the parts in it; or the items of a list in their order.</summary>
        public List<JsonObject> Held(string at, PartSchema part)
        {
            if (part.Type == DefinitionValueTypes.List && !part.IsLines)
                return (part.Node as JsonArray ?? []).Select((item, i) => Item(JsonPointer.Append(at, $"{i}"), item, part)).ToList();
            if (part.Keyed) return (part.Node as JsonObject ?? []).Select(entry => Item(JsonPointer.Append(at, entry.Key), entry.Value, part)).ToList();
            var parts = Inner(part).Where(p => ObjectOf(part)?[p.Name] is not null).Select(p => Of(at, p, part));
            return parts.Prepend(Values(at, part)).OfType<JsonObject>().ToList();
        }

        /// <summary>A new item or entry, or the parts that are not written yet.</summary>
        public List<JsonObject> More(string at, PartSchema part)
        {
            if (part.Type != DefinitionValueTypes.List && !part.Keyed)
                return Inner(part).Where(p => ObjectOf(part)?[p.Name] is null).Select(p => Of(at, p, part)).OfType<JsonObject>().ToList();
            if (part.IsLines || !Changes(at, part)) return [];
            var named = part.Keyed ? part.Properties.Where(p => ObjectOf(part)?[p.Name] is null).Select(p => Of(at, p, part)).OfType<JsonObject>() : [];
            var add = Card(at, "+", view.Say(EngineText("studio.addHere")), null, FormUrl(at, DefinitionValueTypes.Object, at) + "&add=yes", "bi-plus-lg");
            return [add, .. named];
        }

        /// <summary>The tab the place belongs to and every part on the way down to it.</summary>
        public List<JsonObject> Way(string at)
        {
            var tab = JsonPointer.Segments(at) is [var section, ..] ? DefinitionCatalog.TabOf(view.Served.Row.Kind, section) : null;
            var cards = new List<JsonObject> { Card("/", "", view.Say(EngineText("studio.backToTab")), null, Url("tabUrl", ("tab", tab ?? "")), "bi-arrow-up") };
            cards.AddRange(PartNames.Way(view.Current, at, view.Persian).Select(p => Card(JsonPointer.Parent(p.Pointer), JsonPointer.Segments(p.Pointer)[^1],
                p.Title, null, p.Pointer == at ? null : Url("openUrl", ("at", p.Pointer)))));
            return cards;
        }

        /// <summary>Whether the items of the place have an order that can be changed.</summary>
        public bool InOrder(string at, PartSchema part) => part.Node is JsonArray { Count: > 1 } && !part.IsLines && Changes(at, part);

        private bool Changes(string at, PartSchema part) => !view.Older && part.Fixed.At(at) is null;

        // the plain values of a part, all in the one form that edits them
        private JsonObject? Values(string at, PartSchema part)
        {
            var form = part.IsLines;
            var inputs = form ? [] : DefinitionParts.Inputs(ObjectOf(part), part.Properties);
            if (!form && inputs.Count == 0) return null;
            var told = form ? (part.Node as JsonArray ?? []).Select(TextOf).ToList()
                : inputs.Where(i => i.Value is not null).Select(i => $"{TitleOf(i.Name)}: {ValueOf(i)}").ToList();
            var text = told.Count == 0 ? view.Say(EngineText("studio.nothingSet")) : view.Join(told.Take(Told)) + (told.Count > Told ? " …" : "");
            var card = Card(at, "", view.Say(EngineText("studio.ownValues")), part.Fixed.At(at)?.Reason(view.Persian) ?? text,
                Changes(at, part) ? FormUrl(at, DefinitionValueTypes.Object, at) : null, "bi-pencil");
            card["problem"] = form ? view.ProblemAt(at)
                : inputs.Select(i => view.ProblemAt(JsonPointer.Append(at, i.Name))).FirstOrDefault(problem => problem is not null);
            return card;
        }

        private string ValueOf(PartInput input) => input.Property.Choices.Count > 0 && Str(input.Value) is { } chosen
            ? view.Say(ChoiceName(input.Name, chosen)) : TextOf(input.Value);

        // a part under its own name, with what is new or missing told in a tab; null for one that is edited as text only and not written
        private JsonObject? Of(string at, SchemaProperty property, PartSchema part, bool tell = false)
        {
            var place = JsonPointer.Append(at, property.Name);
            var value = ObjectOf(part)?[property.Name];
            if (value is null && property.AsText is not null) return null;
            var type = value is null ? property.Type : DefinitionValueTypes.Of(value);
            var url = !Changes(place, part) ? null
                : property.AsText is not null ? DefinitionEditorLinks.Json(view.Reference, place, at)
                : type is DefinitionValueTypes.Object or DefinitionValueTypes.List ? Url("openUrl", ("at", place))
                : FormUrl(place, type == DefinitionValueTypes.Empty ? DefinitionValueTypes.Text : type, at);
            var card = Card(at, property.Name, TitleOf(property.Name), part.Fixed.At(place)?.Reason(view.Persian) ?? property.AsText ?? property.Description, url);
            if (tell || value is not null) card["marks"] = Marks(place, value);
            // a section stays, as does what the part cannot be without
            if (value is not null && !property.Required && Changes(place, part) && at != "/" && !at.EndsWith("/" + Payload, StringComparison.Ordinal))
                card["buttons"] = Buttons();
            return card;
        }

        private JsonObject Item(string place, JsonNode? value, PartSchema part)
        {
            var (at, name) = (JsonPointer.Parent(place), JsonPointer.Segments(place)[^1]);
            var opens = part.Short is not null || !DefinitionParts.IsPlain(value)
                && DefinitionValueTypes.Of(value) is DefinitionValueTypes.Object or DefinitionValueTypes.List;
            var title = PartNames.Of(value, view.Persian) ?? (part.Keyed ? name : TextOf(value));
            var what = PartNames.What(value, view.Persian);
            var told = part.Keyed && !opens ? TextOf(value) : part.Keyed && title != name ? name : what == title ? null : what;
            var changes = Changes(place, part);
            var card = Card(at, name, title, part.Fixed.At(place)?.Reason(view.Persian) ?? told,
                !changes ? null : opens ? Url("openUrl", ("at", place)) : FormUrl(place, DefinitionValueTypes.Of(value), at));
            card["marks"] = Marks(place, value);
            if (changes) card["buttons"] = Buttons();
            return card;
        }

        private JsonArray Buttons() => DefinitionCardsProvider.Buttons(view, Json(request, "buttons"));

        private JsonArray Marks(string place, JsonNode? value)
        {
            if (value is null) return new JsonArray((JsonNode)StudioView.Mark(view.Say(EngineText("studio.notSet")), "neutral"));
            return view.Published is { } published && !JsonNode.DeepEquals(JsonPointer.Resolve(published, place), value)
                ? new JsonArray((JsonNode)StudioView.Mark(view.Say(EngineText("studio.changedHere")), "warning")) : new JsonArray();
        }

        private JsonObject Card(string at, string name, string title, string? subtitle, string? url, string? icon = null) => new()
        {
            ["key"] = $"{view.Reference}|{at}|{name}", ["title"] = title, ["subtitle"] = subtitle, ["icon"] = icon, ["url"] = url,
            ["problem"] = name is "" or "+" ? null : view.ProblemAt(JsonPointer.Append(at, name)),
        };

        private string FormUrl(string pointer, string type, string back) => DefinitionEditorLinks.Edit(view.Reference, pointer, type, back);

        // an address of the source, with the module and the model the page stands at
        private string? Url(string name, (string Name, string Value) value) => view.Address(request.Parameters.GetValueOrDefault(name), value,
            ("inModule", WorkbenchRows.FilterValue(request, "module")), ("inModel", WorkbenchRows.FilterValue(request, "model")));

        private string TitleOf(string name) => view.Say(InputName(name));

        private string TextOf(JsonNode? value) => view.TextOf(value) ?? value switch
        {
            JsonArray list => view.Join(list.Select(TextOf)),
            JsonObject part => view.Join(part.Select(p => TitleOf(p.Key)).Take(Told)),
            _ when IsYesNo(value) => view.Say(EngineText(On(value) ? "engine.yes" : "engine.no")),
            _ => AsText(value) ?? "",
        };

        private static JsonObject? ObjectOf(PartSchema part) => part.Node as JsonObject
            ?? (part.Short is { } name && part.Node is JsonValue plain ? new JsonObject { [name] = plain.DeepClone() } : null);

        // the parts that are opened, not typed: what the form of the values leaves out; a written payload is shown opened
        private static IEnumerable<SchemaProperty> Inner(PartSchema part)
        {
            var typed = DefinitionParts.Inputs(ObjectOf(part), part.Properties).Select(i => i.Name).ToHashSet(StringComparer.Ordinal);
            return part.Properties.Where(p => !typed.Contains(p.Name) && (p.Name != Payload || ObjectOf(part)?[Payload] is not JsonObject));
        }
    }
}
