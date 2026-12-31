"""The sources and actions a model writes, in full. Standard library only."""
from __future__ import annotations

import re
from functools import cached_property
from typing import NamedTuple

import stage_shapes
from section_words import DETAILS, FORM, TABLE, WORDS, details_of, inputs, line, names_of, over, own_choices, provider_of, standard, whole_field, with_options

PAGES = {"list": "list-page", "detail": "detail-page", "views": "dashboard-page"}   # section -> the layout an entry has when it names none
SECTIONS = [*PAGES, FORM]
EXPORT = "file.export"
VIEW_TYPE = {"number": "number", "decimal": "number", "date": "date", "datetime": "datetime", "bool": "bool"}
INPUT = {"text": "text", "number": "number", "decimal": "number", "date": "date", "datetime": "dateTime", "bool": "checkbox", "lookup": "select",
    "choice": "select",
         "user": "select"}


TEXTS = {n: WORDS["page." + k] for n, k in (("edit", "edit"), ("back", "backToList"), ("toggle", "toggleQuestion"))}


# the columns every table has
SYSTEM = {n: {"title": WORDS["page." + names[0]], "type": k} for names, k in (
    (("isActive", "is-active"), "bool"), (("createdAt", "created-at"), "datetime"),
    (("updatedAt", "updated-at"), "datetime")) for n in names}


ON_ROWS = {"record.create", "record.read", "record.update", "record.delete"}   # the handlers a step names no model for when they work on the rows of its own
FIELD = "field"   # a column of a part, or a line of a form, that takes what the field of this name says


SOURCE_OWN, ACTION_OWN = inputs("model.rows"), inputs("model.action")   # what an entry says itself


RECORD, RECORD_LINE = "id", {"name": "id", "label": WORDS["page.record"], "kind": "number", "required": True, "hidden": True}


SOURCE, ACTION = inputs("source") - {"parameters"}, inputs("action") - {"handler", "parameters"}   # the properties of the document itself


BUTTONS_COLUMN = {"key": "_actions", "type": "actions", "sortable": False, "filterable": False}   # nothing to sort or filter


class Places(NamedTuple):
    """Where the usual list, form and record of a model stand, and what depends on it alone (PEMS.Application/Definitions/ModelPlaces.cs)."""
    key: str
    rows: str
    new: str
    open: str
    edit: str
    named: str   # the start of the key of an action: `order-` or `shop.order.`
    of_model: bool

    @classmethod
    def of_page(cls, key: str) -> Places:
        return cls(key, f"/d/{key}-grid", f"/f/{key}", f"/p/{key}{DETAILS}?id={{id}}", f"/f/{key}/{{id}}", key + "-", False)

    @classmethod
    def at_model(cls, model: str) -> Places:
        at = "/" + model.replace(".", "/")
        return cls(model, "/d/" + model, at + "/new", at + "/{id}", at + "/{id}/edit", model + ".", True)

    @property
    def buttons_width(self) -> int:
        return 220 if self.of_model else 260

    def button(self, name: str) -> dict:
        """A button of a row; a name of its own is a link, at the address of the model to the form of that name."""
        given = {"open": {"url": self.open, "method": "get"}, "edit": {"url": self.edit, "method": "get"},
                 "toggle": {"url": f"/a/{self.named}toggle", "method": "post", "confirm": TEXTS["toggle"]},
                 "delete": {"url": f"/a/{self.named}delete", "method": "post", "tone": "danger"}}
        own = {}
        if self.of_model:   # at the address of the model a written "delete" stays a link: a button to the delete action would make the action exist
            given.pop("delete")
            own = {"url": f"/f/{self.named}{name}/{{id}}"}
        return {"key": name, **given.get("open" if name == "details" and self.of_model else name, {**own, "method": "get"})}


