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
        if (show == "more") row["collapsible"] = found.Count > Many;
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
            => whole.Properties.Where(p => DefinitionCatalog.TabOf(view.Served.Row.Kind, p.Name) == tab).Select(p => Of("/", p, whole)).OfType<JsonObject>()
                .OrderBy(card => On(card["muted"])).ToList();

        /// <summary>The place itself: its own values in one card (they are one form), then the parts in it; or the items of a list in their order.</summary>
        public List<JsonObject> Held(string at, PartSchema part)
        {
            if (part.Node is JsonArray list && !IsOneForm(part)) return list.Select((item, i) => Item(JsonPointer.Append(at, $"{i}"), item, part)).ToList();
            if (part.Keyed) return (part.Node as JsonObject ?? []).Select(entry => Item(JsonPointer.Append(at, entry.Key), entry.Value, part)).ToList();
            var parts = Inner(part).Where(p => ObjectOf(part)?[p.Name] is not null).Select(p => Of(at, p, part));
            return parts.Prepend(Values(at, part)).OfType<JsonObject>().ToList();
        }

        /// <summary>A new item or entry, or the parts that are not written yet.</summary>
        public List<JsonObject> More(string at, PartSchema part)
        {
            if (part.Type != DefinitionValueTypes.List && !part.Keyed)
                return Inner(part).Where(p => ObjectOf(part)?[p.Name] is null).Select(p => Of(at, p, part)).OfType<JsonObject>().ToList();
            if (IsOneForm(part) || !Changes(at, part)) return [];
            var named = part.Keyed ? part.Properties.Where(p => ObjectOf(part)?[p.Name] is null).Select(p => Of(at, p, part)).OfType<JsonObject>() : [];
            var add = Card(at, "+", view.Say(EngineText("studio.addHere")), null, FormUrl(at, DefinitionValueTypes.Object, at) + "&add=yes", "bi-plus-lg");
            return [add, .. named];
        }

        /// <summary>The tab the place belongs to and every part on the way down to it.</summary>
        public List<JsonObject> Way(string at)
        {
            var names = JsonPointer.Segments(at);
            var tab = names.Count == 0 ? null : DefinitionCatalog.TabOf(view.Served.Row.Kind, names[0]);
            var cards = new List<JsonObject> { Card("/", "", view.Say(EngineText("studio.backToTab")), null, Url("tabUrl", ("tab", tab ?? "")), "bi-arrow-up") };
            for (var i = 0; i < names.Count; i++)
            {
                if (names[i] == Payload) continue;
                var here = JsonPointer.Of(names.Take(i + 1));
                var title = (i == 0 ? null : NameOf(JsonPointer.Resolve(view.Current, here))) ?? TitleOf(names[i]);
                cards.Add(Card(JsonPointer.Parent(here), names[i], title, null, i < names.Count - 1 ? Url("openUrl", ("at", here)) : null));
            }
            return cards;
        }

        /// <summary>Whether the items of the place have an order that can be changed.</summary>
        public bool InOrder(string at, PartSchema part) => part.Node is JsonArray { Count: > 1 } && !IsOneForm(part) && Changes(at, part);

        private bool Changes(string at, PartSchema part) => !view.Older && part.Fixed.At(at) is null;

        // the plain values of a part, all in the one form that edits them
        private JsonObject? Values(string at, PartSchema part)
        {
            var form = IsOneForm(part);
            var inputs = form ? [] : DefinitionParts.Inputs(ObjectOf(part), part.Properties);
            if (!form && inputs.Count == 0) return null;
            var told = form ? (part.Node as JsonArray ?? []).Select(TextOf).ToList()
                : inputs.Where(i => i.Value is not null).Select(i => $"{TitleOf(i.Name)}: {ValueOf(i)}").ToList();
            var text = told.Count == 0 ? view.Say(EngineText("studio.nothingSet")) : view.Join(told.Take(Told)) + (told.Count > Told ? " …" : "");
            return Card(at, "", view.Say(EngineText("studio.ownValues")), part.Fixed.At(at)?.Reason(view.Persian) ?? text,
                Changes(at, part) ? FormUrl(at, DefinitionValueTypes.Object, at) : null, "bi-pencil");
        }

        private string ValueOf(PartInput input) => input.Property.Choices.Count > 0 && Str(input.Value) is { } chosen
            ? view.Say(ChoiceName(input.Name, chosen)) : TextOf(input.Value);

        // a part under its own name; null for one that is kept for later and not written
        private JsonObject? Of(string at, SchemaProperty property, PartSchema part)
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
            (card["muted"], card["marks"]) = (value is null, Marks(place, value));
            return card;
        }

        private JsonObject Item(string place, JsonNode? value, PartSchema part)
        {
            var (at, name) = (JsonPointer.Parent(place), JsonPointer.Segments(place)[^1]);
            var opens = part.Short is not null || !DefinitionParts.IsPlain(value)
                && DefinitionValueTypes.Of(value) is DefinitionValueTypes.Object or DefinitionValueTypes.List;
            var title = NameOf(value) ?? (part.Keyed ? name : TextOf(value));
            var told = !part.Keyed ? null : opens ? (title == name ? null : name) : TextOf(value);
            var changes = Changes(place, part);
            var card = Card(at, name, title, part.Fixed.At(place)?.Reason(view.Persian) ?? told,
                !changes ? null : opens ? Url("openUrl", ("at", place)) : FormUrl(place, DefinitionValueTypes.Of(value), at));
            card["marks"] = Marks(place, value);
            if (changes) card["buttons"] = DefinitionCardsProvider.Buttons(view, Json(request, "buttons"));
            return card;
        }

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

        /// <summary>The name an item gives itself: a text for people first, else its slug or key; null when it has none.</summary>
        private string? NameOf(JsonNode? item) => item is not JsonObject part ? null
            : new[] { "title", "label", "header", "name", "message", "slug", "key", "field", "id", "as", "handler", "component" }
                .Select(name => view.TextOf(part[name])).FirstOrDefault(text => !string.IsNullOrWhiteSpace(text));

        private string TextOf(JsonNode? value) => view.TextOf(value) ?? value switch
        {
            JsonArray list => view.Join(list.Select(TextOf)),
            JsonObject part => view.Join(part.Select(p => TitleOf(p.Key)).Take(Told)),
            _ when IsYesNo(value) => view.Say(EngineText(On(value) ? "engine.yes" : "engine.no")),
            _ => AsText(value) ?? "",
        };

        private static JsonObject? ObjectOf(PartSchema part) => part.Node as JsonObject
            ?? (part.Short is { } name && part.Node is JsonValue plain ? new JsonObject { [name] = plain.DeepClone() } : null);

        // the parts that are opened, not typed: what the form of the values leaves out
        private static IEnumerable<SchemaProperty> Inner(PartSchema part)
        {
            var typed = DefinitionParts.Inputs(ObjectOf(part), part.Properties).Select(i => i.Name).Append(Payload).ToHashSet(StringComparer.Ordinal);
            return part.Properties.Where(p => !typed.Contains(p.Name));
        }

        // a list of plain texts is typed in one form, one in each line
        private static bool IsOneForm(PartSchema part) => part.Type == DefinitionValueTypes.List && part.Short is null
            && (part.Node is null ? part.Properties.Count == 0 : DefinitionParts.IsPlain(part.Node));
    }
}
