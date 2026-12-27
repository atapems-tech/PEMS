#!/usr/bin/env python3
"""SCRUM-1446: the short way to write a table, a grid, a record or the filters among the parts of a page, the same rules as
PEMS.Application/Definitions/PartShapes.cs.

    python tools/unify/part_shapes.py --write [module ...]    # writes the parts of the containers short (of every module when none is named)
    python tools/unify/part_shapes.py --check [module ...]    # answers 1 when a part could be shorter

- the part names in `table`, `grid` or `record` the address it shows, in place of its component; the settings, inputs and bindings such a part always has are
the default;
- what else the component is given (columns, fields, title) stands on the part itself, and its id is `inputId`, or the id of the part;
- the fields of the filters stand in `filters`; a field shows the value of the page of its own name, and names in `source` the address its choices are read
from;
- the buttons of the rows stand in `buttons`, as in a list; one that names no method posts to an action (/a/) and opens anything else.

Each part is kept short only when it gives back the same part. Standard library only.
"""
from __future__ import annotations

import sys

import filtered_parts
import section_words as ms
from section_words import size

SHOWN = "$"   # stands for the address the part names
KINDS = {
    "table": {"component": ms.TITLED, "inputs": {"url": SHOWN, "idField": "id", "density": "compact"}},
    "grid": {"component": "data-grid", "settings": ms.LOOK["data-grid"], "inputs": {"url": SHOWN}},
    "record": {"component": "record-view", "bindings": {"record": {"source": SHOWN, "idField": "id", "id": "{{params.id}}"}}},
}
FILTERS, PAGE_FILTERS = "filters", "page-filters"
CHOICES = {"valueField": "value"}   # what the choices of a filter have when the field says nothing else
CHOICE = ("source", "valueField", "labelField", "searched")
BUTTONS, WIDTH, WIDE = "buttons", "buttonsWidth", 260   # as in a list
INPUT_ID = "inputId"   # the id the component is given when it is not the id of the part
ACTIONS = {"key": "_actions", "type": "actions", "sortable": False, "filterable": False}
HELD = ("settings", "inputs", "bindings")
# what a part says itself; the rest is what its component is given
OWN = ms.PART | {*KINDS, FILTERS, "list", "blocks", "tiles", ms.FILTERED, "source", BUTTONS, WIDTH, INPUT_ID}


def whole_part(part):
    """The part with everything written out."""
    kind = (next((k for k in (*KINDS, FILTERS) if isinstance(part.get(k), list if k == FILTERS else str)), None) if isinstance(part, dict)
        and "component" not in part else None)
    if kind is None or not all(isinstance(part.get(h) or {}, dict) for h in HELD):
        return part   # the list of the entry, the texts and the tiles are read by model_sections.py; the check of the page says what is wrong
    given = {"id": part.get(INPUT_ID, part.get("id")), **(part.get("inputs") or {}), **{k: v for k, v in part.items() if k not in OWN}}
    if isinstance(part.get(BUTTONS), list) and isinstance(given.get("columns"), list):
        given["columns"] = [*given["columns"], {**ACTIONS, "width": part.get(WIDTH, WIDE), "actions": [button(b) for b in part[BUTTONS]]}]
    out = {k: v for k, v in part.items() if k in ms.PART and k not in HELD} | {"component": component(kind)}
    for held, written in (("settings", part.get("settings") or {}), ("inputs", given), ("bindings", part.get("bindings") or {})):
        if full := ms.over(default_of(kind, held, part[kind]), written):
            out[held] = full
    return out


def component(kind: str) -> str:
    return PAGE_FILTERS if kind == FILTERS else KINDS[kind]["component"]


def default_of(kind: str, held: str, shown) -> dict:
    """The settings, inputs or bindings of a kind, with the address (or the fields of the filters) in them."""
    if kind == FILTERS:
        choices = [ms.over(CHOICES, {"field": f.get("name")} | {k: f[k] for k in CHOICE if k in f}) for f in shown if isinstance(f, dict) and "source" in f]
        return {"inputs": {"fields": [whole_filter(f) for f in shown]}, "bindings": {"filterOptions": choices} if choices else {}}.get(held) or {}
    def go(node):
        return {k: go(v) for k, v in node.items()} if isinstance(node, dict) else shown if node == SHOWN else node
    return go(KINDS[kind].get(held) or {})


def whole_filter(written):
    """A field of the filters without its choices, with the value of the page of its name."""
    return (ms.over({"value": "{{params.%s}}" % written.get("name")}, {k: v for k, v in written.items() if k not in CHOICE}) if isinstance(written, dict)
        else written)


def button(written):
    if not isinstance(written, dict) or "method" in written or not isinstance(written.get("url"), str):
        return written
    return {**written, "method": "post" if written["url"].startswith("/a/") else "get"}


def whole_regions(regions):
    """The regions of a page with every part written out."""
    return change_parts(filtered_parts.whole_regions(regions), whole_part)


