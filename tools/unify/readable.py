#!/usr/bin/env python3
"""SCRUM-1328: writes the old members of a model (`pages`, `forms`, `sources`, `actions`) as its readable sections (model_sections.py), and proves that nothing changed.

    python tools/unify/readable.py --convert corp-strategy erm     # the models of these modules, with the screens that show one of these models only
    python tools/unify/readable.py --compare <git revision>        # every definition and menu link now against that revision; answers 1 on a difference
    python tools/unify/readable.py --stays                         # tools/unify/old-members.md: every old member a model still has, with the reason

An entry is kept only when it gives back the same document; else the member stays as it is. Standard library only.
"""
from __future__ import annotations

import argparse
import json
import re
import subprocess
import sys
from collections import Counter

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


def fold_source(m: ms.Model, p: dict) -> dict | None:
    out = {k: v for k, v in p.items() if k in ms.SOURCE - {"kind", "provider"}}
    if p.get("kind") != "grid":
        out["kind"] = p.get("kind")
    if p.get("provider") != "record":
        out["provider"] = p.get("provider")
    given = dict(p.get("parameters") or {})
    given = without(m.asked(p.get("provider")), given)
    rows = given.get("lookups")
    if isinstance(rows, list) and rows and all(isinstance(x, dict) and set(x) == {"name", "field", "label"} and all(isinstance(v, str) for v in x.values()) and "." not in x["field"] for x in rows) \
            and len({x["name"] for x in rows}) == len(rows):
        given["lookups"] = {x["name"]: x["field"] + "." + x["label"] for x in rows}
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



def fold_page(m: ms.Model, section: str, key: str, old: dict, rows: dict | None) -> dict:
    """The entry of a page; `rows` is the folded source of its rows when the entry holds it."""
    p, own = dict(old["payload"]), ms.details_of(key)
    out = fold_member(old, None)
    if rows is not None:
        out["rows"] = rows
    names = m.names(key, rows)
    args, regions = p.pop("args", None), p.pop("regions", None)
    if p.get("template") == "entity-list" and isinstance(args, dict) and isinstance(args.get("columns"), list):
        p.pop("template")
        args, columns = dict(args), list(args["columns"])
        args.pop("columns")
        if columns and columns[-1].get("key") == "_actions" and ms.same({k: v for k, v in columns[-1].items() if k not in ("actions", "width")},
                                                                     {"key": "_actions", "type": "actions", "sortable": False, "filterable": False}):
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
        rest = without({"url": "/d/" + (rows or {}).get("key", key + "-grid"), "viewsKey": key, "variant": "minimal", "fit": "viewport", "density": "compact"}, args)
        if rest:
            out["args"] = rest
    elif args is not None:
        out["args"] = args
    if regions is not None:
        record = (((regions.get("content") or [{}])[0].get("inputs") or {}).get("fields")) if isinstance(regions, dict) else None
        if isinstance(record, list) and ms.same(ms.page(m, section, key, {"record": record}).get("regions"), regions):
            out["record"] = [fold_line(f, lambda n: m.detail_field(n, names), "key") for f in record]
        else:
            out["parts"] = ms.shown_parts(regions, lambda fields: [fold_line(f, lambda n: m.detail_field(n, names), "key") for f in fields])
    return out | without({"layout": ms.PAGES[section], "route": key}, p)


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


URL = re.compile(r"(?:^|[^A-Za-z0-9_])/(p|f|d|a|x)/([A-Za-z0-9][A-Za-z0-9._-]*)")
URL_SECTION = {"p": "pages", "f": "forms", "d": "sources", "a": "actions", "x": "sources"}
BUILT = re.compile(r"/(p|f|d|a|x)/\{\{params\.(\w+)[^}]*\}\}([A-Za-z0-9._-]*)")   # an address the page puts together from a parameter
GIVEN = re.compile(r"[?&;](\w+)=([A-Za-z0-9][A-Za-z0-9._-]*)")   # a parameter an address hands over
NO_KEY = {"recordType", "model", "slug", "field", "name", "id", "key", "type", "kind", "value"}   # properties that never hold the key of a source, an action or a form
MEMBERS = ["pages", "forms", "sources", "actions"]