class Model:
    """What the sections read of a model: the name its rows are asked by, and its fields."""

    def __init__(self, key: str, doc: dict):
        head = doc["payload"].get("model") or {}
        self.record = (None if "model" not in doc["payload"] else f"{head['module']}.{head['slug']}"
            if head.get("module") and head.get("slug") else key)
        self.fields = {f.get("slug") or f.get("name"): whole_field(f) for f in doc["payload"].get("fields") or [] if isinstance(f, dict)}
        self.payload = doc["payload"]
        self.lists = doc["payload"].get("list") or {}

    def asked(self, provider: str | None) -> dict:
        """What a source over the rows of the model asks when it says nothing else: the model, and for its rows every field."""
        if self.record is None:
            return {}
        rows = {"model": self.record} if provider == "record" or (provider or "").startswith("record-") else {}
        return rows | {"fields": [*self.fields, "is-active"]} if provider == "record" else rows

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

    def own_rows(self, url) -> dict | None:
        """What the source of an address asks, when it reads rows of the model; else None."""
        asked = self.sources.get(re.split("[?$/]", url[3:])[0]) if isinstance(url, str) and url.startswith("/d/") else None
        return asked if asked and self.record and asked.get("model") == self.record else None

    def names_at(self, url) -> dict | None:
        """The names besides the fields that the rows of an address give, when they are rows of the model; else None."""
        asked = self.own_rows(url)
        return None if asked is None else names_of(asked)

    def names_shown(self, source, names: dict) -> dict:
        """The names a record shows: the second names of the fields of its own rows, when they are rows of the model, before those of the page."""
        return names | ((self.own_rows(source) or {}).get("as") or {})

    # ---- lines
    def shown(self, name: str, names: dict) -> dict:
        """How a page shows a name: the title of its field, the type of its value, and whether it is long. The text of a lookup is headed by the lookup
        field."""
        field = self.fields.get(name) or self.fields.get(names.get(name))
        if field is None:
            return SYSTEM.get(names.get(name) or name, {})
        return {"title": field.get("title"), "type": VIEW_TYPE.get(field["type"]), "long": field.get("multiline") or None}

    def text_of(self, name: str) -> dict | None:
        """The text of a name nothing nearer names: the standard one, else the title of the field of the model it is the camel case of."""
        return standard(name) or name and (self.fields.get(self.slug_of(name, self.record)) or {}).get("title")

    def list_column(self, name: str, names: dict, width) -> dict:
        c = self.shown(name, names)
        # the grid heads a system column and one with a standard text itself
        header = None if name in SYSTEM else c.get("title") or (None if standard(name) else self.text_of(name))
        return over({"key": name, "header": header, "type": c.get("type"), "width": width}, {})

    def part_column(self, written, names: dict | None):
        """A column of a table among other parts: a name, or an object that names it in `field`, takes the title and the type of the field when the rows are
        the model's (`names`), else the standard text.
        One with `actions` and no `key` is the column of the buttons of a row."""
        if isinstance(written, dict) and "key" not in written and isinstance(written.get("actions"), list):
            return over(BUTTONS_COLUMN, written)
        if isinstance(written, dict) and ("key" in written or FIELD not in written):
            return written
        name = written[FIELD] if isinstance(written, dict) else written
        column = {"key": name} if names is None else self.list_column(name, names, None)
        if "header" not in column and name not in SYSTEM:
            column["header"] = self.text_of(name)
        return over(column, {k: v for k, v in written.items() if k != FIELD} if isinstance(written, dict) else {})

    def label(self, name: str, names: dict) -> dict:
        """A line that is only labelled: a field of the arguments of a page."""
        return over({"key": name, "label": self.shown(name, names).get("title") or self.text_of(name)}, {})

    def detail_field(self, name: str, names: dict) -> dict:
        """A line of a record. A file field of the model is a link to its file, which the engine's own action `m.x.file` opens."""
        c, slug = self.shown(name, names), name if name in self.fields else self.slug_of(name, self.record)
        file = {"type": "file", "hrefTemplate": f"/a/{self.record}.file?id={{{{id}}}}&field={slug}"} if (self.fields.get(slug) or {}).get("type") == "file" else {}
        return self.label(name, names) | over({"type": c.get("type"), "wide": c.get("long")}, file)

    def filter_line(self, written) -> dict:
        """A filter of a page: without a label it has the text of its name."""
        return with_options(line(written, lambda n: over({"name": n, "label": self.text_of(n)}, {}), "name"))

    def export_column(self, name: str, names: dict) -> dict:
        return over({"field": name, "header": self.shown(name, names).get("title")}, {})

    def form_field(self, name: str, of_model: bool = False) -> dict:
        """The input of a field (FieldInput.cs). At the address of the model (`of_model`) a user is typed, and the form lists the choices of the model
        itself."""
        f = self.fields.get(name)
        if f is None:
            return over({"name": name, "label": standard(name), "kind": "text"}, {})
        listed, used = bool(f.get("choices")), f.get("choices") == "used"   # a field with its own choices offers them (m.x.f.options)
        closed = listed and not used and not f.get("newValues")   # else a new word may be typed: a text box that offers them
        long = f["type"] == "text" and f.get("multiline") and not closed
        source = f"{self.record}.{name}" if listed else f.get("target") if f["type"] == "lookup" else f.get("list") if f["type"] == "choice" else None
        if source and source.startswith("entity:") or of_model and listed and not used:
            source = None
        user = {"kind": "text", "maxLength": 256} if of_model and f["type"] == "user" else {}
        return over({"name": name, "label": f.get("title"), "kind": "select" if closed else "textarea" if long else INPUT.get(f["type"], "text"),
            "span": 2 if long else None, "optionsFrom": source + ".options" if source else None, "required": True if f.get("required") else None,
            "maxLength": f.get("maxLength"), "min": f.get("min"), "max": f.get("max"),
            "numberedBy": (f.get("numberingScheme") or {}).get("type")}, user)

    @property
    def record_page(self) -> str | None:
        """The page of one record: the first of the section `detail` (an entry under the key of the model is a screen)."""
        return next((k for k, e in (self.payload.get("detail") or {}).items() if isinstance(e, dict) and "table" not in e
            and not k.startswith(f"{self.record}.")), None)

    def field_of(self, line) -> str | None:
        """The field of the model a line of a form fills; None when it fills none."""
        name = line if isinstance(line, str) else line.get("name")
        return (line.get(FIELD) if isinstance(line, dict) else None) or (name if name in self.fields else None)

    def filled(self, slug: str) -> str:
        """The name of the form field that fills a field of the model: a lookup is filled by an id."""
        return re.sub("-(.)", lambda c: c[1].upper(), slug) + ("Id" if (self.fields.get(slug) or {}).get("type") == "lookup" else "")

    def slug_of(self, name: str, record: str | None) -> str:
        """The field of a record a name in camel case stands for: `issueDate` is `issue-date`, and `supplierId` is the lookup `supplier` of this model
        (`filled` the other way round). An old record key keeps its names."""
        own = record == self.record
        if name == name.lower() or "." not in (record or ""):
            return name
        slug = re.sub("[A-Z]", lambda c: "-" + c[0].lower(), name)
        lookup = own and slug not in self.fields and slug.endswith("-id") and (self.fields.get(slug[:-3]) or {}).get("type") == "lookup"
        return slug[:-3] if lookup else slug

    def with_map(self, write: dict) -> dict:
        """What is written, with a `map` that is a list of names written out."""
        names = write.get("map")
        if not isinstance(names, list) or ALL in names:
            return write
        return {**write, "map": stage_shapes.name_list(names, lambda n: self.slug_of(n, write.get("model", self.record)))}

    def with_names(self, asked: dict, provider: str | None) -> dict:
        """What a source reads, written out: a name in camel case in `fields` reads its field under that name (`as`), and `as` itself and
        the `columns` of a join or a union may be a list of names."""
        if isinstance(asked.get("as"), list):
            asked = {**asked, "as": stage_shapes.name_list(asked["as"], lambda n: self.slug_of(n, asked.get("model")))}
        out = dict(asked)
        if provider == "record" and isinstance(asked.get("fields"), list):
            name_of = lambda f: f.get("name") if isinstance(f, dict) else f   # noqa: E731
            slugs = {n: self.slug_of(n, asked.get("model")) for n in map(name_of, asked["fields"]) if n}
            if second := {n: slug for n, slug in slugs.items() if n != slug}:
                out["as"] = {**second, **(asked.get("as") or {})}
            read = {}
            for field in asked["fields"]:   # read twice: a plain name wins over one that says it is hidden
                slug = slugs.get(name_of(field))
                if slug is None:
                    read[id(field)] = field
                elif slug not in read or isinstance(field, str):
                    read[slug] = {**field, "name": slug} if isinstance(field, dict) else slug
            out["fields"] = [*read.values()]
        if isinstance(asked.get("stages"), list):
            out["stages"] = [stage_shapes.whole(s) for s in asked["stages"]]
        return out

    def form_line(self, written, required=None, of_model: bool = False) -> dict:
        """A line of a form: a name, an object with what differs from its default, or (`field`) the field of the model it fills under a name of its own; `id`
        alone is the record the form works on."""
        if written == RECORD and RECORD not in self.fields:
            return dict(RECORD_LINE)
        of_model = of_model and not (isinstance(written, dict) and "optionsFrom" in written)   # a line that names its choices is chosen, also a user
        if isinstance(written, dict) and FIELD in written:
            slug = written[FIELD]
            out = own_choices(over({**self.form_field(slug, of_model), "name": self.filled(slug)}, {k: v for k, v in written.items() if k != FIELD}), written)
        else:
            out = line(written, lambda n: self.form_field(n, of_model), "name")
        out = with_options(out)
        if required and out.get("required") is True and "messages" not in out and out.get("label"):
            out["messages"] = {"required": {lang: text.replace("{label}", out["label"].get(lang, "")) for lang, text in required.items()}}
        return out

    def button(self, name: str, key: str) -> dict:
        return Places.of_page(key).button(name)


