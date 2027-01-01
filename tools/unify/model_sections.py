"""The readable sections of a model, `list`, `form`, `detail` and `views` (docs/guidelines/14-four-kinds-structure.md, section 2a). a
page, form, source or action
in the member section of any container may be written the same short way (`HELD`): an entry without a `payload`.

An entry of a section is one page or form under its address, written without what the fields of the model already say. `expand` gives the documents the
engines read
(the same rule as ModelSections.cs; tools/unify/readable.py writes the entries). Standard library only.
"""
from __future__ import annotations

from functools import cached_property
from pathlib import Path
# noqa: F401
from section_words import (
    BLOCKS, DETAILS, FILTERED, FILTERS, FORM, INPUTS, LIST, LIST_PAGE, PART, STANDARD, TABLE, TILES, TITLED, WORDS, as_value,
    details_of, inputs, line, names_of,
    norm, over, parts_of, provider_of, same, shown_columns, size, standard, told, unsaid, whole_field, with_options,
)
from section_parts import list_args, list_part, shown_parts, with_list
from adopted_columns import column_of, short_storage, whole, whole_storage   # noqa: F401
from section_sources import (  # noqa: F401
    ACTION, ACTION_OWN, ALL, Asked, BUTTONS_COLUMN, CREATE, EXPORT, FIELD, Model, ON_ROWS, PAGES, Places, RECORD_LINE, SECTIONS, SOURCE, SOURCE_OWN, TEXTS,
    action, asked_in, own_names, rows_key, source, step, written_sources)

HELD = ("pages", "forms", "sources", "actions")   # the member sections whose entries may be short
MODES = ("create", "edit")
TABLES = "components"   # the member section of what such a list gives
ASKED = "asked"   # the one parameter of such a list: what the page asks of its rows, as the query of their address


FORM_OWN = inputs("model.form") - inputs("form")   # what an entry of `form` says itself
PAGE_OWN = inputs("model.page") - inputs("page") | {"args"}


# ---------------------------------------------------------------------------------------------------------------- sources and actions
def member(entry: dict, payload: dict, title, description=None) -> dict:
    title = entry.get("title") or title
    out = {"version": entry.get("version", 1), "title": title, "payload": payload}
    text = entry["description"] if "description" in entry else description or title
    if text is not None:
        out["description"] = text
    return out


def attached(m: Model, key: str, entry: dict, title) -> list[tuple[str, str, dict]]:
    """The sources and actions written in an entry: `rows` (the source of its rows), `reads` and `actions`, each by its key."""
    out = []
    if "rows" in entry:
        out.append(("sources", rows_key(key, entry), member(entry["rows"], source(m, entry["rows"]), title)))
    out += [("sources", k, member(e, source(m, e), title)) for k, e in (entry.get("reads") or {}).items()]
    return out + [("actions", k, member(e, action(m, e, m.names(key, entry.get("rows"))), title)) for k, e in (entry.get("actions") or {}).items()]


def shown_as(m: Model, at: Places, e: dict, names: dict, place: dict | None) -> dict:
    """What the component of a list is given: its rows, columns and buttons, and what the entry says in `args`."""
    columns = [line(c, lambda n: m.list_column(n, names, e.get("width")), "key") for c in e["columns"]]
    if "buttons" in e:
        in_row = {"inlineActions": e["buttonsInRow"]} if "buttonsInRow" in e else {}
        columns.append({**BUTTONS_COLUMN, "width": e.get("buttonsWidth", at.buttons_width), **in_row, "actions": [line(b, at.button, "key") for b in e["buttons"]]})
    columns = shown_columns(columns, e)
    rows = {"url": at.rows} if at.of_model else {}
    new = {"newUrl": at.new, "newLabel": e["new"]} if "new" in e else {}
    return over(list_args(at.key, e, place) | rows | {"columns": columns} | new, e.get("args") or {})


def table(m: Model, key: str, e: dict) -> dict:
    """A list that is no page: a component the pages name, with what they ask of its rows."""
    args = shown_as(m, Places.of_page(key), e, m.names(key, e.get("rows")), {LIST: e[TABLE]})
    args["url"] += "${%s}" % ASKED
    settings = over({}, e.get("settings") or {})
    return {"parameters": {ASKED: {"type": "string"}},
        "instances": [over({"id": TABLE, "component": e[TABLE], "settings": settings or None, "inputs": args}, {})]}


def page(m: Model, section: str, key: str, e: dict) -> dict:
    own = details_of(key)
    out = over({"layout": PAGES.get(section)}, {k: v for k, v in e.items() if k not in PAGE_OWN})
    names = m.names(key, e.get("rows"))
    if "parts" in e:
        e = {**e, "parts": part_shapes.whole_regions(e["parts"])}
    if isinstance(block := e.get("details"), dict) and "payload" not in block:
        out["details"] = {k: v for k, v in member(block, page(m, section, key + DETAILS, {k: v for k, v in block.items() if k != "version"}), None).items()
            if k != "version"}
    if "columns" in e:
        place = list_part(e.get("parts"))
        args = shown_as(m, Places.of_page(key), e, names, place)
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
                {"type": "link", "href": f"/f/{own}/{{{{params.id}}}}", "text": TEXTS["edit"]},
                {"type": "link", "href": "/p/" + own, "text": TEXTS["back"]}]}}]}
    elif "parts" in e:
        out["regions"] = shown_parts(with_lines(m, e["parts"]), lambda fields, source: [
            line(f, lambda n: m.detail_field(n, m.names_shown(source, names)), "key") for f in fields])
    return out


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
            given = {**given, "fields": [m.filter_line(f) for f in given["fields"]]}
        return {**p, "inputs": given}
    return {name: [part(p) for p in parts] if isinstance(parts, list) else parts for name, parts in regions.items()} if isinstance(regions, dict) else regions


