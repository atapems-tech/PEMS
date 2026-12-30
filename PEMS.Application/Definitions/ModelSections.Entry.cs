using System.Text.Json.Nodes;
using Lines = PEMS.Application.Definitions.ModelFieldLines;

namespace PEMS.Application.Definitions;

/// <summary>One entry of a section and the documents it gives.</summary>
public static partial class ModelSections
{
    // one entry being read; the screens at the slug address of the model (ModelArrangements) read their lists and forms with it too
    internal sealed class Entry(Lines fields, JsonObject payload, string key, string at, ModelPlaces? atModel = null)
    {
        private readonly ModelPlaces _places = atModel ?? ModelPlaces.OfPage(key);
        private readonly List<SectionedDefinition> _given = [];
        // the list a page of details belongs to, and the record its address names
        private readonly ModelPlaces _list = ModelPlaces.OfPage(OwnOf(key));
        private const string ShownRecord = "{{params.id}}";
        // the fields of the model the form asks
        private readonly List<AskedField> _asked = [];
        private IReadOnlyDictionary<string, string> _names = new Dictionary<string, string>();

        public List<SectionedDefinition> Give(string section, JsonObject entry)
        {
            _names = Names(entry);
            var page = section is not (Form or Forms);
            var saves = new List<(string Key, JsonObject Written, JsonObject? Differs)>();
            var document = section == Sources ? Source(entry) : section == Actions ? Action(entry) : !page ? FormOf(entry, saves) : IsTable(entry)
                ? TableOf(entry) : Page(Layouts.GetValueOrDefault(section), entry);
            var title = page ? entry["title"] : entry["name"] ?? document["title"]
                ?? (document["modes"] as JsonObject)?.Select(m => (m.Value as JsonObject)?["title"]).FirstOrDefault(t => t is not null);
            // a page, a source and an action without a title have that of the container
            if (title is not JsonObject && (title is not null || !page || IsTable(entry)))
                throw new FormatException(page ? "title is required as a text in fa and en." : "A form has a title, or a name, as a text in fa and en.");
            Add(KindOf(section, entry), key, entry, document, title);
            if (section is Sources or Actions) return _given;
            foreach (var (action, written, differs) in saves) Add("action", action, written, Action(written, AskedField.In(_asked, differs)), title);
            if (entry["rows"] is JsonObject rows) Add("data-source", RowsKey(key, entry), rows, Source(rows), title);
            foreach (var (name, read) in Entries(entry["reads"])) Add("data-source", name, read, Source(read), title);
            return ActionsOf(entry, title);
        }

        /// <summary>The actions written in the entry, after what it has given.</summary>
        public List<SectionedDefinition> ActionsOf(JsonObject entry, JsonNode? title)
        {
            foreach (var (name, action) in Entries(entry["actions"])) Add("action", name, action, Action(action), title);
            return _given;
        }

        /// <summary>What the list of the model is given at its slug address.</summary>
        public JsonObject ListOf(JsonObject entry)
        {
            _names = fields.LabelNames;
            return ListArgs(entry, entry["columns"], null);
        }

        // A definition the entry gives, with the title of the entry unless it has its own; without a description it is described by its title, null leaves it
        // out
        private void Add(string kind, string name, JsonObject written, JsonObject document, JsonNode? fallback)
        {
            var title = (kind is "page" or "form" or TableKind ? null : written["title"]) ?? fallback;
            var description = written.ContainsKey("description") ? written["description"] : title;
            var version = WholeNumber(written["version"]) ?? 1;
            _given.Add(new(kind, name, document.ToJsonString(), title?.ToJsonString(), description?.ToJsonString(), version, at));
        }

