#!/usr/bin/env python3
"""Takes out what says nothing new: a property that holds just what the engine takes when it is missing.

    python tools/unify/spare.py --write [module ...]    # over the containers of these modules, or over all
    python tools/unify/spare.py --check                 # answers 1 when a container still says something spare
    python tools/unify/spare.py --saved                 # with one of the two: the values each rule takes out

`lean` is the one table of these defaults; each names the line of the engine that gives it. A property leaves a file only when the definitions the file gives
are the same without it, both read
lean: where a line of a model, a list or a form would then take another default, it stays. Standard library only.
"""
from __future__ import annotations

import argparse
import json
import re
import sys
from collections import Counter

import arrangements as ar
import convert as cv
import model_sections as ms
import readable as rd
import shorten
import part_shapes
import shared_pieces
import step_shapes
from section_words import DEFAULT_TEXTS as STANDARD, STATES

GRID = {"idField": "id", "pageSize": 100, "height": 480, "selectable": False}                 # DataGridOptions.cs: DataGridOptions
COLUMN = {"type": "text", "width": 140, "sortable": True, "filterable": True}                 # DataGridOptions.cs: GridColumn
ROW_ACTION = {"method": "get", "tone": "secondary"}                                           # DataGridOptions.cs: GridRowAction
DEFAULTS = {"data-grid": GRID, "button": {"tone": "primary"}, "action-button": {"tone": "primary"}}   # ButtonOptions.cs, ActionButtonOptions.cs


def templates() -> dict[str, dict]:
    """The defaults the components of the product declare for their parameters (ComponentDefinitions.Bind takes one for a parameter left out)."""
    return {key: {n: p["default"] for n, p in c["payload"]["parameters"].items() if "default" in p} for key, c in cv.ADMIN["components"].items()}


TEMPLATES = templates()


def grid_texts() -> dict[str, dict]:
    """The texts of a grid that writes none (DataGridOptions.cs: GridTexts, each optional)."""
    text = (cv.ROOT / "PEMS.UI/Components/DataGridOptions.cs").read_text(encoding="utf-8-sig")
    text = text[text.index("record GridTexts"):text.index("GridTexts Default")]
    return {name[0].lower() + name[1:]: {"en": en, "fa": fa}
        for name, en, fa in re.findall(r'TranslatableText (\w+) .*?Of\(\("en", "(.*?)"\), \("fa", "(.*?)"\)\);', text)}


GRID_TEXTS = grid_texts()


def spare(doc: dict, short: bool = False):
    """Every spare property of a container, or of a definition one gives: the rule, the object that holds it, and its name. In a file (`short`) also the
    lists, buttons and blocks that name no
    component are looked at: `without_spare` tries what it finds there."""
    def equal(rule, holder, defaults):
        yield from ((f"{rule} {name}", holder, name) for name, value in defaults.items() if name in holder and ms.same(holder[name], value))

    def each(rule, lines, defaults):
        for line in lines if isinstance(lines, list) else ():
            if isinstance(line, dict):
                yield from equal(rule, line, defaults(line))

    def row_actions(lines):
        yield from each("row action", lines, lambda a: ROW_ACTION | {"label": STANDARD["rowActions"].get(a.get("key"))})

    def header(column):   # DefaultTexts.cs: ColumnHeader, by the whole key; a header of null is one left out
        return column.get("header") and (STANDARD["texts"]["actionsColumn"] if column.get("type") == "actions" else STANDARD["columns"].get(column.get("key")))

    def grid(columns):
        yield from each("column", columns, lambda c: COLUMN | {"header": header(c)})
        for column in columns if isinstance(columns, list) else ():
            if isinstance(column, dict):
                yield from row_actions(column.get("actions"))

    def texts(given):
        written = given.get("texts")
        if isinstance(written, dict) and all(ms.same(GRID_TEXTS.get(name), text) for name, text in written.items()):
            yield "grid texts", given, "texts"
        elif isinstance(written, dict):
            yield from equal("grid text", written, GRID_TEXTS)

    def blocks(lines):   # ContentBlocksOptions.cs: ContentBlock.Type
        yield from each("block", lines, lambda b: {"type": "link" if "href" in b else "heading" if "level" in b else "text"})

    def part(node):
        name = node.get("component") or node.get("template")
        if not isinstance(name, str):
            return
        name = name.removeprefix("def:")
        for given in (node.get(at) for at in ("inputs", "settings", "args")):
            if isinstance(given, dict):
                yield from equal(name, given, TEMPLATES.get(name) or DEFAULTS.get(name) or {})
                if name in ("data-grid", "related-table", "entity-list") and not short:
                    yield from grid(given.get("columns"))
                    yield from texts(given)
                if name == "content-blocks" and not short:
                    yield from blocks(given.get("blocks"))

    def tabs(parts):   # PageRenderer.cs: WriteRegionInstancesAsync reads the button of a tab from its first part, before it asks who may see a part
        first = {}
        for tab in (p["tab"] for p in parts if isinstance(p, dict) and isinstance(p.get("tab"), dict)):
            if isinstance(tab.get("key"), str) and first.setdefault(tab["key"], tab) is not tab:
                yield from equal("later tab", tab,
                    {k: v for k, v in first[tab["key"]].items() if k in ("label", "icon", "default", "hideWhenEmpty") or k == "showCount" and v})

    def walk(node):
        if isinstance(node, list):
            yield from tabs(node)
        if isinstance(node, dict):
            yield from part(node)
            if isinstance(node.get("tab"), dict):
                yield from equal("tab", node["tab"], {"showCount": False})   # PageRenderer.cs: data-show-count
            if isinstance(record := (node.get("bindings") or {}).get("record"), dict) and not record.get("first"):   # PageBindings.cs: RecordAsync
                yield from equal("record", record, {"idField": "id", "id": "{{params.id}}"})
            if short:
                yield from grid(node.get("columns"))
                yield from row_actions(node.get("buttons"))
                yield from blocks(node.get("blocks"))
                yield from texts(node)
                if "columns" in node:   # a list: its width goes to the columns without one, its args and settings to the grid
                    yield from equal("list", node, {"width": COLUMN["width"]})
                    for given in ("args", "settings"):
                        if isinstance(node.get(given), dict) and not node.get("template"):
                            yield from equal("list", node[given], TEMPLATES["entity-list"] | DEFAULTS["data-grid"])
                    if isinstance(node.get("rows"), dict):
                        yield from equal("rows", node["rows"], {"title": node.get("title")})
        for below in node.values() if isinstance(node, dict) else node if isinstance(node, list) else ():
            yield from walk(below)

    def states(lines):   # StandardTexts.cs: WriteStates
        yield from each("state", lines, lambda line: {"title": STATES.get(line.get("slug"))})

    payload = doc["payload"]
    yield from walk(payload)
    if short and doc.get("kind") == "flow":
        yield from (found for name in ("statuses", "transitions") for found in states(payload.get(name)))
    if short and doc.get("kind") == "model" and isinstance(payload.get("fields"), list):
        yield from (found for field in payload["fields"] if isinstance(field, dict) for found in states(field.get("choices")))


