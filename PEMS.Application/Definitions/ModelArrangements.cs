using System.Text.Json.Nodes;
using Lines = PEMS.Application.Definitions.ModelFieldLines;

namespace PEMS.Application.Definitions;

/// <summary>
/// SCRUM-1424: the lists, forms and detail pages at the slug addresses of a model (<c>/m/x</c>), written in the model itself (docs/guidelines/14-four-kinds-structure.md, section 2a). An entry of
/// <c>list</c>, <c>form</c> or <c>detail</c> whose key starts with the key of its own model and a dot (<c>shop.order.list</c>) gives the screen of that key, with the purpose of its section:
/// <list type="bullet">
/// <item>a list: <c>columns</c>, <c>buttons</c>, <c>sort</c> and <c>new</c> arrange the derived list; with <c>page</c> (what the page says besides, <c>{}</c> for nothing) it is a page of its own;</item>
/// <item>a detail page: <c>parts</c>, its regions;</item>
/// <item>a form of its own: <c>fields</c>, and <c>create</c> and <c>edit</c>, or <c>actionKey</c> or <c>save</c> for a form of one way; without them the entry arranges the derived form.</item>
/// </list>
/// A line is a name, or an object with what differs from the field, as in the other entries (<see cref="ModelSections"/>). <c>save</c> and <c>actions</c> hold the actions only this entry uses.
/// The engines get the same screens as from a screen of its own. An edit by the key of the screen writes the entry with the whole document (<c>screen</c>). Pure; tools/unify/arrangements.py is the
/// same rule and the converter.
/// </summary>
public static class ModelArrangements
{
    private const string Whole = "screen", LabelSuffix = "_label";
    private static readonly string[] Purposes = [ModelSections.List, ModelSections.Form, "detail"], Modes = ["create", "edit"];

    // what an entry says itself, and what the screen says beside its own form; the rest is of the form, or of the arrangement
    private static readonly HashSet<string> Own = new(StringComparer.Ordinal) { "title", "description", "version", "actions", "save", "fields", "new" };
    private static readonly HashSet<string> OfScreen = new(StringComparer.Ordinal) { "purpose", "afterSave", "modes" };

    /// <summary>True for a place of the model <paramref name="payload"/> at an entry that gives a screen.</summary>
    public static bool Is(JsonObject payload, string pointer) => DefinitionSections.Parts(pointer) is [var section, var key, ..] && Is(KeyOf(payload), section, key);

    private static bool Is(string? model, string section, string key) => model is not null && Purposes.Contains(section) && key.StartsWith(model + ".", StringComparison.Ordinal);

    private static string? KeyOf(JsonObject payload)
        => payload[DefinitionSections.Model] is JsonObject head && Lines.Str(head["module"]) is { } module && Lines.Str(head["slug"]) is { } slug ? module + "." + slug : null;

    /// <summary>Everything the sections of a model give: the pages, forms, sources and actions of <see cref="ModelSections.Read"/>, and the screens of the entries under its own key.</summary>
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
    public static string KindOf(JsonObject payload, string section, string key, JsonNode? entry) => Is(KeyOf(payload), section, key) ? DefinitionSections.Screen : ModelSections.KindOf(section, entry);

