#!/usr/bin/env python3
"""Writes the containers short, and proves that nothing changed (readable.py --compare).

    python tools/unify/shorten.py assets production core     # the containers of these modules: `contents` of the module, or the first part of the key
    python tools/unify/shorten.py --check                    # answers 1 when a container of a module that was shortened could be shorter or stands in another
    layout

A page, form, source or action of a member section is written as an entry of `list`, `form`, `reads` and `actions` is; a form line names the field of the
model it fills, a step the fields it
writes. a label is written only where it differs from the one the model or the standard texts give. Each is kept only when it gives back the same
document. Standard library only.
"""
from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

import arrangements as ar
import convert as cv
import derived_words
import filtered_parts
import form_steps
import grant_shapes
import model_sections as ms
import name_lists
import part_shapes
import readable as rd
import shared_pieces
import step_shapes

TEXT = {"en": "{label} is required.", "fa": "{label} الزامی است."}   # what most forms say of a required field that is empty
DONE = Path(__file__).with_name("shortened.json")   # the modules whose containers are written short


def size(node) -> int:
    return len(rd.written(node))


def lines(node) -> int:
    """The lines a part of an entry takes in its file."""
    return rd.written(node, indent=" " * 10).count("\n") + 1


def shorter(now, others):
    return min([now, *others], key=size)


# ---------------------------------------------------------------------------------------------------------------- the labels a default gives
def bare(one, whole, *texts: str):
    """The same without each of the texts that `whole` gives back."""
    for text in texts:
        less = {k: v for k, v in one.items() if k != text} if isinstance(one, dict) else one
        one = less if less != one and ms.same(whole(less), whole(one)) else one
    return one


def bare_options(line):
    return ({**line, "options": [bare(o, lambda x: ms.as_value(x, "label"), "label") for o in line["options"]]} if isinstance(line, dict)
        and isinstance(line.get("options"), list) else line)


def bare_field(field: dict) -> dict:
    """A field of a model without the title its name gives and the type and size it has anyway, its choices without the titles their values give."""
    out = ({**field, "choices": [bare(c, lambda x: ms.as_value(x, "title"), "title") for c in field["choices"]]} if isinstance(field.get("choices"), list)
        else field)
    return bare(out, ms.whole_field, "title", *ms.unsaid(field))


def short_column(m: ms.Model, written, names: dict | None):
    """The shortest way to write a column of a part."""
    full = m.part_column(written, names)
    if not isinstance(full, dict) or "key" not in full:
        return written
    if full["key"] == ms.BUTTONS_COLUMN["key"] and isinstance(full.get("actions"), list):
        return shorter(written, [rd.without(ms.BUTTONS_COLUMN, full)])
    rest = {k: v for k, v in rd.without(m.part_column(full["key"], names), full).items() if k != "key"}
    return shorter(written, [{ms.FIELD: full["key"], **rest} if rest else full["key"]])


def short_filter(m: ms.Model, written):
    full = m.filter_line(written)
    return bare_options(shorter(written, [rd.fold_line(full, m.filter_line, "name")]))


def short_labels(m: ms.Model, e: dict, names: dict) -> dict:
    """An entry of a page without the labels a default gives in its parts and its arguments."""
    def lines(default_of):
        return lambda fields: [shorter(f, [rd.fold_line(ms.line(f, default_of, "key"), default_of, "key")]) for f in fields]

    def part(p):
        given = p.get("inputs") if isinstance(p, dict) else None
        if isinstance(given, dict) and isinstance(given.get("columns"), list):
            given = {**given, "columns": [short_column(m, c, m.names_at(given.get("url"))) for c in given["columns"]]}
        if isinstance(given, dict) and p.get("component") == ms.FILTERS and isinstance(given.get("fields"), list):
            given = {**given, "fields": [short_filter(m, f) for f in given["fields"]]}
        return {**p, "inputs": given} if isinstance(given, dict) else p
    if isinstance(e.get("parts"), dict):
        parts = {name: [part(p) for p in some] if isinstance(some, list) else some for name, some in e["parts"].items()}
        e = {**e, "parts": ms.shown_parts(parts, lambda fields, source: lines(
            lambda n: m.detail_field(n, m.names_shown(source, names)))(fields))}
    if "record" in e:
        e = {**e, "record": lines(lambda n: m.detail_field(n, names))(e["record"])}
    if "columns" not in e and isinstance((e.get("args") or {}).get("fields"), list):
        e = {**e, "args": {**e["args"], "fields": lines(lambda n: m.label(n, names))(e["args"]["fields"])}}
    return e