def texts(node):
    """Every text of a document."""
    if isinstance(node, (dict, list)):
        for v in node.values() if isinstance(node, dict) else node:
            yield from texts(v)
    elif isinstance(node, str):
        yield node


def named(node, prop=None) -> set[tuple[str, str]]:
    """What a document names: by address (/p /f /d /a /x), or ("", key) by a property that may hold a key."""
    if isinstance(node, (dict, list)):
        return set().union(*(named(v, k) for k, v in node.items()) if isinstance(node, dict) else (named(v, prop) for v in node))
    if not isinstance(node, str):
        return set()
    return {(URL_SECTION[a], b.rstrip(".")) for a, b in URL.findall(node)} | ({("", node)} if prop not in NO_KEY else set())


def users(containers: dict[str, dict]) -> dict[tuple[str, str], set]:
    """Who names each member of the containers: ("pages", key) and so on for a member, the container's path for its other sections."""
    documents = []
    for path, doc in containers.items():
        documents += [((s, k), e["payload"]) for s in MEMBERS for k, e in members(doc["payload"], s).items()]
        if doc["kind"] == "model":
            documents += [((s, k), d["payload"]) for s, k, d, _ in ms.expand(doc["key"], doc)]
        documents.append((path, {k: v for k, v in doc["payload"].items() if k not in MEMBERS and not (doc["kind"] == "model" and k in ms.SECTIONS)}))
    known = {who for who, _ in documents}
    given: dict[str, set] = {}
    for _, node in documents:
        for name, value in (g for t in texts(node) for g in GIVEN.findall(t)):
            given.setdefault(name, set()).add(value)
    out: dict[tuple[str, str], set] = {}
    for who, node in documents:
        built = {(URL_SECTION[a], value + rest) for t in texts(node) for a, name, rest in BUILT.findall(t) for value in given.get(name, ())}
        for section, key in named(node) | built:
            for what in [(section, key)] if section else [(s, key) for s in ("forms", "sources", "actions")]:
                if what != who and what in known:
                    out.setdefault(what, set()).add(who)
    return out


def split_details(pages: dict) -> dict:
    """A page that holds its details page as a block (PageDetails.cs) gives it as a page of its own, at the same address."""
    out = {}
    for key, old in pages.items():
        block = old["payload"].get("details")
        if block is None or key + ms.DETAILS in pages:
            out[key] = old
            continue
        out[key] = {**old, "payload": {k: v for k, v in old["payload"].items() if k != "details"}}
        out[key + ms.DETAILS] = {"version": old.get("version", 1), **block}
    return out


def members(payload: dict, section: str) -> dict:
    held = dict(payload.get(section) or {})
    return split_details(held) if section == "pages" else held


