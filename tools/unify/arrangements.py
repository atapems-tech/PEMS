#!/usr/bin/env python3
"""The screens at the slug addresses of a model (`/m/x`), written in the model itself (docs/guidelines/14-four-kinds-structure.md, section 2a).

    python tools/unify/arrangements.py --convert services survey    # the list, form and detail screens of these modules move into their model
    python tools/unify/arrangements.py --compare <git revision>     # every screen and its actions now against that revision; answers 1 on a difference

An entry of `list`, `form` or `detail` whose key starts with the key of its own model and a dot gives the screen of that key. `expand` is the same rule as
ModelArrangements.cs; the converter refuses a screen that does not come back the same. Standard library only.
"""
from __future__ import annotations

import argparse
import json
import re
import sys
from collections import Counter

import convert as cv
import model_sections as ms
import part_shapes
import readable

PURPOSES = ["list", "form", "detail"]
OWN = {"title", "description", "version", "actions", "save", "fields", "new"}   # what an entry says itself
OF_SCREEN = {"purpose", "afterSave", "modes"}   # what the screen says beside its own form
DOCUMENT = ("module", "slug", "origin")   # what a file says and the screen itself does not
LIST = {"variant": "minimal", "fit": "viewport", "density": "compact"}
# a description that says nothing the title does not
FILLER = re.compile(r"^List of .+ \(page definition\)\.?$|\(one form, create and edit modes\)\.?$|^Details of an? ")
HEADERS = ms.STANDARD


def key_of(payload: dict) -> str | None:
    head = payload.get("model") or {}
    return f"{head['module']}.{head['slug']}" if head.get("module") and head.get("slug") else None


def is_own(payload: dict, section: str, key: str) -> bool:
    """True for an entry that gives a screen."""
    model = key_of(payload)
    return model is not None and section in PURPOSES and key.startswith(model + ".")


class Lines:
    """What the fields of the model say about a line of an entry."""

    def __init__(self, doc: dict):
        self.m, self.model = ms.Model(doc["key"], doc), key_of(doc["payload"])
        self.address = "/" + self.model.replace(".", "/")

    @staticmethod
    def names(name) -> dict:   # the column of the text of a lookup or a choice is headed by its field
        return {name: name[:-len("_label")]} if name and name.endswith("_label") else {}

    def column(self, name, width) -> dict:
        return self.m.list_column(name, self.names(name), width)

    def detail(self, name) -> dict:
        return self.m.label(name, self.names(name))

    def field(self, name) -> dict:
        out, field = self.m.form_field(name), self.m.fields.get(name) or {}
        if "choices" in field:
            out.pop("optionsFrom", None)   # the form lists the choices of the model itself
        return {**out, "kind": "text", "maxLength": 256} if field.get("type") == "user" else out   # a user is typed

    def button(self, name) -> dict:
        given = {"open": {"url": self.address + "/{id}", "method": "get"}, "edit": {"url": self.address + "/{id}/edit", "method": "get"},
                 "toggle": {"url": f"/a/{self.model}.toggle", "method": "post", "confirm": ms.WORDS["page.toggleQuestion"]}}
        given["details"] = given["open"]
        return {"key": name, **given.get(name, {"url": f"/f/{self.model}.{name}/{{id}}", "method": "get"})}


# ---------------------------------------------------------------------------------------------------------------------- what an entry gives
def screen_of(x: Lines, key: str, section: str, e: dict) -> tuple[dict, dict]:
    """The screen of an entry, and its actions, each with the fields it saves when it says none."""
    actions = {k: (a, []) for k, a in (e.get("actions") or {}).items()}
    screen = ms.over({"purpose": section}, {k: v for k, v in e.items() if k in OF_SCREEN})
    if isinstance(e.get("screen"), dict):
        screen = e["screen"]
    elif section != "form":
        if e.get("page") is None and e.get("parts") is None:
            return arrange(e, "columns", "key", screen), actions
        page = {"layout": section + "-page"}
        if "parts" in e:
            page["regions"] = ms.shown_parts(part_shapes.whole_regions(e["parts"]), lambda fields, _: [ms.line(f, x.detail, "key") for f in fields])
        else:
            page |= {"template": "entity-list", "args": list_of(x, e)}
        screen["page"] = ms.over(page, e.get("page") or {})
    elif {"create", "edit", "actionKey", "save"} & set(e):
        screen["form"] = form_of(x, key, e, actions)
    else:
        screen = arrange(e, "fields", "name", screen)
    return screen, actions