def form(m: Model, key: str, e: dict, at: Places | None = None) -> list[tuple[str, str, dict]]:
    """The form and the actions its `save` lines hold: one form, or the two modes `create` and `edit`. `title` is the heading of the form, `name` the title of
    the definition when it differs. At the address of a model it opens in a dialog, and a way without a save of its own has the save of the model."""
    at = at or Places.of_page(key)
    carried, e = form_steps.carried(e, m), form_steps.whole_form(e, m)
    out = over({"openIn": "dialog", "columns": 2} if at.of_model else {"id": key, "columns": 2}, {k: v for k, v in e.items() if k not in FORM_OWN})
    saves = []

    def save(written: dict, default_key: str, differs: dict) -> dict:
        usual = at.named + "save" if at.of_model and "save" not in written else default_key
        block = over({"actionKey": usual}, {k: v for k, v in written.items() if k != "save"})
        if "save" in written:
            saves.append((block["actionKey"], written["save"], differs))
        return block

    if "create" in e or "edit" in e:
        out["modes"] = {mode: save(e[mode], at.named + mode, e[mode].get("fields") or {}) if isinstance(e[mode], dict) else e[mode]
            for mode in MODES if mode in e}
    else:
        out |= save({k: e[k] for k in ("save", "actionKey") if k in e}, key, {})
    lines = e.get("fields", []) if carried else e["fields"]
    out["fields"] = [m.form_line(f, e.get("requiredText"), at.of_model) for f in lines]
    if out.get("columns", 2) < 2:   # a wide field takes the one column
        out["fields"] = [{k: v for k, v in d.items() if k != "span" or isinstance(f, dict) and f.get("span")} for f, d in zip(lines, out["fields"])]
    asked = [Asked(d["name"], m.field_of(f), bool(d.get("readOnly"))) for f, d in zip(lines, out["fields"]) if m.field_of(f)]
    left = [(name, slug) for name, slug in carried if all(f["name"] != name for f in out["fields"])]
    asked += [Asked(name, slug, False) for name, slug in left if slug]
    out["fields"][:0] = [{**RECORD_LINE, "name": name} for name, _ in left]
    title = e.get("name") or form_title(out)
    return [("forms", key, member({**e, "title": title}, out, title)),
        *(("actions", k, member(a, action(m, a, m.names(key, e.get("rows")), asked_in(asked, d)), title)) for k, a, d in saves), *attached(m, key, e, title)]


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
            given = form(m, k, e) if section == "forms" else [("pages", k, member(e, page(m, section, k, e), None)),
                *attached(m, k, e, e["title"])] if section == "pages" \
                else [(section, k, member(e, source(m, e) if section == "sources" else action(m, e), None))]
            out += [(s, name, d, f"/{section}/{k}") for s, name, d in given]
    return out


def gives_screen(payload: dict, section: str, key: str) -> bool:
    """An entry under the key of its own model gives a screen (arrangements.py), no page, table or form."""
    head = payload.get("model") or {}
    return section != "views" and key.startswith(f"{head.get('module')}.{head.get('slug')}.")


def titled(doc: dict) -> dict:
    """The container with the title of every page, source and action that has none: that of the container, a page with its description too
    (SectionedDefinition.TextsIn)."""
    if "title" not in doc:
        return doc

    def texts(section, e):
        if not isinstance(e, dict) or "title" in e or TABLE in e:
            return e
        about = e.get("description") or (doc["title"] if section in HELD and section != "pages" else doc.get("description"))
        return {**e, "title": doc["title"], "description": about}
    payload = doc["payload"]
    filled = {s: {k: e if gives_screen(payload, s, k) else texts(s, e) for k, e in payload[s].items()} for s in (*PAGES, *HELD) if s != "forms"
        and isinstance(payload.get(s), dict)
              and (s in HELD or doc["kind"] == "model")}
    return {**doc, "payload": {**payload, **filled}}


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
            made = (None if section == FORM else (TABLES, k, member(e, table(m, k, e), None)) if TABLE in e
                else ("pages", k, member(e, page(m, section, k, e), None)))
            given = [made, *attached(m, k, e, e["title"])] if made else form(m, k, e)
            out += [(s, name, d, f"/{section}/{k}") for s, name, d in given]
    return out


def pages_of(kind: str, payload: dict) -> list[str]:
    """The addresses of the pages a container holds, as members or as entries."""
    return [*(payload.get("pages") or {}),
        *(k for s in PAGES if kind == "model" for k, e in (payload.get(s) or {}).items() if isinstance(e, dict) and TABLE not in e
        and not gives_screen(payload, s, k))]


def own_page(kind: str, payload: dict) -> str | None:
    """What a menu place without a target opens: the only page, beside the details page of a page it has (MenuSection.OwnTarget)."""
    pages = pages_of(kind, payload)
    own = [p for p in pages if not (p.endswith(DETAILS) and details_of(p) in pages)]
    return own[0] if len(own) == 1 else None


# the short parts read this file, so they come last
import form_steps  # noqa: E402
import part_shapes  # noqa: E402
