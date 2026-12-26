using System.Text.Json.Nodes;
using Lines = PEMS.Application.Definitions.ModelFieldLines;

namespace PEMS.Application.Definitions;

/// <summary>
/// SCRUM-1328: the readable sections of a model, <c>list</c>, <c>detail</c>, <c>views</c> and <c>form</c> (docs/guidelines/14-four-kinds-structure.md, section 2a). An entry is one page or form
/// under its address, without what the fields of the model already say (<see cref="ModelFieldLines"/>):
/// <list type="bullet">
/// <item>a page: <c>title</c>, <c>columns</c>, <c>buttons</c> and <c>new</c> of a list, <c>record</c> of a detail page, or <c>parts</c> (its regions); any other property is the page's own;
/// a list with other parts beside it (a filter, tiles) stands where a part says <c>"list": "&lt;component&gt;"</c>;</item>
/// <item>a table: a list that says in <c>table</c> with which component it is shown is no page: any page shows it as <c>"component": "def:&lt;key&gt;"</c> and hands over in <c>asked</c> what it asks of the rows;</item>
/// <item>a form: <c>fields</c>, and what it saves with: <c>save</c>, for both modes in <c>create</c> and <c>edit</c>; any other property is the form's own;</item>
/// <item>both: <c>rows</c> (the source of the rows), <c>reads</c> and <c>actions</c>: the sources and actions only this entry uses, by key.</item>
/// </list>
/// SCRUM-1429: an entry of <c>pages</c>, <c>forms</c>, <c>sources</c> or <c>actions</c> of any container without a <c>payload</c> is written the same short way (<see cref="IsShort"/>); a page then names
/// its layout itself. SCRUM-1443: a column of a part that is only a name, a filter without a label and a field of the arguments take the label their name gives. A step on the rows of the model names no model, and lists in <c>writes</c> the fields it writes from the form fields of the same name.
/// <see cref="Read"/> gives the page, form, sources and actions the engines ask for, so every address stays. An edit by an old key first writes what the entry gives as members
/// (<see cref="Unfold"/>), so a definition always stands in one place. Pure; tools/unify/model_sections.py is the same rule and the converter.
/// </summary>
public static class ModelSections
{
    public const string List = "list", Form = "form";

    /// <summary>The component of a list page: with it a list also gets its look and the key of its saved views.</summary>
    private const string ListPage = "def:entity-list";

    /// <summary>The property of a list that is no page, the kind of what it gives, and its one parameter: what the page asks of its rows, as the query of their address.</summary>
    private const string Table = "table", TableKind = "component", Asked = "asked", Titled = "def:related-table";

    // the sections of pages and the layout an entry has when it names none
    private static readonly Dictionary<string, string> Layouts = new(StringComparer.Ordinal) { [List] = "list-page", ["detail"] = "detail-page", ["views"] = "dashboard-page" };

    private static readonly string[] Modes = ["create", "edit"];

    // the member sections whose entries may be short
    private const string PageSection = "pages", Forms = "forms", Sources = "sources", Actions = "actions";
    private static readonly string[] Held = [PageSection, Forms, Sources, Actions];

    // a part of a page that names no component: its texts and links, or the figures of one source (each tile with the field its value shows); PartShapes reads the other short parts
    private const string Blocks = "blocks", Tiles = "tiles";
    private static readonly CatalogInputs PartOwn = CatalogInputs.Of("page.instance");

    // the handlers a step names no model for when they work on the rows of its own, and the fields such a step writes
    private static readonly HashSet<string?> OnRows = ["record.create", "record.read", "record.update", "record.delete"];
    private const string Writes = "writes";

    // what an entry says itself (the inputs of the catalog); every other property is of the page or form it gives, or a parameter of the source or action
    private static readonly CatalogInputs RowsOwn = CatalogInputs.Of("model.rows"), ActionOwn = CatalogInputs.Of("model.action");
    private static readonly HashSet<string> FormOwn = CatalogInputs.Of("model.form").Except(CatalogInputs.Of("form")).ToHashSet(StringComparer.Ordinal);
    private static readonly HashSet<string> PageOwn = CatalogInputs.Of("model.page").Except(CatalogInputs.Of("page")).Append("args").ToHashSet(StringComparer.Ordinal);