# ---------------------------------------------------------------------------------------------------------------- the lines of a form and of a step
def short_line(m: ms.Model, full: dict, required) -> object:
    """The shortest way to write a line of a form; None when `required` would give it a text it does not have."""
    found, base = [], {k: v for k, v in full.items() if k != "messages"}
    for slug in [None, *m.fields]:
        default = m.form_field(full.get("name")) if slug is None else {**m.form_field(slug), "name": m.filled(slug)}
        if slug is not None and not (default["name"] == full.get("name") or ms.same(default.get("label"), full.get("label"))):
            continue
        for shown in (base, full):
            rest = rd.without(default, shown)
            line = {"name": full.get("name"), **{k: v for k, v in rest.items() if k != "name"}} if slug is None else {"field": slug, **rest}
            line = bare_options(full["name"] if slug is None and len(line) == 1 and "name" in full else line)
            if ms.same(m.form_line(line, required), full):
                found.append(line)
                break
    return min(found, key=lambda x: (lines(x), isinstance(x, dict) and "field" not in x, size(x))) if found else None


def short_map(m: ms.Model, handler: str, names: dict, own: dict) -> list | None:
    """The `map` of a write as it differs from what the form asks (`own`); None when it takes nothing of it."""
    if not any(names.get(n) == slug for n, slug in own.items()):
        return None
    rest = {n: slug for n, slug in names.items() if own.get(n) != slug}
    others = {n: slug for n, slug in rest.items() if m.slug_of(n, m.record) != slug} | {n: None for n in own if n not in names}
    if name_lists.like_text(others):
        return None
    said = [n for n in rest if n not in others] + ([others] if others else [])
    return [ms.ALL, *said] if said else []


def short_step(m: ms.Model, written, asked: list):
    """The shortest way to write a step: no model when it works on the rows of its own, `writes` for the fields it takes from form fields, and nothing for
    those the form asks."""
    full = ms.told(ms.step(m, written, asked))
    if not isinstance(full, dict):
        return written
    p, values = dict(full.get("parameters") or {}), dict(full.get("values") or {})
    out = {k: v for k, v in full.items() if k not in ("parameters", "values")}
    if m.record and full.get("handler") in ms.ON_ROWS and p.get("recordType") == m.record:
        p.pop("recordType")
    names, fields, posted = p.get("map") if isinstance(p.get("map"), dict) else {}, [], {a.slug: a.name for a in asked}
    for name, slug in names.items():
        if isinstance(slug, str) and (full["handler"] == ms.CREATE or values.get(name) == "field:" + name) and name == (posted.get(slug) or m.filled(slug)):
            fields.append(slug)
    found, own = [], ms.own_names(full.get("handler"), asked)
    said = short_map(m, full.get("handler"), names, own) if (full.get("parameters") or {}).get("recordType") == m.record else None
    if said is not None:
        q = {k: v for k, v in p.items() if k != "map"} | ({"map": said} if said else {})
        s = {**out, **({"parameters": q} if q else {}), **({"values": values} if values else {})}
        if ms.same(ms.step(m, s, asked), full):
            found.append(s)
    for writes in ([fields] if fields else []) + [[]]:
        gone = {n for n, slug in names.items() if slug in writes}
        rest, left = {k: v for k, v in names.items() if k not in gone}, {k: v for k, v in values.items() if k not in gone}
        q = {k: v for k, v in p.items() if k != "map"} | ({"map": rest} if rest or ("map" in p and not writes) else {})
        s = {**out, **({"writes": writes} if writes else {}), **({"parameters": q} if q or "parameters" in full and not writes and not m.record else {}),
            **({"values": left} if left or ("values" in full and not writes) else {})}
        if ms.same(ms.step(m, s, asked), full):
            found.append(s)
    return shorter(written, found)


