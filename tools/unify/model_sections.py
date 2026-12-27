"""SCRUM-1328: the readable sections of a model, `list`, `form`, `detail` and `views` (docs/guidelines/14-four-kinds-structure.md, section 2a). SCRUM-1429: a page, form, source or action
in the member section of any container may be written the same short way (`HELD`): an entry without a `payload`.

An entry of a section is one page or form under its address, written without what the fields of the model already say. `expand` gives the documents the engines read
(the same rule as ModelSections.cs; tools/unify/readable.py writes the entries). Standard library only.
"""
from __future__ import annotations

import json
import re
from functools import cached_property
from pathlib import Path

PAGES = {"list": "list-page", "detail": "detail-page", "views": "dashboard-page"}   # section -> the layout an entry has when it names none
FORM = "form"
HELD = ("pages", "forms", "sources", "actions")   # the member sections whose entries may be short
SECTIONS = [*PAGES, FORM]
DETAILS = "-details"
EXPORT = "file.export"
VIEW_TYPE = {"number": "number", "decimal": "number", "date": "date", "datetime": "datetime", "bool": "bool"}
INPUT = {"text": "text", "number": "number", "decimal": "number", "date": "date", "datetime": "dateTime", "bool": "checkbox", "lookup": "select", "choice": "select",
         "user": "select"}
TEXTS = {"edit": {"fa": "ویرایش", "en": "Edit"}, "back": {"fa": "بازگشت به فهرست", "en": "Back to the list"}, "toggle": {"fa": "وضعیت تغییر کند؟", "en": "Change the status?"}}
SYSTEM = {n: {"title": t, "type": k} for names, t, k in (
    (("isActive", "is-active"), {"fa": "فعال", "en": "Active"}, "bool"), (("createdAt", "created-at"), {"fa": "تاریخ ثبت", "en": "Created on"}, "datetime"),
    (("updatedAt", "updated-at"), {"fa": "تاریخ ویرایش", "en": "Updated on"}, "datetime")) for n in names}   # the columns every table has
MODES = ("create", "edit")
BLOCKS, TILES = "blocks", "tiles"   # a part that names no component: its texts and links, or the figures of one source
ON_ROWS = {"record.create", "record.read", "record.update", "record.delete"}   # the handlers a step names no model for when they work on the rows of its own
LIST = "list"   # the property of a part that shows the list of its entry: the component it is shown with
LIST_PAGE = "def:entity-list"
TITLED = "def:related-table"
FILTERS = "page-filters"
TABLE = "table"   # the property of a list that is no page: the component it is shown with, where a page names it (`def:<key>`)
TABLES = "components"   # the member section of what such a list gives
SAME = "same"
ASKED = "asked"   # the one parameter of such a list: what the page asks of its rows, as the query of their address
LOOK = {"data-grid": {"variant": "embedded", "density": "compact"}}   # the settings of a table that says nothing else
FIELD = "field"   # a column of a part, or a line of a form, that takes what the field of this name says
ROOT = Path(__file__).resolve().parents[2]
INPUTS = json.loads((ROOT / "PEMS.Application/Definitions/definition-catalog.json").read_text(encoding="utf-8-sig"))["inputs"]
STANDARD = json.loads((ROOT / "PEMS.UI.Abstractions/default-texts.json").read_text(encoding="utf-8-sig"))["columns"]   # the texts a grid heads a known column with
ENDINGS = re.compile("(?<=.)(Text|Name|Id|Label)$")   # what a name says beside the field it shows: statusText, projectId


def inputs(key: str) -> set[str]:
    """The names the definition catalog declares for a part, with those of the parts it includes (CatalogInputs.cs)."""
    return set(INPUTS[key]["properties"]).union(*(inputs(k) for k in INPUTS[key].get("include", [])))