    /// <summary>True for a section of <paramref name="kind"/> whose entries are pages or forms.</summary>
    public static bool Is(string kind, string section) => kind == DefinitionSections.Model && (section == Form || Layouts.ContainsKey(section));

    /// <summary>The kind of what an entry of a section is.</summary>
    public static string KindOf(string section, JsonNode? entry) => DefinitionSections.Contained.GetValueOrDefault(section) ?? (section == Form ? "form" : IsTable(entry) ? TableKind : "page");

    /// <summary>SCRUM-1429: true for an entry of a member section that is written short: it holds no document (<c>payload</c>) but what differs from the defaults. One for another app stays a member.</summary>
    public static bool IsShort(string section, JsonNode? entry) => Held.Contains(section) && entry is JsonObject o && !o.ContainsKey("payload") && !o.ContainsKey("appKey");

    /// <summary>True for a list that is no page of its own.</summary>
    public static bool IsTable(JsonNode? entry) => (entry as JsonObject)?.ContainsKey(Table) == true;

    /// <summary>The entries of a section by key; what is no object is an address (<c>list.page</c>, <c>detail.page</c>).</summary>
    public static IEnumerable<KeyValuePair<string, JsonObject>> Entries(JsonNode? section)
        => (section as JsonObject ?? new JsonObject()).Where(e => e.Value is JsonObject).Select(e => KeyValuePair.Create(e.Key, (JsonObject)e.Value!));

    /// <summary>Every page, form, source and action the sections give, each at the place of its entry (<c>/list/{key}</c>).</summary>
    public static IEnumerable<SectionedDefinition> Read(JsonObject payload, ICollection<DefinitionFieldError> problems)
    {
        var fields = new Lines(payload);
        foreach (var section in Layouts.Keys.Append(Form).Concat(Held))
        {
            var held = Held.Contains(section);
            if (!held && payload[section] is not (null or JsonObject)) problems.Add(new("/" + section, "wrong-type", "Def_Err_Type", $"{section} holds its pages or forms by key."));
            foreach (var (key, entry) in Entries(payload[section]).Where(e => !held || IsShort(section, e.Value) && !string.IsNullOrWhiteSpace(e.Key)))
            {
                var at = DefinitionSections.PlaceOf(section, key);
                List<SectionedDefinition> given;
                try { given = new Entry(fields, payload, key, at).Give(section, entry); }
                catch (FormatException e) { problems.Add(new(at, "wrong-type", "Def_Err_Type", e.Message)); continue; }
                foreach (var definition in given) yield return definition;
            }
        }
    }

    /// <summary>The addresses of the pages a container holds, as members or as entries.</summary>
    public static IReadOnlyList<string> Pages(string kind, JsonObject payload)
        => (payload["pages"] as JsonObject ?? new JsonObject()).Select(p => p.Key).Concat(Layouts.Keys.Where(s => Is(kind, s)).SelectMany(s => Entries(payload[s]).Where(e => !IsTable(e.Value)).Select(e => e.Key))).ToList();

    /// <summary>What a section holds besides its entries (<c>list.page</c>, <c>detail.page</c>): part of the head of the model. Null when there is nothing.</summary>
    public static JsonObject? Addresses(JsonNode? section)
    {
        var rest = (section as JsonObject ?? new JsonObject()).Where(e => e.Value is not (null or JsonObject)).Select(e => KeyValuePair.Create(e.Key, e.Value?.DeepClone())).ToList();
        return rest.Count == 0 ? null : new(rest);
    }

    /// <summary>
    /// Writes what the entry that gives (<paramref name="kind"/>, <paramref name="key"/>) holds as members of the model and takes the entry away; nothing when no entry gives it. The engines are
    /// served the same definitions as before, each now with a place of its own; an entry that took names from its rows (the details page of a list), or a source that is like one of its sources, is written out with it.
    /// </summary>
    public static void Unfold(JsonObject payload, string kind, string key)
    {
        var given = Read(payload, []).ToLookup(d => d.Pointer);
        if (given.FirstOrDefault(g => g.Any(d => d.Kind == kind && d.Key == key)) is not { } wanted) return;
        var done = new HashSet<string>(StringComparer.Ordinal);
        for (var next = new List<IGrouping<string, SectionedDefinition>> { wanted }; next.Count > 0;)
        {
            foreach (var entry in next)
            {
                WriteOut(payload, entry);
                done.Add(entry.Key);
            }
            var left = Read(payload, []).ToLookup(d => d.Pointer);
            next = given.Where(g => !done.Contains(g.Key) && !g.SequenceEqual(left[g.Key])).ToList();
        }
    }

