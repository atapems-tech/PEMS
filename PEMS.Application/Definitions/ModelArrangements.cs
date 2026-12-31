using System.Text.Json.Nodes;
using Lines = PEMS.Application.Definitions.ModelFieldLines;

namespace PEMS.Application.Definitions;

/// <summary>The lists, forms and detail pages at the slug addresses of a model (<c>/m/x</c>), written in the model itself
/// (docs/guidelines/14-four-kinds-structure.md, section 2a). Pure; tools/unify/arrangements.py is the same rule and the converter.</summary>
public static class ModelArrangements
{
    private const string Whole = "screen";
    private static readonly string[] Purposes = [ModelSections.List, ModelSections.Form, "detail"], Modes = ["create", "edit"];

    // what an entry says itself, and what the screen says beside its own form; the rest is of the form, or of the arrangement
    private static readonly HashSet<string> Own = new(StringComparer.Ordinal) { "title", "description", "version", "actions", "save", "fields", "new" };
    private static readonly HashSet<string> OfScreen = new(StringComparer.Ordinal) { "purpose", "afterSave", "modes" };

    /// <summary>True for a place of the model <paramref name="payload"/> at an entry that gives a screen.</summary>
    public static bool Is(JsonObject payload, string pointer) => JsonPointer.Segments(pointer) is [var section, var key, ..]
        && Is(KeyOf(payload), section, key);

    private static bool Is(string? model, string section, string key) => model is not null && Purposes.Contains(section)
        && key.StartsWith(model + ".", StringComparison.Ordinal);

    private static string? KeyOf(JsonObject payload)
        => payload[DefinitionSections.Model] is JsonObject head && Word(head["module"]) is { } module && Word(head["slug"]) is { } slug ? module + "." + slug
            : null;

    /// <summary>Everything the sections of a model give: the pages, forms, sources and actions of <see cref="ModelSections.Read"/>, and the screens of the
    /// entries under its own key.</summary>
    public static IEnumerable<SectionedDefinition> Read(JsonObject payload, ICollection<DefinitionFieldError> problems)
    {
        var told = new List<DefinitionFieldError>();
        foreach (var definition in ModelSections.Read(payload, told))
            if (!Is(payload, definition.Pointer)) yield return definition;
        foreach (var problem in told.Where(p => !Is(payload, p.Pointer))) problems.Add(problem);
        if (KeyOf(payload) is not { } model) yield break;
        var fields = new Lines(payload);
        foreach (var section in Purposes)
            foreach (var (key, entry) in ModelSections.Entries(payload[section]).Where(e => Is(model, section, e.Key)))
            {
                var at = DefinitionSections.PlaceOf(section, key);
                List<SectionedDefinition> given;
                try { given = new Entry(fields, payload, model, key, at).Give(section, entry); }
                catch (FormatException e) { problems.Add(new(at, "wrong-type", "Def_Err_Type", e.Message)); continue; }
                foreach (var definition in given) yield return definition;
            }
    }

    /// <summary>The addresses of the pages a container holds without the entries that give a screen: a menu place without a target opens the model.</summary>
    public static IReadOnlyList<string> Pages(string kind, JsonObject payload)
        => ModelSections.Pages(kind, payload).Where(p => kind != DefinitionSections.Model || !Is(KeyOf(payload), ModelSections.List, p)).ToList();

    /// <summary>The kind of what an entry gives: a screen, else what its section holds.</summary>
    public static string KindOf(JsonObject payload, string section, string key, JsonNode? entry) => Is(KeyOf(payload), section, key)
        ? DefinitionSections.Screen : ModelSections.KindOf(section, entry);

    /// <summary>Before an edit by the key of the definition <paramref name="held"/>: writes its entry with the whole document of the screen, and the actions it
    /// gave as members.</summary>
    public static JsonObject? Unfold(JsonObject payload, SectionedDefinition held)
    {
        if (!Is(payload, held.Pointer)) return null;
        JsonObject? screen = null;
        foreach (var given in Read(payload, []).Where(d => d.Pointer == held.Pointer).ToList())
        {
            var entry = given.Entry();
            var section = given.Kind == DefinitionSections.Screen ? JsonPointer.Segments(held.Pointer)[0] : DefinitionSections.MemberSection(given.Kind);
            if (given.Kind == DefinitionSections.Screen) (screen, entry[Whole]) = (entry, entry["payload"]!.DeepClone());
            if (ReferenceEquals(entry, screen)) entry.Remove("payload");
            if (payload[section] is not JsonObject entries) payload[section] = entries = new JsonObject();
            entries[given.Key] = entry;
        }
        return held.Kind == DefinitionSections.Screen ? screen : null;
    }