    /// <summary>
    /// Before an edit by the key of the definition <paramref name="held"/>: writes its entry with the whole document of the screen, and the actions it gave as members. Answers the entry when the
    /// screen itself is edited; null for an action, which has its own place now, and for what another entry gives.
    /// </summary>
    public static JsonObject? Unfold(JsonObject payload, SectionedDefinition held)
    {
        if (!Is(payload, held.Pointer)) return null;
        JsonObject? screen = null;
        foreach (var given in Read(payload, []).Where(d => d.Pointer == held.Pointer).ToList())
        {
            var entry = given.Entry();
            var section = given.Kind == DefinitionSections.Screen ? DefinitionSections.Parts(held.Pointer)[0] : DefinitionSections.MemberSection(given.Kind);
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
        private readonly string _address = "/" + model.Replace('.', '/');
        private readonly JsonObject _actions = new();

        public List<SectionedDefinition> Give(string section, JsonObject entry)
        {
            foreach (var (name, action) in ModelSections.Entries(entry["actions"])) _actions[name] = action.DeepClone();
            var screen = new JsonObject { ["purpose"] = section };
            Lines.Over(screen, entry.Where(p => OfScreen.Contains(p.Key)));
            if (entry[Whole] is JsonObject whole) screen = (JsonObject)whole.DeepClone();
            else if (section != ModelSections.Form) Page(section, entry, screen);
            else if (Modes.Append("actionKey").Append("save").Any(entry.ContainsKey)) screen["form"] = Form(entry);
            else Arrange(entry, "fields", "name", screen);
            if ((entry["title"] ?? (entry["create"] as JsonObject)?["title"]) is not JsonObject title) throw new FormatException("title is required as a text in fa and en.");
            var description = entry.ContainsKey("description") ? entry["description"] : title;
            var version = entry["version"] is JsonValue v && v.TryGetValue<int>(out var n) ? n : 1;
            return [new(DefinitionSections.Screen, key, screen.ToJsonString(), title.ToJsonString(), description?.ToJsonString(), version, at), .. Actions(title)];
        }

        // the actions, written as every other entry writes them
        private IEnumerable<SectionedDefinition> Actions(JsonObject title)
        {
            if (_actions.Count == 0) return [];
            var alone = new JsonObject
            {
                [DefinitionSections.Model] = payload[DefinitionSections.Model]!.DeepClone(), ["fields"] = payload["fields"]?.DeepClone(),
                [ModelSections.Form] = new JsonObject { ["held"] = new JsonObject { ["name"] = title.DeepClone(), ["fields"] = new JsonArray(), ["actions"] = _actions } },
            };
            var problems = new List<DefinitionFieldError>();
            var given = ModelSections.Read(alone, problems).Where(d => d.Kind == "action").Select(d => d with { Pointer = at }).ToList();
            return problems.Count == 0 ? given : throw new FormatException(problems[0].Message);
        }

        private void Page(string section, JsonObject entry, JsonObject screen)
        {
            var parts = entry["parts"];
            if (entry["page"] is null && parts is null) { Arrange(entry, "columns", "key", screen); return; }
            var page = new JsonObject { ["layout"] = section + "-page" };
            if (parts is not null) page["regions"] = Regions(PartShapes.WholeRegions(parts));
            else (page["template"], page["args"]) = ("entity-list", List(entry));
            screen["page"] = Lines.Over(page, entry["page"] as JsonObject ?? []);
        }

        private JsonNode Regions(JsonNode regions)
        {
            foreach (var part in (regions as JsonObject ?? []).Select(r => r.Value).OfType<JsonArray>().SelectMany(r => r).OfType<JsonObject>())
                if (Lines.Str(part["component"]) == "record-view" && part["inputs"] is JsonObject inputs && inputs["fields"] is JsonArray shown)
                    inputs["fields"] = Lines.Lines(shown, n => new JsonObject { ["key"] = n, ["label"] = fields.DetailField(n, Label(n))["label"]?.DeepClone() }, "key");
            return regions;
        }

        private JsonObject List(JsonObject entry)
        {
            var columns = Lines.Lines(entry["columns"], n => fields.ListColumn(n, Label(n), entry["width"]), "key");
            if (entry["buttons"] is { } buttons)
                columns.Add((JsonNode)new JsonObject
                {
                    ["key"] = "_actions", ["type"] = "actions", ["width"] = entry["buttonsWidth"]?.DeepClone() ?? 220, ["sortable"] = false, ["filterable"] = false,
                    ["actions"] = Lines.Lines(buttons, Button, "key"),
                });
            var args = new JsonObject { ["url"] = "/d/" + model, ["viewsKey"] = model, ["columns"] = columns, ["variant"] = "minimal", ["fit"] = "viewport", ["density"] = "compact" };
            if (entry["new"] is { } label) (args["newUrl"], args["newLabel"]) = (_address + "/new", label.DeepClone());
            return Lines.Over(args, entry["args"] as JsonObject ?? []);
        }

        private JsonObject Button(string? name) => name switch
        {
            "open" or "details" => new() { ["key"] = name, ["url"] = _address + "/{id}", ["method"] = "get" },
            "edit" => new() { ["key"] = name, ["url"] = _address + "/{id}/edit", ["method"] = "get" },
            "toggle" => new() { ["key"] = name, ["url"] = $"/a/{model}.toggle", ["method"] = "post", ["confirm"] = Lines.Text("وضعیت تغییر کند؟", "Change the status?") },
            _ => new() { ["key"] = name, ["url"] = $"/f/{model}.{name}/{{id}}", ["method"] = "get" },
        };

        // the column of the text of a lookup or a choice is headed by its field
        private static Dictionary<string, string> Label(string? name)
            => name?.EndsWith(LabelSuffix, StringComparison.Ordinal) == true ? new() { [name] = name[..^LabelSuffix.Length] } : new();

        // the derived list, detail page or form with the lines of the entry: their names in order (fields), and what a line changes on its derived one (lines)
        private static void Arrange(JsonObject entry, string shown, string name, JsonObject screen)
        {
            Lines.Over(screen, entry.Where(p => !Own.Contains(p.Key) && p.Key != shown));
            if (entry["new"] is { } label) screen["newLabel"] = label.DeepClone();
            if ((entry[shown] ?? entry["fields"]) is not { } written) return;
            var lines = Lines.Lines(written, n => new JsonObject { [name] = n }, name).OfType<JsonObject>().ToList();
            screen["fields"] = new JsonArray(lines.Select(l => l[name]?.DeepClone()).ToArray());
            if (lines.Any(l => l.Count > 1))
                screen["lines"] = new JsonObject(lines.Where(l => l.Count > 1).DistinctBy(l => Lines.Str(l[name]))
                    .Select(l => KeyValuePair.Create(Lines.Str(l[name])!, (JsonNode?)new JsonObject(l.Where(p => p.Key != name).Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone()))))));
        }