def short_steps(m: ms.Model, entry: dict, asked: list) -> dict:
    """A save or an action with its steps, or its own map, written short."""
    at = entry["parameters"] if isinstance(entry.get("parameters"), dict) else entry
    handler = entry.get("handler")
    if isinstance(at.get("map"), (dict, list)) and at.get("recordType", m.record) == m.record and ms.ALL not in at["map"]:
        names = m.with_map(at)["map"]
        said = short_map(m, handler, names, ms.own_names(handler, asked)) if isinstance(names, dict) else None
        new = {**{k: v for k, v in at.items() if k != "map"}, **({"map": said} if said else {})} if said is not None else at
        new = {**entry, "parameters": new} if at is not entry else new
        return new if said is not None and ms.same(ms.action(m, new, None, asked), ms.action(m, entry, None, asked)) else entry
    if not isinstance(at.get("steps"), list):
        return entry
    at = {**at, "steps": [short_step(m, s, asked) for s in at["steps"]]}
    return {**entry, "parameters": at} if isinstance(entry.get("parameters"), dict) else at


def short_form(m: ms.Model, e: dict) -> dict:
    """An entry of a form with short lines, and short steps in what it saves with."""
    full = [m.form_line(f, e.get("requiredText")) for f in e["fields"]]

    def with_text(required):
        fields = [short_line(m, f, required) for f in full]
        return (None if None in fields else {k: v for k, v in e.items() if k not in ("requiredText", "fields")}
            | ({"requiredText": required} if required else {}) | {"fields": fields})

    def saves(entry):
        lines = [(m.form_line(f), m.field_of(f)) for f in entry["fields"]]
        asked = [ms.Asked(d["name"], slug, bool(d.get("readOnly"))) for d, slug in lines if slug]

        def save(block, differs=None):
            return {**block, "save": short_steps(m, block["save"], ms.asked_in(asked, differs or {}))} if isinstance(block, dict) and isinstance(block.get("save"), dict) else block
        return save({k: save(v, v.get("fields") if isinstance(v, dict) else None) if k in ms.MODES else v for k, v in entry.items()})
    return shorter(e, [saves(x) for x in (with_text(None), with_text(TEXT)) if x])


# ------------------------------------------------------------------------------------------------------------------------------ the parts of a page
def short_parts(regions):
    """The regions with parts of texts and links, and neighbouring tiles of one source, written short."""
    def of_tile(p):
        record = (p.get("bindings") or {}).get("record") or {}
        shown = (record.get("map") or {}).get("value")
        ok = (p.get("component") == "kpi-tile" and set(p["bindings"]) == {"record"} and isinstance(shown, str)
            and ms.same(record, {"source": record.get("source"), "first": True, "map": {"value": shown}}))
        return record["source"] if ok and not set(p.get("inputs") or {}) & {*ms.PART, "value"} else None

    def group(tiles):
        plain = [{k: v for k, v in p.items() if k not in ("component", "inputs", "bindings")} for p in tiles]
        common = {k: v for k, v in plain[0].items() if k != "id" and all(k in p and ms.same(p[k], v) for p in plain)}
        return {"source": of_tile(tiles[0]), **common,
            ms.TILES: [{"id": q["id"], "value": p["bindings"]["record"]["map"]["value"], **(p.get("inputs") or {}),
            **{k: v for k, v in q.items() if k not in common and k != "id"}}
                                                                  for p, q in zip(tiles, plain)]}

    def short(parts):
        out, tiles = [], []
        for p in [*parts, None]:
            if tiles and (not isinstance(p, dict) or of_tile(p) != of_tile(tiles[0])):
                out.append(group(tiles))
                tiles = []
            if isinstance(p, dict) and of_tile(p):
                tiles.append(p)
            elif isinstance(p, dict) and p.get("component") == "content-blocks" and set(p.get("inputs") or {}) == {"id",
                    ms.BLOCKS} and p["inputs"]["id"] == p.get("id"):
                out.append({**{k: v for k, v in p.items() if k not in ("component", "inputs")}, ms.BLOCKS: p["inputs"][ms.BLOCKS]})
            elif p is not None:
                out.append(p)
        return out
    whole = ms.whole_parts(regions)
    return {name: short(parts) if isinstance(parts, list) else parts for name, parts in whole.items()} if isinstance(whole, dict) else whole