SOURCE_OWN, ACTION_OWN, FORM_OWN = inputs("model.rows"), inputs("model.action"), inputs("model.form") - inputs("form")   # what an entry says itself
RECORD, RECORD_LINE = "id", {"name": "id", "label": {"fa": "رکورد", "en": "Record"}, "kind": "number", "required": True, "hidden": True}
FILTERED = "filtered"   # what a part says that follows the filters of its page
PART = inputs("page.instance")   # what a part of a page says itself; the rest of a tile is what it is given
PAGE_OWN = inputs("model.page") - inputs("page") | {"args"}
SOURCE, ACTION = inputs("source") - {"parameters"}, inputs("action") - {"handler", "parameters"}   # the properties of the document itself


BUTTONS_COLUMN = {"key": "_actions", "type": "actions", "sortable": False, "filterable": False}   # nothing to sort or filter


def standard(name: str | None) -> dict | None:
    """The standard text of a name (StandardTexts.cs): `order-no`, `orderNo` and `orderNoText` are one name; None when there is none."""
    key = re.sub("[-_](.)", lambda c: c[1].upper(), name or "")
    return STANDARD.get(key) or STANDARD.get(ENDINGS.sub("", key))


def as_value(choice, label: str):
    """A choice without a text shows the value it holds."""
    held = isinstance(choice, dict) and label not in choice and choice.get("value")
    return {**choice, label: {"en": held, "fa": held}} if isinstance(held, str) else choice


def with_options(line: dict) -> dict:
    return {**line, "options": [as_value(o, "label") for o in line["options"]]} if isinstance(line.get("options"), list) else line


def unsaid(field: dict) -> dict:
    """What a field of a model is when it does not say it (StandardTexts.cs): a text, and a decimal of 18 digits with 2 after the point."""
    kind = field.get("type", "text")
    return {} if "slug" not in field else {"type": "text"} if kind == "text" else {"precision": 18, "scale": 2} if kind == "decimal" else {}


def whole_field(field: dict) -> dict:
    """A field with its title, type and size: without a title it has the standard text of its name."""
    out = {**unsaid(field), **field}
    out = {**out, "title": text} if "title" not in field and (text := standard(field.get("slug") or field.get("name"))) else out
    return {**out, "choices": [as_value(c, "title") for c in out["choices"]]} if isinstance(out.get("choices"), list) else out


def norm(obj) -> str:
    return json.dumps(obj, ensure_ascii=False, sort_keys=True, separators=(",", ":"))


def same(a, b) -> bool:
    return norm(a) == norm(b)


def size(node) -> int:
    """The number of values: a part, a list and a plain value count one each."""
    return 1 + sum(map(size, node.values() if isinstance(node, dict) else node)) if isinstance(node, (dict, list)) else 1


def over(default: dict, written: dict) -> dict:
    """What is written wins over the default, property by property; null takes a default away."""
    out = {**default, **written}
    return {k: v for k, v in out.items() if v is not None}


def details_of(key: str) -> str:
    return key[:-len(DETAILS)] if key.endswith(DETAILS) and len(key) > len(DETAILS) else key