    private static void WriteOut(JsonObject payload, IEnumerable<SectionedDefinition> given)
    {
        var place = DefinitionSections.Parts(given.First().Pointer);
        foreach (var d in given)
        {
            var section = DefinitionSections.MemberSection(d.Kind);
            if (payload[section] is not JsonObject members) payload[section] = members = new JsonObject();
            members[d.Key] = d.Entry();
        }
        var entries = (JsonObject)payload[place[0]]!;
        if (IsShort(place[0], entries[place[1]]) || !Held.Contains(place[0])) entries.Remove(place[1]);   // a short member was replaced by the long one above
        if (entries.Count == 0) payload.Remove(place[0]);
    }

    /// <summary>The provider of a source as it is written: one that names none works its <c>stages</c> out, counts its <c>measures</c>, or gives the rows of a model (SCRUM-1446).</summary>
    public static string ProviderOf(JsonObject written)
    {
        var given = written["parameters"] as JsonObject ?? written;
        return Lines.Str(written["provider"]) ?? (given["stages"] is not null ? "rows-pipeline" : given["measures"] is not null ? "record-aggregate" : "record");
    }

    /// <summary>Every source a container writes short, by key: an entry of <c>sources</c>, or <c>rows</c> and <c>reads</c> of an entry.</summary>
    public static IEnumerable<(string Key, JsonObject Written)> WrittenSources(JsonObject payload)
    {
        foreach (var (key, source) in Entries(payload[Sources]))
            if (IsShort(Sources, source)) yield return (key, source);
        foreach (var (key, entry) in Layouts.Keys.Concat([Form, PageSection, Forms]).SelectMany(s => Entries(payload[s])).Where(e => !e.Value.ContainsKey("payload")))
        {
            if (entry["rows"] is JsonObject rows) yield return (RowsKey(key, entry), rows);
            foreach (var (name, read) in Entries(entry["reads"])) yield return (name, read);
        }
    }

    // the key of the source of the rows: its own, else that of the table, or of the page with -grid
    private static string RowsKey(string key, JsonObject entry) => Lines.Str((entry["rows"] as JsonObject)?["key"]) ?? (IsTable(entry) ? key : OwnOf(key) + "-grid");

    private static string OwnOf(string key) => key.Length > Lines.DetailsSuffix.Length && key.EndsWith(Lines.DetailsSuffix, StringComparison.Ordinal) ? key[..^Lines.DetailsSuffix.Length] : key;

    // one entry being read
    private sealed class Entry(Lines fields, JsonObject payload, string key, string at)
    {
        private readonly List<SectionedDefinition> _given = [];
        private readonly string _own = OwnOf(key);
        private readonly Dictionary<string, string> _filled = new(StringComparer.Ordinal);   // the fields of the model a form fills, each with the name of its form field
        private IReadOnlyDictionary<string, string> _names = new Dictionary<string, string>();

        public List<SectionedDefinition> Give(string section, JsonObject entry)
        {
            _names = Names(entry);
            var page = section is not (Form or Forms);
            var saves = new List<(string Key, JsonObject Written)>();
            var document = section == Sources ? Source(entry) : section == Actions ? Action(entry) : !page ? FormOf(entry, saves) : IsTable(entry) ? TableOf(entry) : Page(Layouts.GetValueOrDefault(section), entry);
            var title = page ? entry["title"] : entry["name"] ?? document["title"] ?? (document["modes"] as JsonObject)?.Select(m => (m.Value as JsonObject)?["title"]).FirstOrDefault(t => t is not null);
            // SCRUM-1443: a page, a source and an action without a title have that of the container
            if (title is not JsonObject && (title is not null || !page || IsTable(entry))) throw new FormatException(page ? "title is required as a text in fa and en." : "A form has a title, or a name, as a text in fa and en.");
            Add(KindOf(section, entry), key, entry, document, title);
            if (section is Sources or Actions) return _given;
            foreach (var (action, written) in saves) Add("action", action, written, Action(written, _filled), title);
            if (entry["rows"] is JsonObject rows) Add("data-source", RowsKey(key, entry), rows, Source(rows), title);
            foreach (var (name, read) in Entries(entry["reads"])) Add("data-source", name, read, Source(read), title);
            foreach (var (name, action) in Entries(entry["actions"])) Add("action", name, action, Action(action), title);
            return _given;
        }