def short_page(m: ms.Model, key: str, e: dict) -> dict:
    """An entry of a page with short parts, and its details page written as an entry."""
    out = short_labels(m, {**e, "parts": short_parts(e["parts"])} if "parts" in e else e, m.names(key, e.get("rows")))
    block = e.get("details")
    if isinstance(block, dict):
        out = {**out, "details": short_page(m, key + ms.DETAILS, rd.fold_page(m, "pages", key + ms.DETAILS, block, None) if "payload" in block else block)}
    return out


# ------------------------------------------------------------------------------------------------------------------------------ the containers
def short_member(m: ms.Model, section: str, key: str, old: dict, actions: dict, taken: set) -> dict | None:
    """The short entry of a member; a form takes the action it saves with (`taken`) when it stands in the same container and nothing else names it."""
    if section in ("sources", "actions"):
        return rd.fold_member(old, None) | ((rd.fold_source if section == "sources" else rd.fold_action)(m, old["payload"]) or {"payload": None})
    if section == "pages":
        return rd.fold_page(m, section, key, old, None)

    def save_of(action):
        if action not in actions or action in taken:
            return None
        entry = rd.fold_action(m, actions[action]["payload"], {})
        if entry is None:
            return None
        taken.add(action)
        return rd.fold_member(actions[action], ms.form_title(old["payload"]) if ms.same(old["title"], ms.form_title(old["payload"])) else old["title"]) | entry
    return rd.fold_form(m, key, old, save_of)


def untitled(doc: dict) -> dict:
    """The container without the title and the description a page, a source or an action has from it."""
    def texts(section, key, e):
        whole = ms.titled({**doc, "payload": {**doc["payload"], section: {key: e}}})["payload"][section][key]
        return whole.get("title"), whole.get("description", whole.get("title"))

    def short(section, key, e):
        less = [{k: v for k, v in e.items() if k not in out} for out in (("title", "description"), ("title",))] if isinstance(e, dict) else []
        return next((x for x in less if x != e and texts(section, key, x) == texts(section, key, e)), e)
    payload = doc["payload"]
    return {**doc,
        "payload": {**payload, **{s: {k: short(s, k, e) for k, e in payload[s].items()} for s in (*ms.PAGES, *ms.HELD) if isinstance(payload.get(s), dict)}}}