def convert_model(doc: dict, used: dict[tuple[str, str], set]) -> tuple[dict, dict[tuple[str, str], str]]:
    """The model with its old pages and forms as entries, each holding the sources and actions it uses. What stays an old member comes back with the reason."""
    payload = {k: v for k, v in doc["payload"].items() if k not in MEMBERS}
    held = {s: members(doc["payload"], s) for s in MEMBERS}
    new = {**doc, "payload": payload}
    m, home = ms.Model(doc["key"], doc), {}

    def section_of(old: dict) -> str:
        return next((s for s, layout in ms.PAGES.items() if layout == old["payload"].get("layout")), "views")

    places = sorted((("pages", k) for k in held["pages"]), key=lambda p: list(ms.PAGES).index(section_of(held["pages"][p[1]]))) + [("forms", k) for k in held["forms"]]
    for at in places:   # the rows of a list and the action a form saves with stand in it
        p = held[at[0]][at[1]]["payload"]
        asked = {("sources", ((p.get("args") or {}).get("url") or "")[3:])} if at[0] == "pages" and p.get("template") == "entity-list" else set()
        if at[0] == "forms":
            asked = {("actions", b.get("actionKey")) for b in [p, *(p.get("modes") or {}).values()] if isinstance(b, dict)}
        for what in asked:
            if what[1] in held[what[0]]:
                home.setdefault(what, at)
    grew = True
    while grew:   # what only this model names goes to the first entry that names it
        grew = False
        for s in ("sources", "actions"):
            for k in held[s]:
                by = used.get((s, k), set())
                homes = [home.get(u, u if u in places else None) if isinstance(u, tuple) else None for u in by]
                if (s, k) not in home and homes and all(homes):
                    home[(s, k)] = min(homes, key=places.index)
                    grew = True
    folded = {}
    for (s, k), at in home.items():
        entry = fold_source(m, held[s][k]["payload"]) if s == "sources" else fold_action(m, held[s][k]["payload"], old_names(m, at, held))
        if entry is not None:
            folded[(s, k)] = (at, entry)
    sections = {at: section_of(held["pages"][at[1]]) if at[0] == "pages" else ms.FORM for at in places}
    for section in ms.SECTIONS:
        for at in (a for a in places if sections[a] == section):
            old = held[at[0]][at[1]]
            mine = {what: entry for what, (home_of, entry) in folded.items() if home_of == at}
            entry = _entry(m, section, at[1], old, held, mine)
            payload.setdefault(section, {})[at[1]] = entry
            if section == "list":
                m.lists = payload["list"]
            alone = {**{n: v for n, v in payload.items() if n not in ms.SECTIONS}, "list": payload.get("list") or {}, section: {at[1]: entry}}
            made = {(s, k): d for s, k, d, _ in ms.expand(doc["key"], {**new, "payload": alone})}
            if not all(ms.same(made.get(w), held[w[0]][w[1]]) for w in [at, *mine]):
                payload[section].pop(at[1])   # it stays as it is
                continue
            for w in [at, *mine]:
                held[w[0]].pop(w[1])
        if not payload.get(section, True):
            payload.pop(section)
    stays = {}
    for s in MEMBERS:
        if held[s]:
            payload[s] = held[s]
        for k in held[s]:
            by = used.get((s, k), set()) - {(s, k)}
            stays[(s, k)] = "not equal when folded" if s in ("pages", "forms") or (s, k) in home else "no definition names it" if not by else "named by another container"
    return new, stays


def old_names(m: ms.Model, at: tuple[str, str], held: dict) -> dict:
    """The names of the rows of the old page `at`, as its entry will know them."""
    url = ((held[at[0]][at[1]]["payload"].get("args") or {}).get("url") or "")[3:] if at[0] == "pages" else ""
    return ms.names_of(held["sources"][url]["payload"].get("parameters") or {}) if url in held["sources"] else {}


def _entry(m: ms.Model, section: str, key: str, old: dict, held: dict, mine: dict) -> dict:
    title = old["title"]

    def written(what):
        return fold_member(held[what[0]][what[1]], title) | mine[what]
    main, rows = None, None
    if section != ms.FORM:
        url = ((old["payload"].get("args") or {}).get("url") or "")[3:]
        main = ("sources", url)
        if main in mine:
            rows = ({} if url == ms.details_of(key) + "-grid" else {"key": url}) | written(main)
        out = fold_page(m, section, key, old, rows)
    else:
        saves = []
        def save_of(action_key):
            what = ("actions", action_key)
            if what not in mine or what in saves:
                return None
            saves.append(what)
            return written(what)
        out = fold_form(m, key, old, save_of)
    rest = [w for w in mine if w != main] if section != ms.FORM else [w for w in mine if w not in saves]
    for name, kind in (("reads", "sources"), ("actions", "actions")):
        lines = {k: written((s, k)) for s, k in rest if s == kind}
        if lines:
            out[name] = lines
    last = ["create", "edit", "save", "fields", "columns", "width", "buttons", "buttonsWidth", "new", "record", "args", "parts", "rows", "reads", "actions"]
    return {k: out[k] for k in sorted(out, key=lambda k: last.index(k) if k in last else -2 if k in ("name", "title", "description") else -1)}


