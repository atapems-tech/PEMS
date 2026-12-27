#!/usr/bin/env python3
"""SCRUM-1328: writes the old members of a model (`pages`, `forms`, `sources`, `actions`) as its readable sections (model_sections.py), and proves that nothing changed.

    python tools/unify/readable.py --convert corp-strategy erm     # the models of these modules (or one model by its key), with the screens that show one of these models only
    python tools/unify/readable.py --compare <git revision>        # every definition and menu link now against that revision; answers 1 on a difference
    python tools/unify/readable.py --stays                         # tools/unify/old-members.md: every old member a model still has, with the reason

An entry is kept only when it gives back the same document; else the member stays as it is. Standard library only.
"""
from __future__ import annotations

import argparse
import json
import subprocess
import sys
from collections import Counter

import convert as cv
import borrowed_parts
import derived_words
import grant_shapes
import model_sections as ms
import model_targets
import shared_pieces
import step_shapes
from folding import ASKED, LISTS, fold_action, fold_form, fold_line, fold_member, fold_page, fold_source, fold_table, list_url, open_lists, places, shown_list, without, written_records   # noqa: F401
from file_text import as_before, without_members, without_screens, written
from member_users import DEF, MEMBERS, members, named, split_details, users


TABLES = (*LISTS, ms.TITLED)   # the components that show rows of a model beside other parts of a page


def convert_model(doc: dict, used: dict[tuple[str, str], set]) -> tuple[dict, dict[tuple[str, str], str]]:
    """The model with its old pages and forms as entries, each holding the sources and actions it uses. What stays an old member comes back with the reason."""
    payload = {k: v for k, v in doc["payload"].items() if k not in MEMBERS}
    held = {s: members(doc["payload"], s) for s in MEMBERS}
    new = {**doc, "payload": payload}
    m, home = ms.Model(doc["key"], doc), {}

    def section_of(old: dict) -> str:
        return "list" if shown_list(old["payload"].get("regions")) else next((s for s, layout in ms.PAGES.items() if layout == old["payload"].get("layout")), "views")

    places = sorted((("pages", k) for k in held["pages"]), key=lambda p: list(ms.PAGES).index(section_of(held["pages"][p[1]]))) + [(ms.TABLES, k) for k in held[ms.TABLES]] + [("forms", k) for k in held["forms"]]
    for at in places:   # the rows of a list and the action a form saves with stand in it
        p = held[at[0]][at[1]]["payload"]
        asked = {("sources", list_url(p))} if at[0] != "forms" else set()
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
    sections = {at: section_of(held["pages"][at[1]]) if at[0] == "pages" else "list" if at[0] == ms.TABLES else ms.FORM for at in places}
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
            stays[(s, k)] = "not equal when folded" if s in ("pages", "forms", ms.TABLES) or (s, k) in home else "no definition names it" if not by else "named by another container"
    return new, stays


def old_names(m: ms.Model, at: tuple[str, str], held: dict) -> dict:
    """The names of the rows of the old page `at`, as its entry will know them."""
    url = list_url(held[at[0]][at[1]]["payload"]) if at[0] != "forms" else None
    return ms.names_of(held["sources"][url]["payload"].get("parameters") or {}) if url in held["sources"] else {}


def _entry(m: ms.Model, section: str, key: str, old: dict, held: dict, mine: dict) -> dict:
    title = old["title"]

    def written(what):
        return fold_member(held[what[0]][what[1]], title) | mine[what]
    main, rows, table = None, None, "instances" in old["payload"]
    if section != ms.FORM:
        url = list_url(old["payload"])
        main = ("sources", url)
        if main in mine:
            rows = ({} if url == ms.rows_key(key, {ms.TABLE: ""} if table else {}) else {"key": url}) | written(main)
        out = fold_table(m, key, old, rows) if table else fold_page(m, section, key, old, rows)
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
    last = [ms.TABLE, "settings", "create", "edit", "save", "fields", "columns", "width", "buttons", "buttonsWidth", "new", "record", "args", "parts", "rows", "reads", "actions"]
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
    if cv.origin_of(doc).get("kind", "page") != "page" or set(head) - {"module", "slug", "origin"} or len(p.get("pages") or {}) != 1 or set(p) - {"screen", "menu", *MEMBERS}:
        return None
    (page,) = p["pages"].values()
    found = set()
    for section, key in named(page["payload"]):
        if section not in ("", "sources") or key not in sources:
            continue
        home, source = sources[key]
        record = (source.get("parameters") or {}).get("recordType")
        found.add(records.get(record) if record else home if home.startswith("model/") else None)
    if len(found) == 1:
        return found.pop()
    # a page about one model may read others beside it, for a filter or a tile: its list says whose page it is
    source = sources.get(list_url(page["payload"]), (None, {}))[1]
    return records.get((source.get("parameters") or {}).get("recordType")) if source.get("provider", "record") == "record" else None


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