class Model:
    """What the sections read of a model: the name its rows are asked by, and its fields."""

    def __init__(self, key: str, doc: dict):
        head = doc["payload"].get("model") or {}
        origin = head.get("origin") or {}
        self.record = None if "model" not in doc["payload"] else origin["key"] if origin.get("kind") == "record-type" else f"{head['module']}.{head['slug']}" if head.get("module") and head.get("slug") else key
        self.slugs = origin.get("kind") != "record-type"
        self.fields = {f.get("slug") or f.get("name"): whole_field(f) for f in doc["payload"].get("fields") or []}
        self.payload = doc["payload"]
        self.lists = doc["payload"].get("list") or {}

    def asked(self, provider: str | None) -> dict:
        """What a source over the rows of the model asks when it says nothing else: the model, and for its rows every field."""
        if self.record is None:
            return {}
        rows = {"recordType": self.record} if provider == "record" or (provider or "").startswith("record-") else {}
        return rows | {"fields": [*self.fields, "is-active" if self.slugs else "isActive"]} if provider == "record" else rows

    def names(self, key: str, rows: dict | None) -> dict:
        """The names besides the fields that a page may show: those of its own rows, else of the rows of its list."""
        listed = self.lists.get(details_of(key))
        rows = rows or (listed.get("rows") if isinstance(listed, dict) else None)
        return names_of(source(self, rows).get("parameters") or {}) if rows else {}

    @cached_property
    def sources(self) -> dict[str, dict]:
        """What every source of the container asks, by key: a member, or `rows` and `reads` of an entry."""
        held = {k: e["payload"] for k, e in (self.payload.get("sources") or {}).items() if "payload" in e}
        return {k: p.get("parameters") or {} for k, p in {**held, **{k: source(self, e) for k, e in self.written.items()}}.items()}

    @cached_property
    def written(self) -> dict[str, dict]:
        return written_sources(self.payload)

    def names_at(self, url) -> dict | None:
        """The names besides the fields that the rows of an address give, when they are rows of the model; else None."""
        asked = self.sources.get(re.split("[?$/]", url[3:])[0]) if isinstance(url, str) and url.startswith("/d/") else None
        return names_of(asked) if asked and self.record and asked.get("recordType") == self.record else None

    # ---- lines
    def shown(self, name: str, names: dict) -> dict:
        """How a page shows a name: the title of its field, the type of its value, and whether it is long. The text of a lookup is headed by the lookup field."""
        field = self.fields.get(name) or self.fields.get(names.get(name))
        if field is None:
            return SYSTEM.get(names.get(name) or name, {})
        return {"title": field.get("title"), "type": VIEW_TYPE.get(field["type"]), "long": field.get("multiline") or None}

    def list_column(self, name: str, names: dict, width) -> dict:
        c = self.shown(name, names)
        return over({"key": name, "header": None if name in SYSTEM else c.get("title"), "type": c.get("type"), "width": width}, {})   # the grid heads a system column itself

    def part_column(self, written, names: dict | None):
        """A column of a table among other parts: a name, or an object that names it in `field`, takes the title and the type of the field when the rows are the model's (`names`), else the standard text.
        One with `actions` and no `key` is the column of the buttons of a row."""
        if isinstance(written, dict) and "key" not in written and isinstance(written.get("actions"), list):
            return over(BUTTONS_COLUMN, written)
        if isinstance(written, dict) and ("key" in written or FIELD not in written):
            return written
        name = written[FIELD] if isinstance(written, dict) else written
        column = {"key": name} if names is None else self.list_column(name, names, None)
        if "header" not in column and name not in SYSTEM:
            column["header"] = standard(name)
        return over(column, {k: v for k, v in written.items() if k != FIELD} if isinstance(written, dict) else {})

    def label(self, name: str, names: dict) -> dict:
        """A line that is only labelled: a field of the arguments of a page."""
        return over({"key": name, "label": self.shown(name, names).get("title") or standard(name)}, {})

    def detail_field(self, name: str, names: dict) -> dict:
        c = self.shown(name, names)
        return self.label(name, names) | over({"type": c.get("type"), "wide": c.get("long")}, {})

    def export_column(self, name: str, names: dict) -> dict:
        return over({"field": name, "header": self.shown(name, names).get("title")}, {})

    def form_field(self, name: str) -> dict:
        f = self.fields.get(name)
        if f is None:
            return over({"name": name, "label": standard(name), "kind": "text"}, {})
        listed = bool(f.get("choices"))   # a field with its own choices offers them (m.x.f.options)
        long = f["type"] == "text" and f.get("multiline") and not listed
        source = f"{self.record}.{name}" if listed else f.get("target") if f["type"] == "lookup" else f.get("list") if f["type"] == "choice" else None
        if source and source.startswith("entity:"):
            source = None
        return over({"name": name, "label": f.get("title"), "kind": "select" if listed else "textarea" if long else INPUT.get(f["type"], "text"), "span": 2 if long else None,
                     "optionsFrom": source + (".options" if "." in source else "-options") if source else None, "required": True if f.get("required") else None,
                     "maxLength": f.get("maxLength"), "min": f.get("min"), "max": f.get("max")}, {})

    def filled(self, slug: str) -> str:
        """The name of the form field that fills a field of the model: a lookup is filled by an id."""
        return re.sub("-(.)", lambda c: c[1].upper(), slug) + ("Id" if (self.fields.get(slug) or {}).get("type") == "lookup" else "")

    def form_line(self, written, required=None) -> dict:
        """A line of a form: a name, an object with what differs from its default, or (`field`) the field of the model it fills under a name of its own; `id` alone is the record the form works on."""
        if written == RECORD and RECORD not in self.fields:
            return dict(RECORD_LINE)
        if isinstance(written, dict) and FIELD in written:
            slug = written[FIELD]
            out = over({**self.form_field(slug), "name": self.filled(slug)}, {k: v for k, v in written.items() if k != FIELD})
        else:
            out = line(written, self.form_field, "name")
        out = with_options(out)
        if required and out.get("required") is True and "messages" not in out and out.get("label"):
            out["messages"] = {"required": {lang: text.replace("{label}", out["label"].get(lang, "")) for lang, text in required.items()}}
        return out

    def button(self, name: str, key: str) -> dict:
        return {"open": {"url": f"/p/{key}{DETAILS}?id={{id}}", "method": "get"}, "edit": {"url": f"/f/{key}/{{id}}", "method": "get"},
                "toggle": {"url": f"/a/{key}-toggle", "method": "post", "confirm": TEXTS["toggle"]},
                "delete": {"url": f"/a/{key}-delete", "method": "post", "tone": "danger"}}.get(name, {"method": "get"}) | {"key": name}