# -------------------------------------------------------------------------------------------------- the screens that show one model only
def record_names(containers: dict[str, dict]) -> dict[str, str]:
    """The model of each record type: a model answers to its own key and to the key it was made from."""
    out = {}
    for path, doc in containers.items():
        if doc["kind"] == "model":
            origin = (doc["payload"].get("model") or {}).get("origin") or {}
            out |= {doc["key"]: path} | ({origin["key"]: path} if origin.get("kind") == "record-type" else {})
    return out


def sources_of(containers: dict[str, dict]) -> dict[str, tuple[str, dict]]:
    """Every source by key: its container and its document."""
    return {d["key"]: (path, d["payload"]) for path, doc in containers.items() for d in cv.unpack(doc) if d["kind"] == "data-source"}


def model_of(doc: dict, records: dict[str, str], sources: dict[str, tuple[str, dict]]) -> str | None:
    """The one model whose rows every source of a screen reads; None when it reads another thing too, or its container says more than its page."""
    p = doc["payload"]
    head = p.get("screen") or {}
    if (head.get("origin") or {}).get("kind") != "page" or set(head) - {"module", "slug", "origin"} or len(p.get("pages") or {}) != 1 or set(p) - {"screen", "menu", *MEMBERS}:
        return None
    (page,) = p["pages"].values()
    found = set()
    for section, key in named(page["payload"]):
        if section not in ("", "sources") or key not in sources:
            continue
        home, source = sources[key]
        record = (source.get("parameters") or {}).get("recordType")
        found.add(records.get(record) if record else home if home.startswith("model/") else None)
    model = found.pop() if len(found) == 1 else None
    # a menu link goes with the switch of its module: a screen of another module with a place in the menu stays
    return model if model and ("menu" not in p or model.split("/")[-1].split(".")[0] == head["module"]) else None


def places(doc: dict) -> list[dict]:
    """The menu places of a model or a screen, each with what it opens written out."""
    menu = doc["payload"].get("menu")
    if not menu or doc["kind"] == "module":
        return []
    own = ms.own_page(doc["kind"], doc["payload"])
    opens = {"page": own} if own else {doc["kind"]: doc["key"]}
    return [p if any(t in p for t in cv.MENU_TARGETS) else {**p, **opens} for p in menu.get("links") or [menu]]


def move_screen(screen: dict, model: dict) -> None:
    """Puts the page of a screen, what it holds and its menu places into the model."""
    linked = places(model) + places(screen)
    for section in MEMBERS:
        for key, member in (screen["payload"].get(section) or {}).items():
            if model["payload"].setdefault(section, {}).setdefault(key, member) is not member:
                raise cv.ConvertError(f"{section} {key} stands in {model['key']} and in the screen {screen['key']}")
    if len(linked) == 1 and linked[0].get("page", "") == ms.own_page("model", model["payload"]):
        linked[0].pop("page")
    if linked:
        model["payload"]["menu"] = linked[0] if len(linked) == 1 else {"links": linked}


# ------------------------------------------------------------------------------------------------------------------------------ the files
def written(node, room: int = 170, indent: str = "") -> str:
    """JSON with one line for what fits in it, so a column, a field or a button reads as one line."""
    if not isinstance(node, (dict, list)) or not node:
        return json.dumps(node, ensure_ascii=False)
    pairs = isinstance(node, dict)
    if indent.count("  ") >= 2:   # the envelope and the sections are always open
        items = [f"{json.dumps(k, ensure_ascii=False)}: {written(v, 10**9, '    ')}" for k, v in node.items()] if pairs else [written(v, 10**9, "    ") for v in node]
        line = ", ".join(items)
        if len(indent) + len(line) + 4 <= room:
            return f"{{ {line} }}" if pairs else f"[{line}]"
    inner = indent + "  "
    items = [f"{json.dumps(k, ensure_ascii=False)}: {written(v, room, inner)}" for k, v in node.items()] if pairs else [written(v, room, inner) for v in node]
    return ("{" if pairs else "[") + "\n" + ",\n".join(inner + i for i in items) + "\n" + indent + ("}" if pairs else "]")


