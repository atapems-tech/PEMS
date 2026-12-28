"""The old members of a model as short entries: what differs from the defaults the engine gives. Standard library only."""
from __future__ import annotations

import convert as cv
import model_sections as ms

def without(default: dict, full: dict) -> dict:
    """The reverse of `over`: only what differs."""
    out = {k: v for k, v in full.items() if k not in default or not ms.same(default[k], v)}
    out.update({k: None for k in default if k not in full})
    return out


def fold_line(full: dict, default_of, name: str):
    if not isinstance(full, dict) or name not in full:
        return full
    rest = without(default_of(full.get(name)), full)
    rest.pop(name, None)
    return full[name] if not rest else {name: full[name], **rest}


def fold_member(old: dict, title, description=None) -> dict:
    out = {}
    if not ms.same(old["title"], title):
        out["title"] = old["title"]
    if "description" not in old:
        out["description"] = None
    elif not ms.same(old["description"], description or old["title"]):
        out["description"] = old["description"]
    if old.get("version", 1) != 1:
        out["version"] = old["version"]
    return out


def short_lookups(given: dict) -> None:
    """The lookups as name: field.label, when each says only that. Names of two letters alone stay a list: such an object reads as a text by language."""
    rows = given.get("lookups")
    if isinstance(rows,
            list) and rows and all(isinstance(x, dict) and set(x) == {"name", "field", "label"} and all(isinstance(v, str) for v in x.values())
            and "." not in x["field"] for x in rows) \
            and len({x["name"] for x in rows}) == len(rows) and any(len(x["name"]) != 2 for x in rows):
        given["lookups"] = {x["name"]: x["field"] + "." + x["label"] for x in rows}


def fold_source(m: ms.Model, p: dict) -> dict | None:
    out = {k: v for k, v in p.items() if k in ms.SOURCE - {"kind", "provider"}}
    if p.get("kind") != "grid":
        out["kind"] = p.get("kind")
    if p.get("provider") != ms.provider_of({"parameters": p.get("parameters") or {}}):
        out["provider"] = p.get("provider")
    given = dict(p.get("parameters") or {})
    given = without(m.asked(p.get("provider")), given)
    short_lookups(given)
    out.update({"parameters": given} if set(given) & ms.SOURCE_OWN else given)
    return out if ms.same(ms.source(m, out), p) else None


def fold_action(m: ms.Model, p: dict, names: dict | None = None) -> dict | None:
    out = {k: v for k, v in p.items() if k in ms.ACTION - {"kind"}}
    given, handler = dict(p.get("parameters") or {}), p.get("handler")
    if handler and handler != "action.steps":
        out["handler"] = handler
    if (handler or "").startswith("record."):
        given = without({"recordType": m.record}, given)
    if handler == ms.EXPORT and isinstance(given.get("columns"), list):
        given["columns"] = [fold_line(c, lambda n: m.export_column(n, names or {}), "field") for c in given["columns"]]
    if isinstance(given.get("map"), dict) and given["map"] and all(k == v for k, v in given["map"].items()):
        given["map"] = list(given["map"])
    out.update({"parameters": given} if set(given) & ms.ACTION_OWN else given)
    return out if ms.same(ms.action(m, out, names), p) else None


def shown_list(regions) -> dict | None:
    """The part of a page that is its list: its one list page, else its one grid. None on a page of one record, or when the page is about rows of another
    record."""
    parts = ms.parts_of(regions)
    if any(p.get("component") in ONE_RECORD for p in parts):
        return None
    grids = [p for p in parts if p.get("component") in LISTS and isinstance((p.get("inputs") or {}).get("columns"), list)]
    chosen = [p for p in grids if p["component"] == ms.LIST_PAGE] or grids
    return chosen[0] if len(chosen) == 1 and "params.id" not in str(chosen[0]["inputs"].get("url")) else None


def list_url(page: dict) -> str | None:
    """The source of the rows of a list page or a table, by key."""
    if "instances" in page:
        return str((page["instances"][0].get("inputs") or {}).get("url") or "").removeprefix("/d/").removesuffix(ASKED) or None
    args = page.get("args") if page.get("template") == "entity-list" else (shown_list(page.get("regions")) or {}).get("inputs")
    return str((args or {}).get("url") or "").removeprefix("/d/").split("?")[0] or None


def fold_list(m: ms.Model, key: str, out: dict, args: dict, names: dict, place: dict | None) -> None:
    """Writes what the component of a list is given into its entry: columns, buttons, and the rest as `args`."""
    args, columns = dict(args), list(args["columns"])
    args.pop("columns")
    if columns and ms.same({k: v for k, v in columns[-1].items() if k not in ("actions", "width")}, ms.BUTTONS_COLUMN):
        last = columns.pop()
        out["buttons"] = [fold_line(b, lambda n: m.button(n, key), "key") for b in last["actions"]]
        if last.get("width") != 260:
            out["buttonsWidth"] = last.get("width")
    widths = [c.get("width") for c in columns]
    width = max(set(widths), key=widths.count) if widths else None
    if width is not None and widths.count(width) > 1:
        out["width"] = width
    out["columns"] = [fold_line(c, lambda n: m.list_column(n, names, out.get("width")), "key") for c in columns]
    if args.get("newUrl") == "/f/" + key and "newLabel" in args:
        out["new"] = args.pop("newLabel")
        args.pop("newUrl")
    rest = without(ms.list_args(key, out, place), args)
    if rest:
        out["args"] = rest