    // one entry being read
    private sealed class Entry(Lines fields, JsonObject payload, string model, string key, string at)
    {
        private readonly ModelSections.Entry _asPage = new(fields, payload, key, at, ModelPlaces.AtModel(model));

        public List<SectionedDefinition> Give(string section, JsonObject entry)
        {
            // without a title the screen has that of the model (SectionedDefinition.TextsIn)
            var title = entry["title"] ?? (entry["create"] as JsonObject)?["title"];
            if (title is not (null or JsonObject)) throw new FormatException("title is a text in fa and en.");
            var screen = new JsonObject { ["purpose"] = section };
            Lines.Over(screen, entry.Where(p => OfScreen.Contains(p.Key)));
            IEnumerable<SectionedDefinition>? beside = null;
            if (entry[Whole] is JsonObject whole) screen = (JsonObject)whole.DeepClone();
            else if (section != ModelSections.Form) Page(section, entry, screen);
            else if (Modes.Append("actionKey").Append("save").Any(entry.ContainsKey))
            {
                var given = _asPage.Give(section, AsForm(entry, title));
                screen["form"] = JsonNode.Parse(given[0].PayloadJson);
                beside = given.Skip(1);
            }
            else Arrange(entry, "fields", "name", screen);
            var description = entry.ContainsKey("description") ? entry["description"] : title;
            var version = WholeNumber(entry["version"]) ?? 1;
            return [new(DefinitionSections.Screen, key, screen.ToJsonString(), title?.ToJsonString(), description?.ToJsonString(), version, at),
                .. beside ?? _asPage.ActionsOf(entry, title)];
        }

        // the entry as a form of a page writes it: without what is of the screen; a form of one way is headed by its title
        private static JsonObject AsForm(JsonObject entry, JsonNode? title)
            => new(entry.Where(p => !OfScreen.Contains(p.Key) && p.Key is not ("new" or "name") && (p.Key != "title" || !Modes.Any(entry.ContainsKey)))
                .Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone())).Append(KeyValuePair.Create("name", title?.DeepClone())));

        private void Page(string section, JsonObject entry, JsonObject screen)
        {
            var parts = entry["parts"];
            if (entry["page"] is null && parts is null) { Arrange(entry, "columns", "key", screen); return; }
            var page = new JsonObject { ["layout"] = section + "-page" };
            if (parts is not null) page["regions"] = Regions(PartShapes.WholeRegions(parts));
            else (page["template"], page["args"]) = ("entity-list", _asPage.ListOf(entry));
            screen["page"] = Lines.Over(page, entry["page"] as JsonObject ?? []);
        }

        private JsonNode Regions(JsonNode regions)
        {
            foreach (var part in (regions as JsonObject ?? []).Select(r => r.Value).OfType<JsonArray>().SelectMany(r => r).OfType<JsonObject>())
                if (Word(part["component"]) == "record-view" && part["inputs"] is JsonObject inputs && inputs["fields"] is JsonArray shown)
                    inputs["fields"] = Lines.Lines(shown, n => Shown(fields.DetailField(n, fields.LabelNames)), "key");
            return regions;

            // its name and its text, and the link of a file
            static JsonObject Shown(JsonObject line)
                => new(line.Where(p => p.Key is "key" or "label" || line["hrefTemplate"] is not null && p.Value is not null)
                    .Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone())));
        }

        // the derived list, detail page or form with the lines of the entry: their names in order (fields), and what a line changes on its derived one (lines)
        private static void Arrange(JsonObject entry, string shown, string name, JsonObject screen)
        {
            Lines.Over(screen, entry.Where(p => !Own.Contains(p.Key) && p.Key != shown));
            if (entry["new"] is { } label) screen["newLabel"] = label.DeepClone();
            if ((entry[shown] ?? entry["fields"]) is not { } written) return;
            var lines = Lines.Lines(written, n => new JsonObject { [name] = n }, name).OfType<JsonObject>().ToList();
            screen["fields"] = new JsonArray(lines.Select(l => l[name]?.DeepClone()).ToArray());
            if (lines.Any(l => l.Count > 1))
                screen["lines"] = new JsonObject(lines.Where(l => l.Count > 1).DistinctBy(l => Word(l[name]))
                    .Select(l => KeyValuePair.Create(Word(l[name])!,
                        (JsonNode?)new JsonObject(l.Where(p => p.Key != name).Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone()))))));
        }
    }
}