        // a definition the entry gives, with the title of the entry unless it has its own; without a description it is described by its title, null leaves it out
        private void Add(string kind, string name, JsonObject written, JsonObject document, JsonNode? fallback)
        {
            var title = (kind is "page" or "form" or TableKind ? null : written["title"]) ?? fallback;
            var description = written.ContainsKey("description") ? written["description"] : title;
            var version = written["version"] is JsonValue v && v.TryGetValue<int>(out var n) ? n : 1;
            _given.Add(new(kind, name, document.ToJsonString(), title?.ToJsonString(), description?.ToJsonString(), version, at));
        }

        private JsonObject Page(string? layout, JsonObject entry)
        {
            var page = Lines.Over(new() { ["layout"] = layout, ["route"] = key }, entry.Where(p => !PageOwn.Contains(p.Key)));
            if (entry["details"] is JsonObject block && !block.ContainsKey("payload")) page["details"] = Details(layout, block);
            var parts = Whole(entry["parts"]);
            if (entry["columns"] is not { } columns) page["args"] = entry["args"]?.DeepClone();
            else if (PartsOf(parts).FirstOrDefault(p => p.ContainsKey(List)) is { } place) Put(place, ListArgs(entry, columns, place));
            else (page["template"], page["args"]) = ("entity-list", ListArgs(entry, columns, null));
            if (page["args"] is null) page.Remove("args");
            else if (page["args"] is JsonObject args && args["fields"] is JsonArray labelled) args["fields"] = Lines.Lines(labelled, n => fields.Labelled(n, _names), "key");
            if (entry["record"] is { } shown) page["regions"] = RecordRegions(Lines.Lines(shown, n => fields.DetailField(n, _names), "key"));
            else if (parts is not null) page["regions"] = Shown(parts);
            return page;
        }

        // the details page of a page, written as an entry too
        private JsonObject Details(string? layout, JsonObject block)
        {
            var inner = new Entry(fields, payload, key + Lines.DetailsSuffix, at);
            inner._names = inner.Names(block);
            return Lines.Over(new() { ["description"] = block["title"]?.DeepClone() }, block.Where(p => p.Key is "title" or "description").Append(KeyValuePair.Create("payload", (JsonNode?)inner.Page(layout, block))));
        }

        // the regions with their short parts written out
        private static JsonNode? Whole(JsonNode? regions)
            => PartLikes.Whole(regions) is not JsonObject named ? regions?.DeepClone()
                : new JsonObject(named.Select(r => KeyValuePair.Create(r.Key, r.Value is JsonArray parts ? new JsonArray(parts.SelectMany(WholePart).ToArray()) : r.Value?.DeepClone())));