def without_screens(text: str, keys: list[str]) -> str:
    """The file of a module whose `contents` no longer lists these screens; the rest of the text stays as it is."""
    doc = json.loads(text)
    doc["payload"]["contents"]["screens"] = [k for k in doc["payload"]["contents"]["screens"] if k not in keys]
    start = text.index('"screens"', text.index('"contents"'))
    end = text.index("]", start)
    part = text[start:end]
    for key in keys:
        part = re.sub(r'"%s"\s*,\s*|,\s*"%s"(?=\s*$)|"%s"' % ((re.escape(key),) * 3), "", part, count=1)
    text = text[:start] + part + text[end:]
    if not ms.same(json.loads(text), doc):
        raise cv.ConvertError(f"the screens {keys} could not be taken out of the module {doc['key']}")
    return text


def load(ref: str | None = None) -> dict[str, dict]:
    """The containers on disk, or at a git revision."""
    if ref is None:
        return {path: json.loads(text) for path, text in cv.read_containers(cv.ROOT).items()}
    names = [n for n in cv.git("ls-tree", "-r", "--name-only", ref, cv.DEFS).split("\n") if n.endswith(".json") and n[len(cv.DEFS) + 1:].split("/")[0] in cv.NEW_KINDS]
    raw = subprocess.run(["git", "cat-file", "--batch"], cwd=cv.ROOT, input="".join(f"{ref}:{n}\n" for n in names).encode(), capture_output=True, check=True).stdout
    out, at = {}, 0
    for name in names:
        line = raw.index(b"\n", at)
        size = int(raw[at:line].split()[2])
        out[name[len(cv.DEFS) + 1:]] = json.loads(raw[line + 1:line + 1 + size].decode("utf-8-sig"))
        at = line + 2 + size
    return out


def convert_modules(modules: list[str]) -> None:
    base, docs = cv.ROOT / cv.DEFS, load()
    records, sources, gone = record_names(docs), sources_of(docs), {}
    chosen = {path for path, doc in docs.items() if doc["kind"] == "model" and doc["key"].split(".")[0] in modules}
    for path in [p for p, d in docs.items() if d["kind"] == "screen"]:
        if (home := model_of(docs[path], records, sources)) in chosen:
            move_screen(docs[path], docs[home])
            gone[path] = docs.pop(path)
    used, count = users(docs), Counter()
    for path in sorted(chosen):
        if any(docs[path]["payload"].get(s) for s in MEMBERS):
            new, stays = convert_model(docs[path], used)
            count.update({"models": 1, "members that stay": len(stays)})
            order = [s for s in cv.SECTION_ORDER["model"] if s in new["payload"]]
            text = written({**new, "payload": {s: new["payload"][s] for s in order}}) + "\n"
            (base / path).write_text(text, encoding="utf-8", newline="\n")
    for path in gone:
        (base / path).unlink()
    for path, doc in docs.items():
        listed = ((doc["payload"].get("contents") or {}).get("screens") or []) if doc["kind"] == "module" else []
        if keys := [d["key"] for d in gone.values() if d["key"] in listed]:
            file = base / path
            file.write_text(without_screens(file.read_text(encoding="utf-8-sig"), keys), encoding="utf-8", newline="\n")
    print(f"{count['models']} models written, {len(gone)} screens moved into their model, {count['members that stay']} members stay")


# ------------------------------------------------------------------------------------------------------------------------- the comparison
def given(containers: dict[str, dict]) -> dict[tuple[str, str], object]:
    """Everything the containers serve: each definition by kind and key, each menu link by its key, and what a container says beside them."""
    out = {}
    for path, doc in containers.items():
        held = [d for d in cv.unpack(doc) if d["kind"] in ("page", "form", "data-source", "action")]
        pages = split_details({d["key"]: d for d in held if d["kind"] == "page"})
        for d in [*({**p, "kind": "page", "key": k, "appKey": doc.get("appKey", "core")} for k, p in pages.items()), *(d for d in held if d["kind"] != "page")]:
            if (d["kind"], d["key"]) in out:
                raise cv.ConvertError(f"{d['kind']} {d['key']} stands twice ({path})")
            out[(d["kind"], d["key"])] = d
        for place in places(doc):
            out[("menu link", place.get("key") or next(place[t] for t in cv.MENU_TARGETS if t in place))] = place
        rest = {k: v for k, v in doc["payload"].items() if k not in MEMBERS and not (k == "menu" and doc["kind"] != "module")}
        if doc["kind"] == "model":
            rest = {k: {n: v for n, v in x.items() if not isinstance(v, dict)} if k in ms.SECTIONS else x for k, x in rest.items()}
        out[("container", path)] = {**doc, "payload": {k: v for k, v in rest.items() if v != {}}}
    return out