def line(written, default_of, name: str) -> dict:
    """A line is a name alone, or an object with what differs from the default of that name."""
    return default_of(written) if isinstance(written, str) else over(default_of(written.get(name)), written)


# ---------------------------------------------------------------------------------------------------------------- sources and actions
def member(entry: dict, payload: dict, title, description=None) -> dict:
    title = entry.get("title") or title
    out = {"version": entry.get("version", 1), "title": title, "payload": payload}
    text = entry["description"] if "description" in entry else description or title
    if text is not None:
        out["description"] = text
    return out


def names_of(parameters: dict) -> dict:
    """The names a source gives besides the fields: the text of a lookup, a second name of a field."""
    names = {x.get("name"): x.get("field") for x in parameters.get("lookups") or [] if isinstance(x, dict)}
    if isinstance(parameters.get("as"), dict):
        names.update({k: v for k, v in parameters["as"].items() if isinstance(v, str)})
    return names


def written_sources(payload: dict) -> dict[str, dict]:
    """Every source the container writes short, by key: an entry of `sources`, or `rows` and `reads` of an entry."""
    out = {k: e for k, e in (payload.get("sources") or {}).items() if "payload" not in e}
    for section in (*SECTIONS, "pages", "forms"):
        for key, e in (payload.get(section) or {}).items():
            if isinstance(e, dict) and "payload" not in e:
                out |= ({rows_key(key, e): e["rows"]} if isinstance(e.get("rows"), dict) else {}) | {k: r for k, r in (e.get("reads") or {}).items() if isinstance(r, dict)}
    return out


def provider_of(entry: dict) -> str:
    """The provider of a source as it is written: one that names none works its `stages` out, counts its `measures`, or gives the rows of a model."""
    given = entry.get("parameters") if isinstance(entry.get("parameters"), dict) else entry
    return entry.get("provider") or ("rows-pipeline" if given.get("stages") is not None else "record-aggregate" if given.get("measures") is not None else "record")


def source(m: Model, entry: dict) -> dict:
    parameters = dict(entry["parameters"]) if "parameters" in entry else {k: v for k, v in entry.items() if k not in SOURCE_OWN}
    payload = over({"kind": "grid", "provider": provider_of({"parameters": parameters})}, {k: v for k, v in entry.items() if k in SOURCE})
    if isinstance(parameters.get("lookups"), dict):
        parameters["lookups"] = [{"name": n, "field": v.split(".", 1)[0], "label": v.split(".", 1)[1]} for n, v in parameters["lookups"].items()]
    parameters = over(m.asked(payload.get("provider")), parameters)
    if parameters:
        payload["parameters"] = parameters
    return payload