        private static IEnumerable<JsonNode?> WholePart(JsonNode? written)
        {
            if (written is not JsonObject part || part.ContainsKey("component") || !(part[Blocks] is JsonArray || part[Tiles] is JsonArray)) return [PartShapes.Whole(written)];
            if (part[Blocks] is { } blocks)
                return [Lines.Over(new() { ["component"] = "content-blocks", ["inputs"] = new JsonObject { ["id"] = part["id"]?.DeepClone(), [Blocks] = blocks.DeepClone() } }, part.Where(p => p.Key != Blocks))];
            return ((JsonArray)part[Tiles]!).OfType<JsonObject>().Select(tile => (JsonNode?)Lines.Over(new()
            {
                ["component"] = "kpi-tile",
                ["inputs"] = new JsonObject(tile.Where(p => !PartOwn.Contains(p.Key) && p.Key != "value").Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone()))),
                ["bindings"] = new JsonObject
                {
                    ["record"] = new JsonObject { ["source"] = part["source"]?.DeepClone(), ["first"] = true, ["map"] = new JsonObject { ["value"] = tile["value"]?.DeepClone() } },
                },
            }, part.Where(p => p.Key is not (Tiles or "source")).Concat(tile.Where(p => PartOwn.Contains(p.Key)))));
        }

        // a list that is no page: a component the pages name, with what they ask of its rows
        private JsonObject TableOf(JsonObject entry)
        {
            var shown = Lines.Str(entry[Table]);
            var list = ListArgs(entry, entry["columns"] ?? new JsonArray(), new() { [List] = shown });
            list["url"] = Lines.Str(list["url"]) + "${" + Asked + "}";
            var settings = Lines.Over(shown == "data-grid" ? new() { ["variant"] = "embedded", ["density"] = "compact" } : [], entry["settings"] as JsonObject ?? []);
            var part = new JsonObject { ["id"] = Table, ["component"] = shown, ["inputs"] = list };
            if (settings.Count > 0) part["settings"] = settings;
            return new() { ["parameters"] = new JsonObject { [Asked] = new JsonObject { ["type"] = "string" } }, ["instances"] = new JsonArray(part) };
        }

        private static IEnumerable<JsonObject> PartsOf(JsonNode? regions) => (regions as JsonObject ?? new JsonObject()).Select(r => r.Value).OfType<JsonArray>().SelectMany(r => r).OfType<JsonObject>();

        // the part that says where the list stands becomes the component it names, with the list
        private static void Put(JsonObject place, JsonObject list)
        {
            place["component"] = place[List]?.DeepClone();
            place["inputs"] = list;
            place.Remove(List);
        }

        // the regions of a page; the fields of a record-view, the filters and the columns of a table are lines too
        private JsonNode Shown(JsonNode regions)
        {
            foreach (var part in PartsOf(regions))
                if (part["inputs"] is JsonObject inputs) WriteLines(Lines.Str(part["component"]), inputs);
            return regions;
        }

        private void WriteLines(string? component, JsonObject inputs)
        {
            if (inputs["columns"] is JsonArray columns)
            {
                var names = fields.NamesOfOwn(AskedAt(Lines.Str(inputs["url"])));
                inputs["columns"] = new JsonArray(columns.Select(c => fields.PartColumn(c, names)).ToArray());
            }
            if (inputs["fields"] is not JsonArray shown) return;
            if (component == "record-view") inputs["fields"] = Lines.Lines(shown, n => fields.DetailField(n, _names), "key");
            if (component != "page-filters") return;
            var filters = Lines.Lines(shown, Lines.Filter, "name");
            foreach (var filter in filters) StandardTexts.WriteValues(filter?["options"], "label");
            inputs["fields"] = filters;
        }

        // what the source of an address asks when the container holds it: a member, or the rows and reads of an entry
        private JsonObject? AskedAt(string? url)
        {
            if (url?.StartsWith("/d/", StringComparison.Ordinal) != true) return null;
            var source = url[3..].Split('?', '$', '/')[0];
            if ((payload[Sources] as JsonObject)?[source] is JsonObject member) return (member["payload"] as JsonObject ?? Source(member))["parameters"] as JsonObject;
            var written = WrittenSources(payload).FirstOrDefault(s => s.Key == source).Written;
            return written is null ? null : Source(written)["parameters"] as JsonObject;
        }

        private JsonObject ListArgs(JsonObject entry, JsonNode written, JsonObject? place)
        {
            var columns = Lines.Lines(written, n => fields.ListColumn(n, _names, entry["width"]), "key");
            if (entry["buttons"] is { } buttons)
                columns.Add((JsonNode)new JsonObject
                {
                    ["key"] = "_actions", ["type"] = "actions", ["width"] = entry["buttonsWidth"]?.DeepClone() ?? 260, ["sortable"] = false, ["filterable"] = false,
                    ["actions"] = Lines.Lines(buttons, n => Lines.Button(n, key), "key"),
                });
            var args = new JsonObject { ["url"] = "/d/" + (Lines.Str((entry["rows"] as JsonObject)?["key"]) ?? key + (IsTable(entry) ? "" : "-grid")), ["columns"] = columns };
            if (place?["id"] is { } id) args["id"] = id.DeepClone();
            if (Lines.Str(place?[List]) == Titled) (args["title"], args["density"]) = (entry["title"]?.DeepClone(), "compact");
            if (place is null || Lines.Str(place[List]) == ListPage) (args["viewsKey"], args["variant"], args["fit"], args["density"]) = (key, "minimal", "viewport", "compact");
            if (entry["new"] is { } label) (args["newUrl"], args["newLabel"]) = ("/f/" + key, label.DeepClone());
            return Lines.Over(args, entry["args"] as JsonObject ?? new JsonObject());
        }

        // the record of a row of the list, with edit and back to the list
        private JsonObject RecordRegions(JsonArray shown) => new()
        {
            ["content"] = new JsonArray(
                new JsonObject
                {
                    ["id"] = "record", ["component"] = "record-view", ["inputs"] = new JsonObject { ["id"] = _own + "-record", ["fields"] = shown },
                    ["bindings"] = new JsonObject { ["record"] = new JsonObject { ["source"] = $"/d/{_own}-grid", ["idField"] = "id", ["id"] = "{{params.id}}" } },
                },
                new JsonObject
                {
                    ["id"] = "actions", ["component"] = "content-blocks",
                    ["inputs"] = new JsonObject { ["id"] = "actions", ["blocks"] = new JsonArray(Link($"/f/{_own}/{{{{params.id}}}}", "ویرایش", "Edit"), Link("/p/" + _own, "بازگشت به فهرست", "Back to the list")) },
                }),
        };

        private static JsonObject Link(string address, string fa, string en) => new() { ["type"] = "link", ["href"] = address, ["text"] = Lines.Text(fa, en) };

        private JsonObject FormOf(JsonObject entry, List<(string Key, JsonObject Written)> saves)
        {
            var form = Lines.Over(new() { ["id"] = key, ["columns"] = 2 }, entry.Where(p => !FormOwn.Contains(p.Key)));
            JsonObject Save(IEnumerable<KeyValuePair<string, JsonNode?>> written, string action, JsonNode? save)
            {
                var block = Lines.Over(new() { ["actionKey"] = action }, written.Where(p => p.Key != "save"));
                if (save is JsonObject own) saves.Add((Lines.Str(block["actionKey"]) ?? action, own));
                return block;
            }
            if (Modes.Any(entry.ContainsKey))
            {
                var modes = new JsonObject();
                foreach (var mode in Modes.Where(entry.ContainsKey))
                    modes[mode] = entry[mode] is JsonObject written ? Save(written, $"{key}-{mode}", written["save"]) : entry[mode]?.DeepClone();
                form["modes"] = modes;
            }
            else if (Save(entry.Where(p => p.Key == "actionKey"), key, entry["save"])["actionKey"] is { } action) form["actionKey"] = action.DeepClone();
            if (entry["fields"] is not JsonArray lines) throw new FormatException("The fields of a form are a list of names or objects with 'name' or 'field'.");
            var shown = lines.Select(l => fields.FormLine(l, entry["requiredText"] as JsonObject)).ToList();
            foreach (var (line, given) in lines.Zip(shown))
                if (Lines.Str((line as JsonObject)?[Lines.Fills]) is { } slug && Lines.Str(given["name"]) is { } name) _filled[slug] = name;
            form["fields"] = new JsonArray(shown.ToArray<JsonNode?>());
            return form;
        }

        // the names a page may show besides the fields: those its own rows give, else the rows of its list
        private IReadOnlyDictionary<string, string> Names(JsonObject entry)
            => (entry["rows"] ?? ((payload[List] as JsonObject)?[_own] as JsonObject)?["rows"]) is JsonObject rows && Source(rows)["parameters"] is JsonObject asked ? Lines.NamesOf(asked)
                : new Dictionary<string, string>();

        private JsonObject Source(JsonObject written)
        {
            written = SourceLikes.Whole(written, payload);
            var source = Lines.Over(new() { ["kind"] = "grid", ["provider"] = ProviderOf(written) }, Written(written, "source"));
            var parameters = Parameters(written, RowsOwn);
            if (parameters["lookups"] is JsonObject texts)
                parameters["lookups"] = new JsonArray(texts.Select(t => (JsonNode?)Lookup(t.Key, Lines.Str(t.Value))).ToArray());
            parameters = Lines.Over(fields.Asked(Lines.Str(source["provider"])), parameters);
            if (parameters.Count > 0) source["parameters"] = parameters;
            return source;
        }

        // "unitName": "unitId.title": the text of a lookup, by the field that points and the field it shows
        private static JsonObject Lookup(string name, string? path)
            => path?.IndexOf('.', StringComparison.Ordinal) is { } dot and > 0 ? new() { ["name"] = name, ["field"] = path[..dot], ["label"] = path[(dot + 1)..] }
                : throw new FormatException($"The lookup '{name}' is \"field.label\".");

        private JsonObject Action(JsonObject written, IReadOnlyDictionary<string, string>? filled = null)
        {
            var parameters = Parameters(written, ActionOwn);
            var handler = Lines.Str(written["handler"]) ?? (parameters.ContainsKey("steps") ? "action.steps" : null);
            var action = Lines.Over(new() { ["kind"] = handler is null ? "convention" : "handler", ["handler"] = handler }, Written(written, "action").Where(p => p.Key != "handler"));
            if (handler?.StartsWith("record.", StringComparison.Ordinal) == true) parameters = Lines.Over(fields.Named(), parameters);
            if (handler == "file.export" && parameters["columns"] is JsonArray columns) parameters["columns"] = Lines.Lines(columns, n => fields.ExportColumn(n, _names), "field");
            if (parameters["map"] is JsonArray same)
                parameters["map"] = new JsonObject(same.Select(n => Lines.Str(n) ?? throw new FormatException("map is a list of names, or an object.")).Distinct().Select(n => KeyValuePair.Create(n, (JsonNode?)n)));
            if (parameters["steps"] is JsonArray steps) parameters["steps"] = new JsonArray(steps.Select(s => Step(s, filled)).ToArray());
            if (parameters.Count > 0) action["parameters"] = parameters;
            return action;
        }

        // a step on the rows of the model names no model; the fields in "writes" take the values of the form fields that fill them, and "map" and "values" say what differs
        private JsonNode? Step(JsonNode? written, IReadOnlyDictionary<string, string>? filled)
        {
            if (written is not JsonObject step) return written?.DeepClone();
            var onRows = OnRows.Contains(Lines.Str(step["handler"])) && fields.Named().Count > 0;
            if (!onRows && step[Writes] is null) return step.DeepClone();
            var whole = Lines.Over([], step.Where(p => p.Key != Writes));
            var parameters = Lines.Over(onRows ? fields.Named() : [], step["parameters"] as JsonObject ?? []);
            if (step[Writes] is { } writes)
            {
                var names = (writes as JsonArray)?.Select(Lines.Str).OfType<string>().ToDictionary(slug => filled?.GetValueOrDefault(slug) ?? fields.Filled(slug)) ?? throw new FormatException("writes is a list of fields of the model.");
                parameters["map"] = Laid(names.Select(n => KeyValuePair.Create(n.Key, (JsonNode?)n.Value)), parameters["map"]);
                whole["values"] = Laid(names.Select(n => KeyValuePair.Create(n.Key, (JsonNode?)("field:" + n.Key))), step["values"]);
            }
            whole["parameters"] = parameters;
            return whole;
        }

        private static JsonObject Laid(IEnumerable<KeyValuePair<string, JsonNode?>> defaults, JsonNode? written)
        {
            var all = new JsonObject(defaults);
            foreach (var (name, value) in written as JsonObject ?? new JsonObject()) all[name] = value?.DeepClone();
            return all;
        }

        // the properties of the document itself
        private static IEnumerable<KeyValuePair<string, JsonNode?>> Written(JsonObject written, string document) => written.Where(p => p.Key != "parameters" && CatalogInputs.Of(document).Contains(p.Key));

        // everything that is not a property of the document itself is a parameter; "parameters" holds them when a name would be read twice
        private static JsonObject Parameters(JsonObject written, CatalogInputs own)
            => written["parameters"] is JsonObject whole ? (JsonObject)whole.DeepClone() : new(written.Where(p => !own.Contains(p.Key)).Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone())));
    }
}