        private JsonObject Page(string? layout, JsonObject entry)
        {
            var page = Lines.Over(new() { ["layout"] = layout }, entry.Where(p => !PageOwn.Contains(p.Key)));
            if (entry["details"] is JsonObject block && !block.ContainsKey("payload")) page["details"] = Details(layout, block);
            var parts = Whole(entry["parts"]);
            if (entry["columns"] is not { } columns) page["args"] = entry["args"]?.DeepClone();
            else if (PartsOf(parts).FirstOrDefault(p => p.ContainsKey(List)) is { } place) Put(place, ListArgs(entry, columns, place));
            else (page["template"], page["args"]) = ("entity-list", ListArgs(entry, columns, null));
            if (page["args"] is null) page.Remove("args");
            else if (page["args"] is JsonObject args && args["fields"] is JsonArray labelled)
                args["fields"] = Lines.Lines(labelled, n => fields.Labelled(n, _names), "key");
            if (entry["record"] is { } shown) page["regions"] = RecordRegions(Lines.Lines(shown, n => fields.DetailField(n, _names), "key"));
            else if (parts is not null) page["regions"] = Shown(parts);
            return page;
        }

        // the details page of a page, written as an entry too
        private JsonObject Details(string? layout, JsonObject block)
        {
            var inner = new Entry(fields, payload, key + Lines.DetailsSuffix, at);
            inner._names = inner.Names(block);
            return Lines.Over(new() { ["description"] = block["title"]?.DeepClone() },
                block.Where(p => p.Key is "title" or "description").Append(KeyValuePair.Create("payload", (JsonNode?)inner.Page(layout, block))));
        }

        // the regions with their short parts written out
        private static JsonNode? Whole(JsonNode? regions)
            => (regions is null ? null : FilteredParts.Whole(regions)) is not JsonObject named ? regions?.DeepClone()
                : new JsonObject(named.Select(r => KeyValuePair.Create(r.Key, r.Value is JsonArray parts ? new JsonArray(parts.SelectMany(WholePart).ToArray())
                    : r.Value?.DeepClone())));