def step(m: Model, s, filled: dict):
    """A step on the rows of the model names no model; `writes` lists the fields of the model it writes from the form fields of the same name (`filled` where the form says another)."""
    if not isinstance(s, dict):
        return s
    if m.record and s.get("handler") in ON_ROWS:
        s = {**s, "parameters": over({"recordType": m.record}, s.get("parameters") or {})}
    if "writes" not in s:
        return s
    names = {filled.get(slug) or m.filled(slug): slug for slug in s["writes"]}
    return {**{k: v for k, v in s.items() if k != "writes"}, "parameters": {**(s.get("parameters") or {}), "map": {**names, **((s.get("parameters") or {}).get("map") or {})}},
            "values": {**{n: "field:" + n for n in names}, **(s.get("values") or {})}}


def action(m: Model, entry: dict, names: dict | None = None, filled: dict | None = None) -> dict:
    parameters = dict(entry["parameters"]) if "parameters" in entry else {k: v for k, v in entry.items() if k not in ACTION_OWN}
    payload = {k: v for k, v in entry.items() if k in ACTION}
    handler = entry.get("handler") or ("action.steps" if "steps" in parameters else None)
    payload.setdefault("kind", "handler" if handler else "convention")
    if handler:
        payload["handler"] = handler
        if handler.startswith("record."):
            parameters = over({"recordType": m.record}, parameters)
    if handler == EXPORT and isinstance(parameters.get("columns"), list):
        parameters["columns"] = [line(c, lambda n: m.export_column(n, names or {}), "field") for c in parameters["columns"]]
    if isinstance(parameters.get("map"), list):
        parameters["map"] = {n: n for n in parameters["map"]}
    if isinstance(parameters.get("steps"), list):
        parameters["steps"] = [step(m, s, filled or {}) for s in parameters["steps"]]
    if parameters:
        payload["parameters"] = parameters
    return payload


# ---------------------------------------------------------------------------------------------------------------------- pages and forms
def rows_key(key: str, entry: dict) -> str:
    """The key of the source of the rows: its own, else that of the table, or of the page with -grid."""
    return (entry.get("rows") or {}).get("key") or (key if TABLE in entry else details_of(key) + "-grid")


def attached(m: Model, key: str, entry: dict, title) -> list[tuple[str, str, dict]]:
    """The sources and actions written in an entry: `rows` (the source of its rows), `reads` and `actions`, each by its key."""
    out = []
    if "rows" in entry:
        out.append(("sources", rows_key(key, entry), member(entry["rows"], source(m, entry["rows"]), title)))
    out += [("sources", k, member(e, source(m, e), title)) for k, e in (entry.get("reads") or {}).items()]
    return out + [("actions", k, member(e, action(m, e, m.names(key, entry.get("rows"))), title)) for k, e in (entry.get("actions") or {}).items()]


def shown_as(m: Model, key: str, e: dict, names: dict, place: dict | None) -> dict:
    """What the component of a list is given: its rows, columns and buttons, and what the entry says in `args`."""
    columns = [line(c, lambda n: m.list_column(n, names, e.get("width")), "key") for c in e["columns"]]
    if "buttons" in e:
        columns.append({**BUTTONS_COLUMN, "width": e.get("buttonsWidth", 260), "actions": [line(b, lambda n: m.button(n, key), "key") for b in e["buttons"]]})
    return over(list_args(key, e, place) | {"columns": columns} | ({"newUrl": "/f/" + key, "newLabel": e["new"]} if "new" in e else {}), e.get("args") or {})


def table(m: Model, key: str, e: dict) -> dict:
    """A list that is no page: a component the pages name, with what they ask of its rows."""
    args = shown_as(m, key, e, m.names(key, e.get("rows")), {LIST: e[TABLE]})
    args["url"] += "${%s}" % ASKED
    settings = over(LOOK.get(e[TABLE], {}), e.get("settings") or {})
    return {"parameters": {ASKED: {"type": "string"}}, "instances": [over({"id": TABLE, "component": e[TABLE], "settings": settings or None, "inputs": args}, {})]}