def written_sources(payload: dict) -> dict[str, dict]:
    """Every source the container writes short, by key: an entry of `sources`, or `rows` and `reads` of an entry."""
    out = {k: e for k, e in (payload.get("sources") or {}).items() if "payload" not in e}
    for section in (*SECTIONS, "pages", "forms"):
        for key, e in (payload.get(section) or {}).items():
            if isinstance(e, dict) and "payload" not in e:
                out |= (({rows_key(key, e): e["rows"]} if isinstance(e.get("rows"), dict) else {})
                    | {k: r for k, r in (e.get("reads") or {}).items() if isinstance(r, dict)})
    return out


def source(m: Model, entry: dict) -> dict:
    parameters = dict(entry["parameters"]) if "parameters" in entry else {k: v for k, v in entry.items() if k not in SOURCE_OWN}
    if entry.get("opensRows"):
        parameters["permission"] = entry["permission"]
    payload = over({"kind": "grid", "provider": provider_of({"parameters": parameters})}, {k: v for k, v in entry.items() if k in SOURCE})
    if isinstance(parameters.get("lookups"), dict):
        parameters["lookups"] = [{"name": n, **(v if isinstance(v, dict) else dict(zip(("field", "label"), v.split(".", 1))))}
            for n, v in parameters["lookups"].items()]
    parameters = m.with_names(over(m.asked(payload.get("provider")), parameters), payload.get("provider"))
    if parameters:
        payload["parameters"] = parameters
    return payload