def shorten(doc: dict, used: dict) -> dict:
    """The container written short."""
    payload = dict(doc["payload"])
    m = ms.Model(doc["key"], doc)
    held = {s: {k: e for k, e in (payload.get(s) or {}).items() if "payload" in e and "appKey" not in e} for s in ms.HELD}
    own = {k: e for k, e in held["actions"].items() if len(used.get(("actions", k), ())) == 1}
    made, gone = {s: {} for s in ms.HELD}, set()
    for section in ("forms", "pages", "sources", "actions"):
        for key, old in held[section].items():
            if section == "actions" and key in gone:
                continue
            taken: set = set()
            entry = short_member(m, section, key, old, {k: e for k, e in own.items() if k not in gone and ("forms", key) in used[("actions", k)]}, taken)
            for e in ([entry,
                    *([short_form(m, entry)] if section == "forms" else [short_steps(m, entry, [])] if section == "actions" else [short_page(m, key, entry)]
                    if section == "pages" else [])][::-1] if entry and entry.get("payload", 1) else []):
                want = {(section, key): old, **{("actions", a): own[a] for a in taken}}
                got = {(s, k): d for s, k, d, _ in ms.held(m, {"payload": {section: {key: e}}})}
                if got.keys() == want.keys() and all(ms.same(rd_member(got[w]), rd_member(want[w])) for w in want) and size(e) < size(old) + sum(size(own[a])
                        for a in taken):
                    made[section][key] = e
                    gone |= taken
                    break
    for s in ms.HELD:
        if s in payload:
            payload[s] = {k: made[s].get(k, e) for k, e in payload[s].items() if not (s == "actions" and k in gone)}
            if not payload[s]:
                payload.pop(s)
    if doc["kind"] == "model":
        for section in ms.SECTIONS:
            for key, e in (payload.get(section) or {}).items():
                if isinstance(e, dict) and not ms.gives_screen(payload, section, key):   # an entry that gives a screen is short as it is (arrangements.py)
                    new = short_form(m, e) if section == ms.FORM else short_page(m, key, e)
                    if e.get("actions"):
                        new = {**new, "actions": {k: short_steps(m, a, []) for k, a in e["actions"].items()}}
                    payload[section] = {**payload[section], key: new}
    if isinstance(payload.get("fields"), list):
        payload["fields"] = [bare_field(f) for f in payload["fields"]]
    if isinstance(adopt := (payload.get("storage") or {}).get("adopt"), dict) and isinstance(adopt.get("columns"), dict):
        same = [k for k, v in adopt["columns"].items() if v == ms.column_of(m.fields.get(k), k)]
        rest = {k: v for k, v in adopt["columns"].items() if k not in same}
        if len(same) > 1:
            at = {k: v for k, v in adopt.items() if k != "columns"}
            payload["storage"] = {**payload["storage"],
                "adopt": {**{k: v for k, v in at.items() if k in ("entity", "table")}, ms.SAME: same, **({"columns": rest} if rest else {}),
                **{k: v for k, v in at.items() if k not in ("entity", "table")}}}
    new = untitled({**doc, "payload": payload})
    assert same_documents(doc, new), doc["key"]
    return new


def kept_in_pages(new: dict, stands: dict) -> dict:
    """The container with every source and action inside the page that holds it in its file (guideline 14, 2a)."""
    for page, e in (stands["payload"].get("pages") or {}).items():
        for name, section in (("reads", "sources"), ("actions", "actions")):
            for key in e.get(name) or {}:
                held, pages = new["payload"].get(section) or {}, new["payload"].get("pages") or {}
                if key not in held or page not in pages:
                    continue
                rest = {s: {k: v for k, v in held.items() if k != key} if s == section else v for s, v in new["payload"].items()}
                ways = ({**new, "payload": {s: v for s, v in rest.items() if v or s != section} | {"pages": {**pages, page: {**pages[page],
                    name: {**(pages[page].get(name) or {}), key: entry}}}}} for entry in (held[key], {"title": new["title"], **held[key]}))
                new = next((way for way in ways if same_documents(new, way)), new)
    return new


def same_documents(doc: dict, new: dict) -> bool:
    """True when both ways to write a container give the same documents."""
    before, after = (sorted(ms.norm(rd_member(d)) for d in cv.unpack(x)) for x in (doc, new))
    return before == after and ms.same(*(ar.expand(cv.written_out(x)) for x in (doc, new)))


def rd_member(d: dict) -> dict:
    """A definition with the version it has when it names none."""
    return {"version": 1, **d}


def modules(docs: dict) -> dict[str, str]:
    """The module of every container: the one that lists it in its `contents`, else the first part of its key."""
    out = {path: doc["key"].split(".")[0] for path, doc in docs.items()}
    for doc in docs.values():
        if doc["kind"] == "module" and doc["key"] != "core":
            for name, kind in (("screens", "screen"), ("models", "model"), ("flows", "flow")):
                out.update({f"{kind}/core/{key}.json": doc["key"] for key in (doc["payload"].get("contents") or {}).get(name) or []})
    return out