def page(m: Model, section: str, key: str, e: dict) -> dict:
    own = details_of(key)
    out = over({"layout": PAGES.get(section), "route": key}, {k: v for k, v in e.items() if k not in PAGE_OWN})
    names = m.names(key, e.get("rows"))
    if "parts" in e:
        e = {**e, "parts": whole_parts(e["parts"])}
    if isinstance(block := e.get("details"), dict) and "payload" not in block:
        out["details"] = {k: v for k, v in member(block, page(m, section, key + DETAILS, {k: v for k, v in block.items() if k != "version"}), None).items() if k != "version"}
    if "columns" in e:
        place = list_part(e.get("parts"))
        args = shown_as(m, key, e, names, place)
        if place is None:
            out |= {"template": "entity-list", "args": args}
        else:
            e = {**e, "parts": with_list(e["parts"], args)}
    elif "args" in e:
        out["args"] = e["args"]
    if isinstance(shown := (out.get("args") or {}).get("fields"), list):
        out["args"] = {**out["args"], "fields": [line(f, lambda n: m.label(n, names), "key") for f in shown]}
    if "record" in e:
        fields = [line(f, lambda n: m.detail_field(n, names), "key") for f in e["record"]]
        out["regions"] = {"content": [
            {"id": "record", "component": "record-view", "inputs": {"id": own + "-record", "fields": fields},
             "bindings": {"record": {"source": f"/d/{own}-grid", "idField": "id", "id": "{{params.id}}"}}},
            {"id": "actions", "component": "content-blocks", "inputs": {"id": "actions", "blocks": [
                {"type": "link", "href": f"/f/{own}/{{{{params.id}}}}", "text": TEXTS["edit"]}, {"type": "link", "href": "/p/" + own, "text": TEXTS["back"]}]}}]}
    elif "parts" in e:
        out["regions"] = shown_parts(with_lines(m, e["parts"]), lambda fields: [line(f, lambda n: m.detail_field(n, names), "key") for f in fields])
    return out


def parts_of(regions) -> list[dict]:
    """Every part of the regions of a page."""
    return [p for parts in regions.values() if isinstance(parts, list) for p in parts if isinstance(p, dict)] if isinstance(regions, dict) else []


def whole_parts(regions):
    """The regions with their short parts written out, after the filters they follow: `blocks` is a part of texts and links, `tiles` a row of figures of one source, each tile with the field its `value` shows."""
    def parts(p):
        if not isinstance(p, dict) or "component" in p or not (BLOCKS in p or TILES in p):
            return [part_shapes.whole_part(p)]
        if BLOCKS in p:
            return [{**{k: v for k, v in p.items() if k != BLOCKS}, "component": "content-blocks", "inputs": {"id": p["id"], BLOCKS: p[BLOCKS]}}]
        all_of = {k: v for k, v in p.items() if k not in (TILES, "source")}
        return [{**all_of, **{k: v for k, v in tile.items() if k in PART}, "component": "kpi-tile", "inputs": {k: v for k, v in tile.items() if k not in PART and k != "value"},
                 "bindings": {"record": {"source": p["source"], "first": True, "map": {"value": tile["value"]}}}} for tile in p[TILES]]
    regions = filtered_parts.whole_regions(regions)
    return {name: [w for p in some for w in parts(p)] if isinstance(some, list) else some for name, some in regions.items()} if isinstance(regions, dict) else regions


def list_part(regions) -> dict | None:
    """The part that shows the list of its entry; None when the page is the list alone."""
    return next((p for p in parts_of(regions) if LIST in p), None)


def list_args(key: str, e: dict, place: dict | None) -> dict:
    """What a list is given when its entry says nothing else: its rows, and as a list page also its look and the key of its saved views; a titled table its title."""
    args = {"url": "/d/" + ((e.get("rows") or {}).get("key") or key + ("" if TABLE in e else "-grid"))} | ({"id": place["id"]} if place and "id" in place else {})
    if place and place[LIST] == TITLED:
        return args | {"title": e["title"], "density": "compact"}
    return args | ({"viewsKey": key, "variant": "minimal", "fit": "viewport", "density": "compact"} if place is None or place[LIST] == LIST_PAGE else {})