def list_of(x: Lines, e: dict) -> dict:
    columns = [ms.line(c, lambda n: x.column(n, e.get("width")), "key") for c in e["columns"]]
    if "buttons" in e:
        columns.append({**ms.BUTTONS_COLUMN, "width": e.get("buttonsWidth", 220), "actions": [ms.line(b, x.button, "key") for b in e["buttons"]]})
    args = {"url": "/d/" + x.model, "viewsKey": x.model, "columns": columns, **LIST}
    if "new" in e:
        args |= {"newUrl": x.address + "/new", "newLabel": e["new"]}
    return ms.over(args, e.get("args") or {})


def arrange(e: dict, shown: str, name: str, screen: dict) -> dict:
    """The derived list, detail page or form with the lines of the entry: their names in order, and what a line changes on its derived one."""
    out = ms.over(screen, {k: v for k, v in e.items() if k not in OWN and k != shown})
    if "new" in e:
        out["newLabel"] = e["new"]
    written = e.get(shown, e.get("fields"))
    if written is not None:
        lines = [ms.line(line, lambda n: {name: n}, name) for line in written]
        out["fields"] = [line.get(name) for line in lines]
        if changed := {line[name]: {k: v for k, v in line.items() if k != name} for line in lines if len(line) > 1}:
            out["lines"] = changed
    return out


def form_of(x: Lines, key: str, e: dict, actions: dict) -> dict:
    out = {"openIn": "dialog", "columns": 2}
    lines = [(f, ms.line(f, x.field, "name")) for f in e.get("fields") or []]
    asked = [ms.Asked(d["name"], x.m.field_of(f), bool(d.get("readOnly"))) for f, d in lines if x.m.field_of(f)]

    def way(written: dict, name: str) -> dict:
        block = ms.over({"actionKey": name if "save" in written else x.model + ".save"}, {k: v for k, v in written.items() if k != "save"})
        if "save" in written:
            actions[block["actionKey"]] = written["save"], ms.asked_in(asked, written.get("fields") or {})
        return block

    if "create" in e or "edit" in e:
        out["modes"] = {mode: way(e[mode], f"{x.model}.{mode}") if isinstance(e[mode], dict) else e[mode] for mode in ms.MODES if mode in e}
    else:
        out |= way({k: e[k] for k in ("actionKey", "save") if k in e}, key) | {"title": e["title"]}   # a form of one way is headed by its title
    out = ms.over(out, {k: v for k, v in e.items() if k not in OWN | OF_SCREEN | set(ms.MODES)})
    return {**out, "fields": [line for _, line in lines]}


def expand(doc: dict) -> list[tuple[str, str, dict, str]]:
    """Every screen the entries give and its actions: (`screen` or `actions`, key, entry, pointer of the section entry)."""
    if key_of(doc["payload"]) is None:
        return []
    x, out = Lines(doc), []
    for section in PURPOSES:
        for key, e in (doc["payload"].get(section) or {}).items():
            if isinstance(e, dict) and is_own(doc["payload"], section, key):
                screen, actions = screen_of(x, key, section, e)
                title = e.get("title") or e["create"]["title"]
                out.append(("screen", key, ms.member({**e, "title": title}, screen, title), f"/{section}/{key}"))
                out += [("actions", k, ms.member(a, ms.action(x.m, a, asked=asked), title), f"/{section}/{key}") for k, (a, asked) in actions.items()]
    return out


# ------------------------------------------------------------------------------------------------------------------------------ the converter
def fold(doc: dict, old: dict) -> tuple[str, dict]:
    """The section and the entry of an old screen of the model."""
    x, screen, held = Lines(doc), {k: v for k, v in old["payload"]["screen"].items() if k not in DOCUMENT}, dict(old["payload"].get("actions") or {})
    if set(old["payload"]) - {"screen", "actions"}:
        raise cv.ConvertError(f"{old['key']} holds {sorted(old['payload'])}")
    section = screen["purpose"] if screen["purpose"] in PURPOSES else "form" if "form" in screen else "list"
    head, rest = {}, {k: v for k, v in screen.items() if k not in ("page", "form") and not (k == "purpose" and v == section)}
    if not ms.same(old.get("description"), old["title"]) and not FILLER.search((old.get("description") or {}).get("en", "")):
        head["description"] = old.get("description")   # null for none
    if old.get("version", 1) != 1:
        head["version"] = old["version"]

    def action(key: str) -> dict:
        member = held.pop(key)
        entry = readable.fold_action(x.m, member["payload"])
        if entry is None:
            raise cv.ConvertError(f"the action {key} of {old['key']} does not come back")
        return readable.fold_member(member, old["title"]) | entry

    if "form" in screen:
        head |= rest | fold_form(x, old["key"], dict(screen["form"]), held, action)
    elif "page" in screen:
        head |= rest | (fold_list(x, dict(screen["page"])) if section == "list" else fold_parts(x, section, dict(screen["page"])))
    else:
        shown = "fields" if section == "form" else "columns"
        head |= ({"new": rest.pop("newLabel")} if "newLabel" in rest else {}) | ({shown: rest.pop("fields")} if "fields" in rest else {}) | rest
    if not ms.same((head.get("create") or {}).get("title") if isinstance(head.get("create"), dict) else None, old["title"]):
        head = {"title": old["title"], **head}
    if held:
        head["actions"] = {k: action(k) for k in list(held)}
    return section, head