        private static IEnumerable<JsonNode?> WholePart(JsonNode? written)
        {
            if (written is not JsonObject part || part.ContainsKey("component") || !(part[Blocks] is JsonArray || part[Tiles] is JsonArray))
                return [PartShapes.Whole(written)];
            if (part[Blocks] is { } blocks)
                return [Lines.Over(new() { ["component"] = "content-blocks",
                    ["inputs"] = new JsonObject { ["id"] = part["id"]?.DeepClone(), [Blocks] = blocks.DeepClone() } }, part.Where(p => p.Key != Blocks))];
            return ((JsonArray)part[Tiles]!).OfType<JsonObject>().Select(tile => (JsonNode?)Lines.Over(new()
            {
                ["component"] = "kpi-tile",
                ["inputs"] = new JsonObject(tile.Where(p => !PartOwn.Contains(p.Key) && p.Key != "value")
                    .Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone()))),
                ["bindings"] = new JsonObject
                {
                    ["record"] = new JsonObject { ["source"] = part["source"]?.DeepClone(), ["first"] = true,
                        ["map"] = new JsonObject { ["value"] = tile["value"]?.DeepClone() } },
                },
            }, part.Where(p => p.Key is not (Tiles or "source")).Concat(tile.Where(p => PartOwn.Contains(p.Key)))));
        }

        // a list that is no page: a component the pages name, with what they ask of its rows
        private JsonObject TableOf(JsonObject entry)
        {
            var shown = Word(entry[Table]);
            var list = ListArgs(entry, entry["columns"] ?? new JsonArray(), new() { [List] = shown });
            list["url"] = Word(list["url"]) + "${" + Asked + "}";
            var settings = Lines.Over([], entry["settings"] as JsonObject ?? []);
            var part = new JsonObject { ["id"] = Table, ["component"] = shown, ["inputs"] = list };
            if (settings.Count > 0) part["settings"] = settings;
            return new() { ["parameters"] = new JsonObject { [Asked] = new JsonObject { ["type"] = "string" } }, ["instances"] = new JsonArray(part) };
        }

        private static IEnumerable<JsonObject> PartsOf(JsonNode? regions)
            => (regions as JsonObject ?? new JsonObject()).Select(r => r.Value).OfType<JsonArray>().SelectMany(r => r).OfType<JsonObject>();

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
                if (part["inputs"] is JsonObject inputs) WriteLines(part, inputs);
            return regions;
        }

        private void WriteLines(JsonObject part, JsonObject inputs)
        {
            var component = Word(part["component"]);
            if (inputs["columns"] is JsonArray columns)
            {
                var names = fields.NamesOfOwn(AskedAt(Word(inputs["url"])));
                inputs["columns"] = new JsonArray(columns.Select(c => fields.PartColumn(c, names)).ToArray());
            }
            if (inputs["fields"] is not JsonArray shown) return;
            if (component == "record-view")
            {
                var names = NamesOf(((part["bindings"] as JsonObject)?["record"] as JsonObject)?["source"]);
                inputs["fields"] = Lines.Lines(shown, n => fields.DetailField(n, names), "key");
                foreach (var badge in (inputs["hero"]?["badges"] as JsonArray ?? []).OfType<JsonObject>())
                    if (!badge.ContainsKey("labels") && fields.ChoicesOf(Word(badge["key"]), names) is { } titles) badge["labels"] = titles;
            }
            if (component != "page-filters") return;
            var filters = Lines.Lines(shown, fields.Filter, "name");
            foreach (var filter in filters) StandardTexts.WriteValues(filter?["options"], "label");
            inputs["fields"] = filters;
        }

        // the names a record shows: the second names of the fields of its own rows, when they are rows of the model, before those of the page
        private IReadOnlyDictionary<string, string> NamesOf(JsonNode? source)
        {
            if (AskedAt(Word(source)) is not { } asked || fields.NamesOfOwn(asked) is null || asked["as"] is not JsonObject second) return _names;
            var names = new Dictionary<string, string>(_names, StringComparer.Ordinal);
            foreach (var (name, field) in second)
                if (Word(field) is { } of) names[name] = of;
            return names;
        }

        // what the source of an address asks when the container holds it: a member, or the rows and reads of an entry
        private JsonObject? AskedAt(string? url)
        {
            if (url?.StartsWith("/d/", StringComparison.Ordinal) != true) return null;
            var source = url[3..].Split('?', '$', '/')[0];
            if ((payload[Sources] as JsonObject)?[source] is JsonObject member)
                return (member["payload"] as JsonObject ?? Source(member))["parameters"] as JsonObject;
            var written = WrittenSources(payload).FirstOrDefault(s => s.Key == source).Written;
            return written is null ? null : Source(written)["parameters"] as JsonObject;
        }

        private JsonObject ListArgs(JsonObject entry, JsonNode? written, JsonObject? place)
        {
            var columns = Lines.Lines(written, n => fields.ListColumn(n, _names, entry["width"]), "key");
            if (entry["buttons"] is { } buttons)
                columns.Add((JsonNode)Lines.ButtonsColumn(entry["buttonsWidth"] ?? _places.ButtonsWidth, Lines.Lines(buttons, _places.Written, "key")));
            var args = _places.ListOf(columns, entry["new"]);
            if ((Word((entry["rows"] as JsonObject)?["key"]) ?? (IsTable(entry) ? key : null)) is { } rows) args["url"] = "/d/" + rows;
            if (place?["id"] is { } id) args["id"] = id.DeepClone();
            if (Word(place?[List]) == Titled) args["title"] = entry["title"]?.DeepClone();
            if (place is not null && Word(place[List]) != ListPage) args.Remove("viewsKey");
            return Lines.Over(args, entry["args"] as JsonObject ?? new JsonObject());
        }

        // the record of a row of the list, with edit and back to the list
        private JsonObject RecordRegions(JsonArray shown) => new()
        {
            ["content"] = new JsonArray(
                new JsonObject
                {
                    ["id"] = "record", ["component"] = "record-view", ["inputs"] = new JsonObject { ["id"] = _list.Key + "-record", ["fields"] = shown },
                    ["bindings"] = new JsonObject { ["record"] = new JsonObject { ["source"] = _list.Rows, ["idField"] = "id", ["id"] = ShownRecord } },
                },
                new JsonObject
                {
                    ["id"] = "actions", ["component"] = "content-blocks",
                    ["inputs"] = new JsonObject { ["id"] = "actions",
                        ["blocks"] = new JsonArray(Link(_list.EditOf(ShownRecord), Shipped("page.edit")), Link(_list.List, Shipped("page.backToList"))) },
                }),
        };

        private static JsonObject Link(string address, JsonObject text) => new() { ["type"] = "link", ["href"] = address, ["text"] = text };

        // the page of one record: the first of the section detail (an entry under the key of the model is a screen)
        private string? RecordPage => Entries(payload["detail"])
            .FirstOrDefault(e => !IsTable(e.Value) && !e.Key.StartsWith(fields.Model + ".", StringComparison.Ordinal)).Key;

        // at the slug address of the model a form opens in a dialog, and a way without a save of its own has the save of the model
        private JsonObject FormOf(JsonObject said, List<(string Key, JsonObject Written, JsonObject? Differs)> saves)
        {
            var entry = FormSteps.Whole(said, fields, RecordPage);
            var form = Lines.Over(_places.OfModel ? new() { ["openIn"] = "dialog", ["columns"] = 2 } : new() { ["id"] = key, ["columns"] = 2 },
                entry.Where(p => !FormOwn.Contains(p.Key)));
            JsonObject Save(IEnumerable<KeyValuePair<string, JsonNode?>> written, string action, JsonNode? save, JsonNode? differs = null)
            {
                var usual = _places.OfModel && save is null ? _places.Named + "save" : action;
                var block = Lines.Over(new() { ["actionKey"] = usual }, written.Where(p => p.Key != "save"));
                if (save is JsonObject own) saves.Add((Word(block["actionKey"]) ?? action, own, differs as JsonObject));
                return block;
            }
            if (Modes.Any(entry.ContainsKey))
            {
                var modes = new JsonObject();
                foreach (var mode in Modes.Where(entry.ContainsKey))
                    modes[mode] = entry[mode] is JsonObject written
                        ? Save(written, _places.Named + mode, written["save"], written["fields"]) : entry[mode]?.DeepClone();
                form["modes"] = modes;
            }
            else if (Save(entry.Where(p => p.Key == "actionKey"), key, entry["save"])["actionKey"] is { } action) form["actionKey"] = action.DeepClone();
            var carried = FormSteps.Carried(said, fields);
            if ((entry["fields"] ?? (carried.Count == 0 ? null : new JsonArray())) is not JsonArray lines)
                throw new FormatException("The fields of a form are a list of names or objects with 'name' or 'field'.");
            var shown = lines.Select(l => fields.FormLine(l, entry["requiredText"] as JsonObject, _places.OfModel)).ToList();
            var narrow = WholeNumber(form["columns"]) < 2;   // a wide field takes the one column
            foreach (var (line, given) in lines.Zip(shown))
            {
                if (narrow && (line as JsonObject)?["span"] is null) given.Remove("span");
                if (Word(given["name"]) is { } name && fields.FieldOf(line) is { } slug) _asked.Add(new(name, slug, On(given["readOnly"])));
            }
            var left = carried.Where(record => shown.All(line => Word(line["name"]) != record.Name)).ToList();
            _asked.AddRange(left.Where(record => record.Field is not null).Select(record => new AskedField(record.Name, record.Field!, false)));
            form["fields"] = new JsonArray([.. left.Select(record => Lines.RecordLine(record.Name)), .. shown]);
            return form;
        }

        // the names a page may show besides the fields: those its own rows give, else the rows of its list
        private IReadOnlyDictionary<string, string> Names(JsonObject entry)
            => (entry["rows"] ?? ((payload[List] as JsonObject)?[_list.Key] as JsonObject)?["rows"]) is JsonObject rows
                && Source(rows)["parameters"] is JsonObject asked ? Lines.NamesOf(asked)
                : new Dictionary<string, string>();

        private JsonObject Source(JsonObject written)
        {
            var source = Lines.Over(new() { ["kind"] = "grid", ["provider"] = ProviderOf(written) }, Written(written, "source"));
            var parameters = Parameters(written, RowsOwn);
            if (On(written["opensRows"]))
                parameters["permission"] = written["permission"]?.DeepClone() ?? throw new FormatException("opensRows stands beside permission.");
            if (parameters["lookups"] is JsonObject texts)
                parameters["lookups"] = new JsonArray(texts.Select(t => (JsonNode?)Lookup(t.Key, t.Value)).ToArray());
            parameters = Lines.Over(fields.Asked(Word(source["provider"])), parameters);
            fields.WriteNames(parameters, Word(source["provider"]));
            if (parameters.Count > 0) source["parameters"] = parameters;
            return source;
        }

        // "unitName": "unitId.title": the text of a lookup, by the field that points and the field it shows; an object says more
        private static JsonObject Lookup(string name, JsonNode? said)
            => said is JsonObject more ? Lines.Over(new() { ["name"] = name }, more)
                : Word(said) is { } path && path.IndexOf('.', StringComparison.Ordinal) is { } dot and > 0
                ? new() { ["name"] = name, ["field"] = path[..dot], ["label"] = path[(dot + 1)..] }
                : throw new FormatException($"The lookup '{name}' is \"field.label\".");

        private JsonObject Action(JsonObject said, IReadOnlyList<AskedField>? asked = null)
        {
            var written = FormSteps.WholeAction(said, fields);
            var parameters = Parameters(written, ActionOwn);
            var handler = Word(written["handler"]) ?? (parameters.ContainsKey("steps") ? "action.steps" : null);
            var action = Lines.Over(new() { ["kind"] = handler is null ? "convention" : "handler", ["handler"] = handler },
                Written(written, "action").Where(p => p.Key != "handler"));
            if (handler?.StartsWith("record.", StringComparison.Ordinal) == true) parameters = Lines.Over(fields.Named(), parameters);
            if (handler == "file.export" && parameters["columns"] is JsonArray columns)
                parameters["columns"] = Lines.Lines(columns, n => fields.ExportColumn(n, _names), "field");
            AskedField.WriteMap(parameters, handler, asked ?? [], fields);
            if (parameters["map"] is JsonArray) throw new FormatException("map is a list of names, or an object.");
            if (parameters["steps"] is JsonArray steps) parameters["steps"] = new JsonArray(steps.Select(s => Step(s, asked ?? [])).ToArray());
            if (parameters.Count > 0) action["parameters"] = parameters;
            return action;
        }

        // A step on the rows of the model names no model; the fields in "writes" take the values of the form fields that fill them, and "map" and "values" say
        // what differs; without either it writes what the form asks, and has the posted values as every step
        private JsonNode? Step(JsonNode? written, IReadOnlyList<AskedField> asked)
        {
            if (written is not JsonObject step) return written?.DeepClone();
            var handler = Word(step["handler"]);
            var onRows = OnRows.Contains(handler) && fields.Model is not null;
            if (!onRows && step[Writes] is null && !AskedField.SavedBy(handler, step["parameters"] as JsonObject ?? [])) return step.DeepClone();
            var whole = Lines.Over([], step.Where(p => p.Key != Writes));
            var parameters = Lines.Over(onRows ? fields.Named() : [], step["parameters"] as JsonObject ?? []);
            if (step[Writes] is null) AskedField.WriteMap(parameters, handler, asked, fields);
            else if (step[Writes] is { } writes)
            {
                var names = (writes as JsonArray)?.Select(Word).OfType<string>()
                    .ToDictionary(slug => asked.LastOrDefault(a => a.Slug == slug)?.Name ?? fields.Filled(slug))
                    ?? throw new FormatException("writes is a list of fields of the model.");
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
        private static IEnumerable<KeyValuePair<string, JsonNode?>> Written(JsonObject written, string document)
            => written.Where(p => p.Key != "parameters" && CatalogInputs.Of(document).Contains(p.Key));

        // everything that is not a property of the document itself is a parameter; "parameters" holds them when a name would be read twice
        private static JsonObject Parameters(JsonObject written, CatalogInputs own)
            => written["parameters"] is JsonObject whole ? (JsonObject)whole.DeepClone()
                : new(written.Where(p => !own.Contains(p.Key)).Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone())));
    }
}