def compare(ref: str) -> int:
    """Prints what differs from the revision; a moved screen and its line in the module are what this conversion is for, so they are counted and not told as a difference."""
    before, now = given(load(ref)), given(load())
    moved = {key for kind, key in before if kind == "container" and key.startswith("screen/") and (kind, key) not in now and ("page", before[(kind, key)]["payload"]["screen"]["origin"]["key"]) in now}
    names = {key.split("/")[-1][:-5] for key in moved}
    for (kind, _), doc in before.items():
        if kind == "container" and doc["kind"] == "module" and (doc["payload"].get("contents") or {}).get("screens"):
            doc["payload"]["contents"]["screens"] = [s for s in doc["payload"]["contents"]["screens"] if s not in names]
    differ = [at for at in sorted({*before, *now}) if not ms.same(before.get(at), now.get(at)) and not (at[0] == "container" and at[1] in moved)]
    for at in differ:
        print("DIFFERENT", *at, "" if at in before and at in now else "(new)" if at in now else "(gone)")
    print(f"{len(now)} compared with {ref}: {dict(Counter(k for k, _ in now))}; {len(moved)} screens moved; {len(differ)} differences")
    return 1 if differ else 0


LOST_LINK = {   # no definition names it, but a page needs it: kept until the page has its link again
    "letter-resubmit": "kept: the only action that runs the flow step resubmit of a returned letter; the letter page has no button for it",
    "letter-empty-trash": "kept: the empty trash button of the letter list is missing",
    "help-article-row": "kept: the article page has no record binding to it",
    "organization-readiness-employees-rows": "kept: four figures of organization-issues and organization-readiness are asked from organization-readiness-rows, which does not have them",
}


def stays() -> None:
    docs = load()
    used, rows, count = users(docs), [], Counter()
    for path, doc in docs.items():
        if doc["kind"] != "model":
            continue
        for (section, key), reason in convert_model(doc, used)[1].items():
            by = sorted({u if isinstance(u, str) else f"{u[0][:-1]} {u[1]}" for u in used.get((section, key), set())})
            why = LOST_LINK.get(key, reason) if not by else reason
            rows.append(f"| {doc['key']} | {section} | `{key}` | {why}{': ' + ', '.join(by[:3]) + (f' and {len(by) - 3} more' if len(by) > 3 else '') if by else ''} |")
            count[(section, reason)] += 1
    lines = ["# Old members the models still have (SCRUM-1328)", "", "Written by `python tools/unify/readable.py --stays`; do not edit. A source or action stays a member of its model when more than the pages and forms of that model use it.", "",
             "| Section | Reason | Count |", "|---|---|---|", *(f"| {s} | {r} | {n} |" for (s, r), n in sorted(count.items())), "", "| Model | Section | Key | Reason |", "|---|---|---|---|", *rows]
    (cv.HERE / "old-members.md").write_text("\n".join(lines) + "\n", encoding="utf-8", newline="\n")
    print(dict(count))


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--convert", nargs="+", metavar="module")
    ap.add_argument("--compare", metavar="revision")
    ap.add_argument("--stays", action="store_true")
    a = ap.parse_args()
    sys.stdout.reconfigure(encoding="utf-8")
    if a.convert:
        convert_modules(a.convert)
    if a.stays:
        stays()
    return compare(a.compare) if a.compare else 0


if __name__ == "__main__":
    sys.exit(main())