        private JsonObject Form(JsonObject entry)
        {
            var form = new JsonObject { ["openIn"] = "dialog", ["columns"] = 2 };
            JsonObject Way(IEnumerable<KeyValuePair<string, JsonNode?>> written, string name, JsonNode? save)
            {
                var way = Lines.Over(new() { ["actionKey"] = save is null ? model + ".save" : name }, written.Where(p => p.Key != "save"));
                if (save is not null) _actions[Lines.Str(way["actionKey"]) ?? name] = save.DeepClone();
                return way;
            }
            if (Modes.Any(entry.ContainsKey))
                form["modes"] = new JsonObject(Modes.Where(entry.ContainsKey)
                    .Select(m => KeyValuePair.Create(m, entry[m] is JsonObject way ? Way(way, model + "." + m, way["save"]) : entry[m]?.DeepClone())));
            else Lines.Over(form, Way(entry.Where(p => p.Key == "actionKey"), key, entry["save"]).Append(new("title", entry["title"])));   // a form of one way is headed by its title
            Lines.Over(form, entry.Where(p => !Own.Contains(p.Key) && !OfScreen.Contains(p.Key) && !Modes.Contains(p.Key)));
            form["fields"] = Lines.Lines(entry["fields"], Field, "name");
            return form;
        }

        // the form lists the choices of the model itself, and a user is typed
        private JsonObject Field(string? name)
        {
            var line = fields.FormField(name);
            var field = (payload["fields"] as JsonArray ?? []).OfType<JsonObject>().FirstOrDefault(f => name is not null && Lines.Str(f["slug"]) == name);
            if (field?["choices"] is not null) line.Remove("optionsFrom");
            return Lines.Str(field?["type"]) == "user" ? Lines.Over(line, [new("kind", "text"), new("maxLength", 256)]) : line;
        }
    }
}