def whole(doc: dict) -> dict:
    """The container with the parts of its components and of the page of its screen written out, and the lists that follow the filters of their page."""
    doc = {**doc, "payload": filtered_parts.whole_lists(doc["payload"])}
    return in_sections(doc, whole_part, whole_regions)


def in_sections(doc: dict, part, regions) -> dict:
    def made(holder):
        if not isinstance(holder, dict):
            return holder
        change = {"regions": regions, "instances": lambda parts: [part(p) for p in parts] if isinstance(parts, list) else parts}
        return {k: change[k](v) if k in change else v for k, v in holder.items()}
    payload = dict(doc["payload"])
    if isinstance(screen := payload.get("screen"), dict) and "page" in screen:
        payload["screen"] = {**screen, "page": made(screen["page"])}
    if isinstance(components := payload.get("components"), dict):
        payload["components"] = {k: {**c, "payload": made(c["payload"])} if isinstance(c, dict) and "payload" in c else c for k, c in components.items()}
    return {**doc, "payload": payload}


def change_parts(regions, change):
    return {name: [change(p) for p in parts] if isinstance(parts, list) else parts for name, parts in regions.items()} if isinstance(regions, dict) else regions


# ------------------------------------------------------------------------------------------------------------------------------ writing short
def short_part(part):
    """The shortest way to write a part."""
    if isinstance(part, dict) and ms.FILTERED in part:   # the filters it follows are read before the part is written out
        return short_part({k: v for k, v in part.items() if k != ms.FILTERED}) | {ms.FILTERED: part[ms.FILTERED]}
    full = whole_part(part)
    kind = next((k for k in (*KINDS, FILTERS) if isinstance(full, dict) and component(k) == full.get("component")), None)
    new = short_as(full, kind) if kind and all(isinstance(full.get(h) or {}, dict) for h in HELD) else None
    return new if new and ms.same(whole_part(new), full) and size(new) < size(part) else part


def short_as(full: dict, kind: str) -> dict | None:
    """The part written as its kind; None when it does not say what it shows in the one way of the kind."""
    held = {h: dict(full.get(h) or {}) for h in HELD}
    record, inputs = held["bindings"].get("record"), held["inputs"]
    if kind == FILTERS:
        shown = short_filters(inputs.get("fields"), held["bindings"].get("filterOptions") or [])
    else:
        shown = (record.get("source") if isinstance(record, dict) else None) if "bindings" in KINDS[kind] else inputs.get("url")
    if not isinstance(shown, list if kind == FILTERS else str):
        return None
    out = {"id": full.get("id"), kind: shown} | {k: v for k, v in full.items() if k not in HELD and k != "component"}
    if (own := inputs.pop("id", None)) != full.get("id"):
        out[INPUT_ID] = own
    columns, buttons = inputs.get("columns"), {}
    if isinstance(columns, list) and columns and isinstance(last := columns[-1], dict) and {**last,
            **ACTIONS} == last and last.keys() - ACTIONS.keys() == {"width", "actions"} and isinstance(last["actions"], list):
        inputs["columns"] = columns[:-1]
        buttons = {BUTTONS: [short_button(b) for b in last["actions"]]} | ({WIDTH: last["width"]} if last["width"] != WIDE else {})
    for h in HELD:
        default = default_of(kind, h, shown)
        held[h] = {k: v for k, v in held[h].items() if k not in default or not ms.same(default[k], v)} | {k: None for k in default if k not in held[h]}
    beside = {k: held["inputs"].pop(k) for k in list(held["inputs"]) if k not in OWN}
    return out | {h: v for h, v in held.items() if v} | beside | buttons


def short_filters(fields, choices) -> list | None:
    """The fields of the filters with their choices on them; None when they are of another shape."""
    if not isinstance(fields, list) or not all(isinstance(x, dict) for x in [*fields, *choices]):
        return None
    of = {c.get("field"): {k: v for k, v in c.items() if k != "field" and CHOICES.get(k) != v} for c in choices}
    return [{k: v for k, v in f.items() if (k, v) != ("value", "{{params.%s}}" % f.get("name"))} | ({} if "value" in f else {"value": None})
        | of.get(f.get("name"), {}) for f in fields]


def short_button(written):
    less = {k: v for k, v in written.items() if k != "method"} if isinstance(written, dict) else written
    return less if ms.same(button(less), written) else written


def short(doc: dict) -> dict:
    """The container with every part written short."""
    def go(node):
        if isinstance(node, list):
            return [go(x) for x in node]
        return {k: change_parts(v, short_part) if k == "parts" else go(v) for k, v in node.items()} if isinstance(node, dict) else node
    return in_sections({**doc, "payload": go(doc["payload"])}, short_part, lambda regions: change_parts(regions, short_part))


if __name__ == "__main__":
    import shorten
    sys.exit(shorten.shape_files(short, "a part", __doc__))