def with_list(regions: dict, args: dict) -> dict:
    """The regions with the list where its part stands."""
    def part(p):
        return {**{k: v for k, v in p.items() if k != LIST}, "component": p[LIST], "inputs": args} if isinstance(p, dict) and LIST in p else p
    return {name: [part(p) for p in parts] if isinstance(parts, list) else parts for name, parts in regions.items()}


def filter_line(written) -> dict:
    """A filter of a page: without a label it has the standard text of its name."""
    return with_options(line(written, lambda n: over({"name": n, "label": standard(n)}, {}), "name"))


def with_lines(m: Model, regions):
    """The regions with the columns and the filters of their parts written out."""
    def part(p):
        given = p.get("inputs") if isinstance(p, dict) else None
        if not isinstance(given, dict):
            return p
        if isinstance(given.get("columns"), list):
            names = m.names_at(given.get("url"))
            given = {**given, "columns": [m.part_column(c, names) for c in given["columns"]]}
        if p.get("component") == FILTERS and isinstance(given.get("fields"), list):
            given = {**given, "fields": [filter_line(f) for f in given["fields"]]}
        return {**p, "inputs": given}
    return {name: [part(p) for p in parts] if isinstance(parts, list) else parts for name, parts in regions.items()} if isinstance(regions, dict) else regions


def shown_parts(regions, change):
    """The regions of a page with the fields of every record-view changed."""
    def part(p):
        fields = (p.get("inputs") or {}).get("fields") if isinstance(p, dict) and p.get("component") == "record-view" else None
        return {**p, "inputs": {**p["inputs"], "fields": change(fields)}} if isinstance(fields, list) else p
    return {name: [part(p) for p in parts] if isinstance(parts, list) else parts for name, parts in regions.items()} if isinstance(regions, dict) else regions


def form(m: Model, key: str, e: dict) -> list[tuple[str, str, dict]]:
    """The form and the actions its `save` lines hold: one form, or the two modes `create` and `edit`. `title` is the heading of the form, `name` the title of the definition when it differs."""
    e = form_steps.whole_form(e, m.record)
    out = over({"id": key, "columns": 2}, {k: v for k, v in e.items() if k not in FORM_OWN})
    saves = []

    def save(written: dict, default_key: str) -> dict:
        block = over({"actionKey": default_key}, {k: v for k, v in written.items() if k != "save"})
        if "save" in written:
            saves.append((block["actionKey"], written["save"]))
        return block

    if "create" in e or "edit" in e:
        out["modes"] = {mode: save(e[mode], f"{key}-{mode}") if isinstance(e[mode], dict) else e[mode] for mode in MODES if mode in e}
    else:
        out |= save({k: e[k] for k in ("save", "actionKey") if k in e}, key)
    out["fields"] = [m.form_line(f, e.get("requiredText")) for f in e["fields"]]
    filled = {f["field"]: d["name"] for f, d in zip(e["fields"], out["fields"]) if isinstance(f, dict) and "field" in f}
    title = e.get("name") or form_title(out)
    return [("forms", key, member({**e, "title": title}, out, title)), *(("actions", k, member(a, action(m, a, m.names(key, e.get("rows")), filled), title)) for k, a in saves), *attached(m, key, e, title)]


def form_title(payload: dict):
    modes = (payload.get("modes") or {}).values()
    return payload.get("title") or next((b["title"] for b in modes if isinstance(b, dict) and b.get("title")), None)


def held(m: Model, doc: dict) -> list[tuple[str, str, dict, str]]:
    """What the short entries of the member sections of a container give, as `expand`; an entry with a `payload` is a member as it is."""
    out = []
    for section in HELD:
        for k, e in (doc["payload"].get(section) or {}).items():
            if "payload" in e:
                continue
            given = form(m, k, e) if section == "forms" else [("pages", k, member(e, page(m, section, k, e), None)), *attached(m, k, e, e["title"])] if section == "pages" \
                else [(section, k, member(e, source(m, e) if section == "sources" else action(m, e), None))]
            out += [(s, name, d, f"/{section}/{k}") for s, name, d in given]
    return out