def bring_tables(docs: dict[str, dict], records: dict[str, str], chosen: set[str]) -> set[str]:
    """
    A table a page shows beside other parts belongs to the model of its rows (chapter 14, section 2a): it becomes a table of that model and the page names it, with what it asks of the rows.
    A page that shows one record keeps its tabs and cards. Two pages with the same table name one. Answers the containers with a changed page.
    """
    sources, made, changed = sources_of(docs), {}, set()
    taken = {k for doc in docs.values() for k in ms.pages_of(doc["kind"], doc["payload"])}
    for path, doc in docs.items():
        entries = [(k, e["payload"], e["payload"].get("regions")) for k, e in (doc["payload"].get("pages") or {}).items()]
        entries += [(k + ms.DETAILS, p["details"]["payload"], p["details"]["payload"].get("regions")) for k, p, _ in entries if p.get("details")]
        if doc["kind"] == "model":
            entries += [(k, e, e.get("parts")) for s in ms.PAGES for k, e in (doc["payload"].get(s) or {}).items() if isinstance(e, dict)]
        for page, holder, regions in entries:
            own = shown_list(regions) if path in chosen and "columns" not in holder else None   # the list the page is
            for part in ms.parts_of(regions):
                inputs = part.get("inputs") or {}
                key, _, asked = str(inputs.get("url") or "").removeprefix("/d/").partition("?")
                if part.get("component") not in TABLES or part is own or not isinstance(inputs.get("columns"), list) or key not in sources:
                    continue
                source_of, source = sources[key]
                home = records.get((source.get("parameters") or {}).get("recordType"))
                if home not in chosen or "${" in ms.norm(part):
                    continue
                title = inputs.get("title") or next(e["title"] for e in cv.unpack(docs[source_of]) if (e["kind"], e["key"]) == ("data-source", key))
                shown = {"id": ms.TABLE, "component": part["component"]} | ({"settings": part["settings"]} if part.get("settings") else {}) | {"inputs": {**inputs, "url": f"/d/{key}{ASKED}"}}
                table = {"version": 1, "title": title, "description": title, "payload": {"parameters": {ms.ASKED: {"type": "string"}}, "instances": [shown]}}
                name = next(n for n in (key, f"{page}-{part['id']}", f"{page}-{part['id']}-table") if n not in taken and ms.same(made.get(n, table), table))
                if name not in made:
                    made[name] = docs[home]["payload"].setdefault(ms.TABLES, {})[name] = table
                part["component"] = DEF + name
                part.pop("settings", None)
                part.pop("inputs")
                if asked:
                    part["inputs"] = {ms.ASKED: "?" + asked}
                changed.add(path)
    return changed


def bring_members(docs: dict[str, dict], records: dict[str, str], chosen: set[str]) -> dict[str, set[tuple[str, str]]]:
    """
    The ownership rules (chapter 14, section 7) for what stands in a module or a screen: a form goes to the one model it saves, with its actions; the rows of a list go to the model of the list;
    what only one model names goes to that model. Answers what left each container.
    """
    left: dict[str, set[tuple[str, str]]] = {}
    held = {(s, k): path for path, doc in docs.items() if doc["kind"] in ("module", "screen") for s in ("forms", "sources", "actions") for k in doc["payload"].get(s) or {}}

    def bring(what: tuple[str, str], home: str) -> None:
        path = held.pop(what)
        members_of = docs[path]["payload"][what[0]]
        docs[home]["payload"].setdefault(what[0], {})[what[1]] = members_of.pop(what[1])
        if not members_of:
            docs[path]["payload"].pop(what[0])
        left.setdefault(path, set()).add(what)

    for what in [w for w in held if w[0] == "forms"]:
        p = docs[held[what]]["payload"]["forms"][what[1]]["payload"]
        saves = [("actions", b["actionKey"]) for b in [p, *(p.get("modes") or {}).values()] if isinstance(b, dict) and b.get("actionKey")]
        homes = set().union(*(written_records(docs[held[a]]["payload"]["actions"][a[1]]["payload"], records) for a in saves if a in held)) if saves else set()
        if len(homes) == 1 and (home := homes.pop()) in chosen and all(held.get(a) == held[what] for a in saves):
            for member in [what, *dict.fromkeys(saves)]:
                bring(member, home)
    for home in sorted(chosen):
        for section in ("pages", ms.TABLES):
            for url in filter(None, (list_url(e["payload"]) for e in (docs[home]["payload"].get(section) or {}).values())):
                if ("sources", url) in held:
                    bring(("sources", url), home)
    while True:   # what a member that left names may have one user now
        inside = {(s, k): path for path in chosen for s in MEMBERS for k in docs[path]["payload"].get(s) or {}}
        inside |= {(s, k): path for path in chosen for s, k, _, _ in ms.expand(docs[path]["key"], docs[path])}
        used = users(docs)
        alone = {what: {inside.get(u, u) if isinstance(u, tuple) else u for u in used.get(what, ())} for what, path in held.items()}
        ready = {what: by.copy().pop() for what, by in alone.items() if len(by) == 1 and by <= chosen}
        if not ready:
            return left
        for what, home in ready.items():
            bring(what, home)