def without_provider(doc: dict) -> dict:
    """The container with no provider at the sources whose stages or measures say it already."""
    sources = [s for s in ms.written_sources(doc["payload"]).values() if s.get("provider")]
    spare = {id(s) for s in sources if ms.provider_of({k: v for k, v in s.items() if k != "provider"}) == s["provider"]}

    def go(node):
        if isinstance(node, list):
            return [go(x) for x in node]
        return {k: go(v) for k, v in node.items() if k != "provider" or id(node) not in spare} if isinstance(node, dict) else node
    return {**doc, "payload": go(doc["payload"])} if spare else doc


def shapes(doc: dict) -> dict:
    """The container with its steps, forms, parts, sources, grants and derived parts in their short shapes."""
    parts = part_shapes.short(filtered_parts.short(step_shapes.short(doc)))
    return name_lists.short(derived_words.short(grant_shapes.short(without_provider(form_steps.short(parts)))))


def shape_files(short, what: str, about: str) -> int:
    """The command line of one short shape: writes it in the files of the modules, or tells which file could be shorter."""
    ap = argparse.ArgumentParser(description=about, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("modules", nargs="*")
    ap.add_argument("--write", action="store_true")
    ap.add_argument("--check", action="store_true")
    a = ap.parse_args()
    sys.stdout.reconfigure(encoding="utf-8")
    base, docs, long, before, after = cv.ROOT / cv.DEFS, rd.files(), [], 0, 0
    of = modules(docs)
    for path, doc in sorted(docs.items()):
        if a.modules and of[path] not in a.modules:
            continue
        new = short(doc)
        assert same_documents(doc, new), path
        before, after = before + ms.size(doc["payload"]), after + ms.size(new["payload"])
        if new != doc:
            long.append(path)
            if a.write:
                (base / path).write_text(rd.as_before((base / path).read_text(encoding="utf-8-sig"), new), encoding="utf-8", newline="\n")
    print(f"{len(long)} containers with {what} that can be shorter: {before} -> {after} values", *(f"NOT SHORT {p}" for p in long if a.check), sep="\n")
    return 1 if a.check and long else 0


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("modules", nargs="*")
    ap.add_argument("--check", action="store_true")
    a = ap.parse_args()
    sys.stdout.reconfigure(encoding="utf-8")
    base, docs = cv.ROOT / cv.DEFS, rd.load()
    of, used = modules(docs), rd.users(docs)
    done = set(json.loads(DONE.read_text(encoding="utf-8"))) if DONE.exists() else set()
    chosen, before, after, wrong = done if a.check else set(a.modules), 0, 0, []
    for path in sorted(p for p, m in of.items() if m in chosen and p in docs):
        text = (base / path).read_text(encoding="utf-8-sig")
        stands = json.loads(text)
        if shared_pieces.uses_pieces(stands["payload"]):
            continue   # written from the whole container it would lose the names of its pieces
        new = rd.written(shapes(kept_in_pages(shorten(shared_pieces.without_given(stands, docs[path]), used), stands))) + "\n"
        if len(new) >= len(text):   # another order of the same members is not shorter
            new = text
        before, after = before + text.count("\n"), after + new.count("\n")
        if new != text and a.check:
            wrong.append(path)
        elif new != text:
            (base / path).write_text(new, encoding="utf-8", newline="\n")
    if not a.check:
        DONE.write_text(json.dumps(sorted(done | chosen), indent=2) + "\n", encoding="utf-8", newline="\n")
    print(f"{len([p for p, m in of.items() if m in chosen])} containers of {len(chosen)} modules: {before} -> {after} lines",
        *(f"NOT SHORT {p}" for p in wrong), sep="\n")
    return 1 if wrong else 0


if __name__ == "__main__":
    sys.exit(main())