def gives_screen(payload: dict, section: str, key: str) -> bool:
    """SCRUM-1424: an entry under the key of its own model gives a screen (arrangements.py), no page, table or form."""
    head = payload.get("model") or {}
    return section != "views" and key.startswith(f"{head.get('module')}.{head.get('slug')}.")


def titled(doc: dict) -> dict:
    """The container with the title of every page, source and action that has none: that of the container, a page with its description too (SectionedDefinition.TextsIn)."""
    def texts(section, e):
        if not isinstance(e, dict) or "title" in e or TABLE in e:
            return e
        about = e.get("description") or (doc["title"] if section in HELD and section != "pages" else doc.get("description"))
        return {**e, "title": doc["title"], "description": about}
    payload = doc["payload"]
    filled = {s: {k: e if gives_screen(payload, s, k) else texts(s, e) for k, e in payload[s].items()} for s in (*PAGES, *HELD) if s != "forms" and isinstance(payload.get(s), dict)
              and (s in HELD or doc["kind"] == "model")}
    return {**doc, "payload": {**payload, **filled}} if "title" in doc else doc


def expand(key: str, doc: dict) -> list[tuple[str, str, dict, str]]:
    """Every old document the sections give: (member section, key, entry, pointer of the section entry)."""
    doc = titled(doc)
    m = Model(key, doc)
    out = held(m, doc)
    if doc["kind"] != "model":
        return out
    for section in SECTIONS:
        for k, e in (doc["payload"].get(section) or {}).items():
            if not isinstance(e, dict) or gives_screen(doc["payload"], section, k):
                continue   # list.page, detail.page: an address
            made = None if section == FORM else (TABLES, k, member(e, table(m, k, e), None)) if TABLE in e else ("pages", k, member(e, page(m, section, k, e), None))
            given = [made, *attached(m, k, e, e["title"])] if made else form(m, k, e)
            out += [(s, name, d, f"/{section}/{k}") for s, name, d in given]
    return out


def column_of(field: dict | None, slug: str) -> str:
    """The column of an adopted table that has the name of its field: OrderDate of order-date, and SupplierId of the lookup supplier."""
    return "".join(w[:1].upper() + w[1:] for w in slug.split("-")) + ("Id" if (field or {}).get("type") == "lookup" else "")


def whole(payload: dict) -> dict:
    """The sections of a model with what its fields and its storage leave out."""
    return whole_storage({**payload, "fields": [whole_field(f) for f in payload["fields"]]} if isinstance(payload.get("fields"), list) else payload)


def whole_storage(payload: dict) -> dict:
    """The sections of a model with every column its adoption names: `same` lists the fields whose column has their own name."""
    adopt = (payload.get("storage") or {}).get("adopt")
    if not isinstance(adopt, dict) or SAME not in adopt:
        return payload
    fields = {f.get("slug"): f for f in payload.get("fields") or []}
    columns = {**{slug: column_of(fields.get(slug), slug) for slug in adopt[SAME]}, **(adopt.get("columns") or {})}
    return {**payload, "storage": {**payload["storage"], "adopt": {**{k: v for k, v in adopt.items() if k != SAME}, "columns": columns}}}


def pages_of(kind: str, payload: dict) -> list[str]:
    """The addresses of the pages a container holds, as members or as entries."""
    return [*(payload.get("pages") or {}), *(k for s in PAGES if kind == "model" for k, e in (payload.get(s) or {}).items() if isinstance(e, dict) and TABLE not in e and not gives_screen(payload, s, k))]


def own_page(kind: str, payload: dict) -> str | None:
    """What a menu place without a target opens: the only page, beside the details page of a page it has (MenuSection.OwnTarget)."""
    pages = pages_of(kind, payload)
    own = [p for p in pages if not (p.endswith(DETAILS) and details_of(p) in pages)]
    return own[0] if len(own) == 1 else None


# the short parts read this file, so they come last
import filtered_parts  # noqa: E402
import form_steps  # noqa: E402
import part_shapes  # noqa: E402