def drop(doc: dict, chosen=None, short: bool = False) -> dict:
    """A copy without its spare properties, or without the chosen ones of them."""
    out = json.loads(json.dumps(doc))
    for at, (_, holder, name) in enumerate([*spare(out, short)]):
        if chosen is None or at in chosen:
            holder.pop(name, None)
    return out


def lean(served: dict) -> dict:
    """The served definitions (readable.given, arrangements.served) without what is spare in them."""
    return {at: {k: v for k, v in drop({**doc, "kind": doc.get("kind") or "screen"}).items() if k in doc} if isinstance(doc, dict) and "payload" in doc
        else doc for at, doc in served.items()}


def meaning(doc: dict) -> str:
    """What a container gives, read lean."""
    whole = rd.lengthened(step_shapes.whole(part_shapes.whole(shared_pieces.whole(doc))))
    tables = {("component", d["key"]): d for d in cv.unpack(whole) if d["kind"] == "component"}   # the lists other containers show
    return ms.norm([sorted((list(at), d) for at, d in lean(served).items()) for served in (rd.given({"x": whole}), ar.served({"x": whole}), tables)])


def size(node) -> int:
    """The values of a node: every object, list and single value counts one."""
    return 1 + sum(map(size, node.values() if isinstance(node, dict) else node if isinstance(node, list) else ()))


def _inside(node):
    """The identity of an object and of every object in it."""
    if isinstance(node, (dict, list)):
        yield id(node)
        for value in node.values() if isinstance(node, dict) else node:
            yield from _inside(value)


def without_spare(doc: dict) -> tuple[dict, Counter]:
    """The container without its spare properties, and the values each rule took out."""
    pieces, found, own = {*_inside(doc["payload"].get("shared"))}, [], []
    for rule, holder, name in spare(doc, short=True):
        if id(holder) not in pieces:   # who uses a shared piece may stand in another container
            own.append(len(found))
        found.append((rule, size(holder[name])))
    asked = meaning(doc) if found else ""

    def out(sure: list[int], more: list[int]) -> list[int]:
        """`sure` and all of `more` that can go too: a group that cannot is halved."""
        if not more or meaning(drop(doc, {*sure, *more}, short=True)) == asked:
            return sure + more
        half = len(more) // 2
        return sure if len(more) == 1 else out(out(sure, more[:half]), more[half:])

    gone = out([], own)
    saved = Counter()
    for at in gone:
        saved[found[at][0]] += found[at][1]
    return drop(doc, {*gone}, short=True) if gone else doc, saved


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("modules", nargs="*")
    what = ap.add_mutually_exclusive_group(required=True)
    what.add_argument("--write", action="store_true")
    what.add_argument("--check", action="store_true")
    ap.add_argument("--saved", action="store_true")
    a = ap.parse_args()
    sys.stdout.reconfigure(encoding="utf-8")
    docs, saved, spares = rd.files(), Counter(), []
    of = shorten.modules(docs)
    for path, doc in sorted(docs.items()):
        if a.modules and of[path] not in a.modules:
            continue
        new, less = without_spare(doc)
        if less:
            saved += less
            spares.append(path)
            if a.write:
                rd.write(new)
    print(f"{len(spares)} containers {'had' if a.write else 'have'} {sum(saved.values())} spare values", *(f"SPARE {p}" for p in spares if a.check), sep="\n")
    if a.saved:
        print(*(f"{n:6} {rule}" for rule, n in saved.most_common()), sep="\n")
    return 1 if a.check and spares else 0


if __name__ == "__main__":
    sys.exit(main())