def header(column: dict) -> dict:
    """A column with the header the grid gives it when the definition has none (DefaultTexts.ColumnHeader)."""
    return column if "header" in column or column.get("type") == "actions" or column.get("key") not in HEADERS else {**column, "header": HEADERS[column["key"]]}


def fold_list(x: Lines, page: dict) -> dict:
    out, args = {}, dict(page.pop("args"))
    columns = list(args.pop("columns"))
    if page.pop("template") != "entity-list":
        raise cv.ConvertError(f"a list of {x.model} is no entity-list")
    if columns[-1].get("key") == "_actions":
        last = columns.pop()
        out["buttons"] = [readable.fold_line(b, x.button, "key") for b in last["actions"]]
        if last.get("width") != 220:
            out["buttonsWidth"] = last.get("width")
    if args.get("newUrl") == x.address + "/new" and "newLabel" in args:
        args.pop("newUrl")
        out = {"new": args.pop("newLabel"), **out}
    widths = [c["width"] for c in columns if "width" in c]
    width = max(set(widths), key=widths.count) if widths else None
    if width is not None and widths.count(width) > 1 and widths.count(width) > len(columns) - len(widths):
        out["width"] = width
    out["columns"] = [readable.fold_line(header(c), lambda n: header(x.column(n, out.get("width"))), "key") for c in columns]
    if more := readable.without({"url": "/d/" + x.model, "viewsKey": x.model, **LIST}, args):
        out["args"] = more
    return out | {"page": readable.without({"layout": "list-page"}, page)}


def fold_parts(x: Lines, section: str, page: dict) -> dict:
    parts = ms.shown_parts(page.pop("regions"), lambda fields, _: [readable.fold_line(f, x.detail, "key") for f in fields])
    more = readable.without({"layout": section + "-page"}, page)
    return ({"page": more} if more else {}) | {"parts": parts}


def fold_form(x: Lines, key: str, form: dict, held: dict, action) -> dict:
    fields, modes = form.pop("fields"), form.pop("modes", None)

    def way(block: dict, name: str) -> dict:
        save = {"save": action(block["actionKey"])} if block.get("actionKey") in held else {}
        return readable.without({"actionKey": name if save else x.model + ".save"}, block) | save

    if modes is not None:
        ways = {mode: way(b, f"{x.model}.{mode}") if isinstance(b, dict) else b for mode, b in modes.items()}
    else:
        form.pop("title")
        ways = {"actionKey": form["actionKey"]} | way({"actionKey": form.pop("actionKey")}, key)   # the marker of a form of one way
    return readable.without({"openIn": "dialog", "columns": 2}, form) | ways | {"fields": [readable.fold_line(like(f), x.field, "name") for f in fields]}


def like(field: dict) -> dict:
    """A form field with its kind as the model writes it; the engine reads a kind in any case."""
    return {**field, "kind": "dateTime"} if field.get("kind") == "datetime" else field


def settled(member: dict) -> dict:
    """A screen as the engine sees it: a header the grid gives itself is written out, a kind is in one case, a description that says nothing the title does
    not is left out."""
    member = json.loads(json.dumps(member))
    if ms.same(member.get("description"), member["title"]) or FILLER.search((member.get("description") or {}).get("en", "")):
        member.pop("description", None)
    screen = member["payload"]
    if isinstance(args := (screen.get("page") or {}).get("args"), dict) and "columns" in args:
        args["columns"] = [header(c) for c in args["columns"]]
    if "fields" in (screen.get("form") or {}):
        screen["form"]["fields"] = [like(f) for f in screen["form"]["fields"]]
    return member