def lengthened(doc: dict) -> dict:
    """The container with its short members (shorten.py) written out as members."""
    doc = ms.titled(doc)
    payload = {s: {k: e for k, e in v.items() if "payload" in e} if s in ms.HELD else v for s, v in ms.whole(doc["payload"]).items()}
    for section, key, member, _ in ms.held(ms.Model(doc["key"], doc), doc):
        payload.setdefault(section, {})[key] = member
    return {**doc, "payload": {s: {k: v[k] for k in dict.fromkeys([*(doc["payload"].get(s) or {}), *v]) if k in v} if s in ms.HELD else v for s, v in payload.items()}}


def load(ref: str | None = None) -> dict[str, dict]:
    """The containers on disk, or at a git revision, each member written out."""
    docs = borrowed_parts.whole({path: shared_pieces.whole(doc) for path, doc in files(ref).items()})
    targets = model_targets.Targets(docs)
    return {path: lengthened(model_targets.whole(derived_words.whole(grant_shapes.whole(step_shapes.whole(doc))), targets)) for path, doc in docs.items()}


def files(ref: str | None = None) -> dict[str, dict]:
    """The containers as their files say."""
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
    chosen = {path for path, doc in docs.items() if doc["kind"] == "model" and {doc["key"], doc["key"].split(".")[0]} & {*modules}}
    for path in [p for p, d in docs.items() if d["kind"] == "screen"]:
        if (home := model_of(docs[path], records, sources)) in chosen:
            move_screen(docs[path], docs[home])
            gone[path] = docs.pop(path)
    pages = bring_tables(docs, records, chosen)
    left = bring_members(docs, records, chosen)
    for path in chosen:
        open_lists(docs[path])
    for path in {*pages, *left} - chosen:
        if docs[path]["kind"] == "screen":
            left.pop(path, None)
            (base / path).write_text(as_before((base / path).read_text(encoding="utf-8-sig"), docs[path]), encoding="utf-8", newline="\n")
    for path, members_gone in left.items():
        (base / path).write_text(without_members((base / path).read_text(encoding="utf-8-sig"), members_gone), encoding="utf-8", newline="\n")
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
    print(f"{count['models']} models written, {len(gone)} screens and {sum(map(len, left.values()))} members moved into their model, {count['members that stay']} members stay")


# ------------------------------------------------------------------------------------------------------------------------- the comparison
def given(containers: dict[str, dict]) -> dict[tuple[str, str], object]:
    """Everything the containers serve: each definition by kind and key, each menu link by its key, and what a container says beside them."""
    out, unpacked = {}, {path: cv.unpack(doc) for path, doc in containers.items()}
    tables = {DEF + d["key"]: d["payload"]["instances"][0] for held in unpacked.values() for d in held if d["kind"] == "component"}

    def drawn(part: dict) -> dict:
        shown = tables.get(part.get("component"))
        asked = (part.get("inputs") or {}).get(ms.ASKED, "")
        return part if shown is None else {**{k: v for k, v in part.items() if k != "inputs"}, **{k: v for k, v in shown.items() if k != "id"},
                                           "inputs": {**shown["inputs"], "url": shown["inputs"]["url"].removesuffix(ASKED) + asked}}

    for path, doc in containers.items():
        held = [{**d, "payload": {**d["payload"], "regions": {n: [drawn(p) for p in parts] if isinstance(parts, list) else parts for n, parts in d["payload"]["regions"].items()}}}
                if d["kind"] == "page" and isinstance(d["payload"].get("regions"), dict) else d for d in unpacked[path] if d["kind"] in ("page", "form", "data-source", "action")]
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
    from spare import lean   # it reads this module
    before, now = lean(given(load(ref))), lean(given(load()))
    moved = {key for kind, key in before if kind == "container" and key.startswith("screen/") and (kind, key) not in now and ("page", cv.origin_of(before[(kind, key)]).get("key")) in now}
    names = {key.split("/")[-1][:-5] for key in moved}
    for (kind, _), doc in before.items():
        if kind == "container" and doc["kind"] == "module" and (doc["payload"].get("contents") or {}).get("screens"):
            doc["payload"]["contents"]["screens"] = [s for s in doc["payload"]["contents"]["screens"] if s not in names]
    differ = [at for at in sorted({*before, *now}) if not ms.same(before.get(at), now.get(at)) and not (at[0] == "container" and at[1] in moved)]
    for at in differ:
        print("DIFFERENT", *at, "" if at in before and at in now else "(new)" if at in now else "(gone)")
    print(f"{len(now)} compared with {ref}: {dict(Counter(k for k, _ in now))}; {len(moved)} screens moved; {len(differ)} differences")
    return 1 if differ else 0


def stays() -> None:
    docs = load()
    used, rows, count = users(docs), [], Counter()
    for path, doc in docs.items():
        if doc["kind"] != "model":
            continue
        for (section, key), reason in convert_model(doc, used)[1].items():
            by = sorted({u if isinstance(u, str) else f"{u[0][:-1]} {u[1]}" for u in used.get((section, key), set())})
            rows.append(f"| {doc['key']} | {section} | `{key}` | {reason}{': ' + ', '.join(by[:3]) + (f' and {len(by) - 3} more' if len(by) > 3 else '') if by else ''} |")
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