ALL, CREATE, WRITES = "*", "record.create", {"record.create", "record.update", "record.save"}   # `*`: every field the form asks


class Asked(NamedTuple):
    """A line of a form that asks a field of its model, by the name it posts (PEMS.Application/Definitions/AskedField.cs)."""
    name: str
    slug: str
    read_only: bool


def asked_in(asked: list[Asked], differs: dict) -> list[Asked]:
    """The fields one way of the form asks, with what its mode differs in."""
    own = {k: v["readOnly"] for k, v in differs.items() if isinstance(v, dict) and "readOnly" in v}
    return [a._replace(read_only=own.get(a.name, a.read_only)) for a in asked if differs.get(a.name, a) is not None]


def saves_asked(handler: str | None, parameters: dict) -> bool:
    """True for a write that saves what the form asks: `map` is not said, or names `*`."""
    said = parameters.get("map")
    if handler not in WRITES:
        return False
    if isinstance(said, list):
        return ALL in said
    return all((p or {}).get("map") is None for p in (parameters, parameters.get("create"), parameters.get("update")))


def own_names(handler: str | None, asked: list[Asked]) -> dict:
    """The names a write takes from the form, each with its field; a line that is only shown is saved in a new record alone."""
    return {a.name: a.slug for a in asked if not a.read_only or handler == CREATE}