def moves(doc: dict, docs: dict[str, dict]) -> str | None:
    """The model of a screen that shows one model at its slug addresses; a dashboard and a page over several models stay."""
    if doc["kind"] != "screen" or doc["payload"]["screen"].get("purpose") not in [*PURPOSES, "custom"]:
        return None
    home = f"model/{doc.get('appKey', 'core')}/{'.'.join(doc['key'].split('.')[:2])}.json"
    return home if home in docs and is_own(docs[home]["payload"], "list", doc["key"]) else None


def convert_modules(modules: list[str]) -> None:
    base, docs, gone = cv.ROOT / cv.DEFS, readable.load(), {}
    for path, doc in list(docs.items()):
        if doc["key"].split(".")[0] not in modules or not (home := moves(doc, docs)):
            continue
        section, entry = fold(docs[home], doc)
        docs[home]["payload"].setdefault(section, {})[doc["key"]] = entry
        gone.setdefault(home, []).append(path)
        before = {k: v for k, v in served({path: doc}).items()}
        now = {k: v for k, v in served({home: docs[home]}).items() if k in before}
        if [k for k in before if not ms.same(before[k], now.get(k))]:
            raise cv.ConvertError(f"{doc['key']} does not come back:\n{ms.norm(before)}\n{ms.norm(now)}")
    paths = [p for of in gone.values() for p in of]
    for home in gone:
        doc = docs[home]
        for section in PURPOSES:
            if section in doc["payload"]:
                doc["payload"][section] = dict(sorted(doc["payload"][section].items(), key=lambda e: isinstance(e[1], dict)))
        doc["payload"] = {s: doc["payload"][s] for s in cv.SECTION_ORDER["model"] if s in doc["payload"]}
        (base / home).write_text(readable.written(doc) + "\n", encoding="utf-8", newline="\n")
    for path, doc in docs.items():
        listed = ((doc["payload"].get("contents") or {}).get("screens") or []) if doc["kind"] == "module" else []
        if keys := [docs[p]["key"] for p in paths if docs[p]["key"] in listed]:
            text = readable.without_screens((base / path).read_text(encoding="utf-8-sig"), keys)
            (base / path).write_text(text, encoding="utf-8", newline="\n")
    for path in paths:
        (base / path).unlink()
    print(f"{len(paths)} screens moved into {len(gone)} models")


# ------------------------------------------------------------------------------------------------------------------------------ the proof
def served(containers: dict[str, dict]) -> dict[tuple[str, str], dict]:
    """Every screen the engines get, from a file or from an entry, with the actions beside it."""
    out = {}

    def add(kind: str, key: str, member: dict, app: str) -> None:
        if (kind, key) in out:
            raise cv.ConvertError(f"{kind} {key} stands twice")
        out[(kind, key)] = {**(settled(member) if kind == "screen" else member), "appKey": app}

    for doc in containers.values():
        app = doc.get("appKey", "core")
        if doc["kind"] == "screen":
            head = doc["payload"]["screen"]
            if cv.origin_of(doc).get("kind") != "screen":
                continue
            add("screen", doc["key"],
                {**{k: doc[k] for k in ("version", "title", "description") if k in doc}, "payload": {k: v for k, v in head.items() if k not in DOCUMENT}}, app)
            for key, member in (doc["payload"].get("actions") or {}).items():
                add("actions", key, member, app)
        elif doc["kind"] == "model":
            for kind, key, member, _ in expand(doc):
                add(kind, key, member, app)
    return out


def compare(ref: str) -> int:
    from spare import lean   # it reads this module
    before, now = lean(served(readable.load(ref))), lean(served(readable.load()))
    differ = [at for at in sorted({*before, *now}) if not ms.same(before.get(at), now.get(at))]
    for at in differ:
        print("DIFFERENT", *at, "" if at in before and at in now else "(new)" if at in now else "(gone)")
    print(f"{len(now)} compared with {ref}: {dict(Counter(k for k, _ in now))}; {len(differ)} differences")
    return 1 if differ else 0


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--convert", nargs="+", metavar="MODULE")
    parser.add_argument("--compare", metavar="REVISION")
    args = parser.parse_args()
    if args.convert:
        convert_modules(args.convert)
    return compare(args.compare) if args.compare else 0


if __name__ == "__main__":
    sys.exit(main())