def fold_table(m: ms.Model, key: str, old: dict, rows: dict | None) -> dict:
    """The entry of a table, which pages show by its key."""
    (part,) = old["payload"]["instances"]
    out = fold_member(old, None) | {ms.TABLE: part["component"]} | ({"rows": rows} if rows is not None else {})
    settings = without(ms.LOOK.get(part["component"], {}), part.get("settings") or {})
    if settings:
        out["settings"] = settings
    fold_list(m, key, out, {**part["inputs"], "url": part["inputs"]["url"].removesuffix(ASKED)}, m.names(key, rows), {ms.LIST: part["component"]})
    return out


def fold_page(m: ms.Model, section: str, key: str, old: dict, rows: dict | None) -> dict:
    """The entry of a page; `rows` is the folded source of its rows when the entry holds it."""
    p, own = dict(old["payload"]), ms.details_of(key)
    out = fold_member(old, None)
    if rows is not None:
        out["rows"] = rows
    names = m.names(key, rows)
    args, regions, place = p.pop("args", None), p.pop("regions", None), None
    if section == "list" and (shown := shown_list(regions)) is not None:
        place = {ms.LIST if k == "component" else k: v for k, v in shown.items() if k != "inputs"}
        args, regions = shown["inputs"], {n: [place if x is shown else x for x in parts] if isinstance(parts, list) else parts for n, parts in regions.items()}
    if (place or p.get("template") == "entity-list") and isinstance(args, dict) and isinstance(args.get("columns"), list):
        p.pop("template", None)
        fold_list(m, key, out, args, names, place)
    elif args is not None:
        out["args"] = args
    if regions is not None:
        record = (((regions.get("content") or [{}])[0].get("inputs") or {}).get("fields")) if isinstance(regions, dict) else None
        if isinstance(record, list) and ms.same(ms.page(m, section, key, {"record": record}).get("regions"), regions):
            out["record"] = [fold_line(f, lambda n: m.detail_field(n, names), "key") for f in record]
        else:
            out["parts"] = ms.shown_parts(regions, lambda fields, source: [
                fold_line(f, lambda n: m.detail_field(n, m.names_shown(source, names)), "key") for f in fields])
    return out | without(ms.over({"layout": ms.PAGES.get(section), "route": key}, {}), p)


def fold_form(m: ms.Model, key: str, old: dict, save_of) -> dict:
    """The entry of a form; `save_of(action key)` gives the folded action when the form holds it."""
    p = dict(old["payload"])
    text = fold_member(old, ms.form_title(p))
    out = {("name" if k == "title" else k): v for k, v in text.items()}

    def save(block: dict, default_key: str) -> dict:
        action_key = block.get("actionKey")
        block = without({"actionKey": default_key}, block)
        held = save_of(action_key) if action_key else None
        return block | ({"save": held} if held is not None else {})

    fields, modes = p.pop("fields"), p.pop("modes", None)
    if isinstance(modes, dict) and modes and set(modes) <= set(ms.MODES):
        out |= {mode: save(b, f"{key}-{mode}") if isinstance(b, dict) else b for mode, b in modes.items()}
    else:
        if modes is not None:
            p["modes"] = modes
        out |= save({k: p.pop(k) for k in ("actionKey",) if k in p}, key)
    out["fields"] = [fold_line(f, m.form_field, "name") for f in fields]
    return without({"id": key, "columns": 2}, p) | out


ASKED = "${%s}" % ms.ASKED
LISTS = (ms.LIST_PAGE, "data-grid")
ONE_RECORD = ("record-view", "state-bar")


def places(doc: dict) -> list[dict]:
    """The menu places of a model or a screen, each with what it opens written out."""
    menu = doc["payload"].get("menu")
    if not menu or doc["kind"] == "module":
        return []
    own = ms.own_page(doc["kind"], doc["payload"])
    opens = {"page": own} if own else {doc["kind"]: doc["key"]}
    return [p if any(t in p for t in cv.MENU_TARGETS) else {**p, **opens} for p in menu.get("links") or [menu]]


def written_records(action: dict, records: dict[str, str]) -> set[str | None]:
    """The models an action writes field by field: itself, or its steps."""
    p = action.get("parameters") or {}
    blocks = [p, *((s.get("parameters") or {}) for s in p.get("steps") or [] if isinstance(s, dict))]
    return {records.get(b["recordType"]) for b in blocks if "recordType" in b and isinstance(b.get("map"), dict)}


def open_lists(doc: dict) -> None:
    """Writes out the list entries that hold their columns inside a part, so that they are folded again with `columns` of their own."""
    lists = doc["payload"].get("list") or {}
    hidden = {k for k, e in lists.items() if isinstance(e, dict) and "columns" not in e and shown_list(e.get("parts"))}
    for section, key, member, at in ms.expand(doc["key"], doc):
        if at.startswith("/list/") and at.removeprefix("/list/") in hidden:
            doc["payload"].setdefault(section, {})[key] = member
    for key in hidden:
        lists.pop(key)