def with_asked(m: Model, handler: str | None, parameters: dict, asked: list[Asked]) -> dict:
    """The parameters of a write with its map written out."""
    own = own_names(handler, asked)
    if not own or parameters.get("model") != m.record or not saves_asked(handler, parameters):
        return m.with_map(parameters)
    said = m.with_map({**parameters, "map": [n for n in parameters.get("map") or [] if n != ALL]})["map"]
    return {**parameters, "map": over(own, said)}


def step(m: Model, s, asked: list[Asked]):
    """A step on the rows of the model names no model; `writes` lists the fields of the model it writes from the form fields that ask them; without either it
    writes what the form asks."""
    if not isinstance(s, dict):
        return s
    if m.record and s.get("handler") in ON_ROWS:
        s = {**s, "parameters": over({"model": m.record}, s.get("parameters") or {})}
    if "writes" not in s:
        parameters = with_asked(m, s.get("handler"), s.get("parameters") or {}, asked)
        return {**s, "parameters": parameters} if parameters else s
    posted = {a.slug: a.name for a in asked}
    names = {posted.get(slug) or m.filled(slug): slug for slug in s["writes"]}
    return {**{k: v for k, v in s.items() if k != "writes"},
        "parameters": {**(s.get("parameters") or {}), "map": {**names, **((s.get("parameters") or {}).get("map") or {})}},
            "values": {**{n: "field:" + n for n in names}, **(s.get("values") or {})}}


def action(m: Model, entry: dict, names: dict | None = None, asked: list[Asked] = ()) -> dict:
    entry = form_steps.whole_action(entry, m.record)
    parameters = dict(entry["parameters"]) if "parameters" in entry else {k: v for k, v in entry.items() if k not in ACTION_OWN}
    payload = {k: v for k, v in entry.items() if k in ACTION}
    handler = entry.get("handler") or ("action.steps" if "steps" in parameters else None)
    payload.setdefault("kind", "handler" if handler else "convention")
    if handler:
        payload["handler"] = handler
        if handler.startswith("record."):
            parameters = over({"model": m.record}, parameters)
    if handler == EXPORT and isinstance(parameters.get("columns"), list):
        parameters["columns"] = [line(c, lambda n: m.export_column(n, names or {}), "field") for c in parameters["columns"]]
    parameters = with_asked(m, handler, parameters, asked)
    if isinstance(parameters.get("steps"), list):
        parameters["steps"] = [step(m, s, asked) for s in parameters["steps"]]
    if parameters:
        payload["parameters"] = parameters
    return payload


# ---------------------------------------------------------------------------------------------------------------------- pages and forms
def rows_key(key: str, entry: dict) -> str:
    """The key of the source of the rows: its own, else that of the table, or of the page with -grid."""
    return (entry.get("rows") or {}).get("key") or (key if TABLE in entry else details_of(key) + "-grid")


import form_steps  # noqa: E402
