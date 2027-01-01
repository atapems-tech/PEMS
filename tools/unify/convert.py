#!/usr/bin/env python3
"""The containers of the definitions on disk: reads them, unpacks the old documents each holds, and checks them (docs/guidelines/14-four-kinds-structure.md).

    python tools/unify/convert.py --check   # every key held once, known sections, workflows and screens inside too, sound menus, no file too large
    python tools/unify/test_convert.py      # the self-test

The conversion of 14 December 2026 that made the containers is done; its code stands in the history of this file. Standard library only.
"""
from __future__ import annotations

import argparse
import json
import subprocess
import sys
from collections import defaultdict
from pathlib import Path

import derived_words
import part_shapes
import seed_rows
import shared_pieces
import grant_shapes
import model_sections
import nested
import step_shapes

ROOT = Path(__file__).resolve().parents[2]
DEFS = "PEMS.Persistence/Definitions/System"
HERE = Path(__file__).resolve().parent
CATALOG = "PEMS.Application/Definitions"
MAX_BYTES = 1_048_576   # the store refuses a larger file (DefinitionLimits.MaxPayloadBytes, FileDefinitionStore; tools/module-guard)
MAX_SHARE = 0.70        # a container over 70% of the limit is a problem (room for later members; the light test ContainerSizeTests says the same)

NEW_KINDS = ["module", "model", "flow", "screen"]

# The member sections: old documents kept whole (envelope without kind and key), by old key.
MEMBER_KIND = {"pages": "page", "forms": "form", "sources": "data-source", "actions": "action", "permissions": "permission-set",
               "seed": "reference-data", "components": "component", "layouts": "layout"}
HEAD = {"model": "model", "flow": "flow", "screen": "screen", "module": "module"}
SECTION_ORDER = {
    "model": ["model", "shared", "menu", "storage", "fields", "rules", "numbering", "access", "list", "form", "detail", "views", "reminders", "search",
    "index",
              "defaults", "seed", "import", "palette", "pages", "forms", "sources", "actions", "components"],
    "flow": ["flow", "shared", "facts", "statuses", "transitions", "actors", "timers", "effects", "legacy", "rows"],
    "screen": ["screen", "shared", "menu", "pages", "forms", "sources", "actions", "components"],
    "module": ["module", "release", "shared", "contents", "access", "menu", "permissions", "settings",
               "seed", "pages", "forms", "sources", "actions", "components", "layouts"],
}

# Old payload property -> (section, property in the section; None = the whole section). Extensible: an unknown property stops the run, so a
# new one gets its row here and in the guideline (chapter 14) in the same commit.
HEAD_MAP = {
    "model": {"titleField": ("model", "titleField"),
              "system": ("model", "system"), "fields": ("fields", None), "indexes": ("storage", "indexes"), "unique": ("rules", "unique"),
              "rules": ("rules", "validation"), "rowAccess": ("access", "rowAccess"), "rights": ("access", "rights"),
              "adopt": ("storage", "adopt"),   # an adopted EF table (F1 of the fast waves)
              "changed": ("storage", "changed"),   # the fields whose type changed after they were published
              "singleton": ("model", "singleton"), "options": ("model", "options"), "reminders": ("reminders", None), "search": ("search", None),
              "index": ("index", None),   # the knowledge-base entry of a record
              "everyone": ("access", "everyone"), "accessOf": ("access", "of"), "derivedOff": ("access", "derivedOff"), "derived": ("access", "derived"),
              "grants": ("access", "grants"), "fixed": ("access", "fixed"),   # who reads a few fields, and the roles that come with the product
              "gates": ("access", "gates"), "conditions": ("access", "conditions"),
              "permissions": ("access", "permissions"), "listPage": ("list", "page"),   # the permissions the model names itself, and its list
              "detailPage": ("detail", "page"),   # the page the model names as its detail page
              # the files of a record (ModelAttachments)
              "attachments": ("storage", "attachments"), "follows": ("storage", "follows"), "persons": ("storage", "persons"),
              "palette": ("palette", None)},
    "flow": {"module": ("flow", "module"), "context": ("flow", "context"), "name": ("flow", "name"), "description": ("flow", "description"),
                 "slug": ("flow", "slug"), "model": ("flow", "model"), "of": ("flow", "of"), "start": ("flow", "start"),
                 "statuses": ("statuses", None),
                 "transitions": ("transitions", None), "legacy": ("legacy", None), "timers": ("timers", None),
                 "facts": ("facts", None), "rows": ("rows", None), "contract": ("flow", "contract")},   # flow timers
    "screen": None,   # every property of an old screen goes to the screen section unchanged
    # the shell reads the settings groups
    "module": {"enabled": ("module", "enabled"), "enabledFrom": ("module", "enabledFrom"), "order": ("module", "order"), "license": ("module", "license"),
    "settings": ("settings", None)},
}


RIGHTS = {"read", "create", "edit", "delete"}   # the rights a model may name itself


class ConvertError(Exception):
    pass


def dump(obj) -> str:
    return json.dumps(obj, ensure_ascii=False, indent=2) + "\n"


def git(*args: str) -> str:
    return subprocess.run(["git", *args], cwd=ROOT, check=True, capture_output=True, text=True, encoding="utf-8").stdout


# ------------------------------------------------------------------------------------------------------------------- the conversion


# ------------------------------------------------------------------------------------------------------------------------ unpacking

HEAD_OWN = {"module", "slug"}


def head_of(container: dict) -> dict:
    """What a container says of itself, as the engines read it (DefinitionSections.cs: Head); empty when it says nothing."""
    kind, payload = container["kind"], container["payload"]
    mapping = HEAD_MAP[kind]
    if mapping is None:
        return {name: value for name, value in (payload.get(HEAD[kind]) or {}).items() if name not in HEAD_OWN}
    held = {prop: payload.get(section) if sub is None else (payload.get(section) or {}).get(sub) for prop, (section, sub) in mapping.items()}
    return {prop: value for prop, value in held.items() if value is not None}


def written_out(container: dict) -> dict:
    """The container with every short shape written out."""
    return model_sections.titled(derived_words.whole(seed_rows.whole(grant_shapes.whole(step_shapes.whole(part_shapes.whole(shared_pieces.whole(container)))))))


def unpack(container: dict) -> list[dict]:
    """The parts a container holds: its head from its sections, the members whole."""
    out = []
    container = written_out(container)
    kind, payload = container["kind"], model_sections.whole(container["payload"], container["key"])
    app = container.get("appKey", "core")
    if head := head_of({**container, "payload": payload}):
        out.append({"kind": kind, **{k: v for k, v in container.items() if k not in ("kind", "payload")}, "payload": head})
    for section, old_kind in MEMBER_KIND.items():
        for old_key, member in (payload.get(section) or {}).items():
            if section in model_sections.HELD and "payload" not in member:
                continue   # a short entry: below, with what it gives
            doc = {"kind": old_kind, "key": old_key}
            if "appKey" not in member:
                doc["appKey"] = app
            doc.update(member)
            out.append(doc)
    # what the entries of list, detail, views and form give, and the short entries of the member sections
    out += [{"kind": MEMBER_KIND[section], "key": key, "appKey": app, **member}
        for section, key, member, _ in model_sections.expand(container["key"], container)]
    return out


def oversize(files: dict[str, bytes]) -> list[str]:
    """The containers over MAX_SHARE of the store limit (the size guard)."""
    limit = int(MAX_BYTES * MAX_SHARE)
    return [f"{path}: {len(data)} bytes, over {int(MAX_SHARE * 100)}% of the store limit ({limit} of {MAX_BYTES}); move members to another container"
            for path, data in files.items() if len(data) > limit]


# a module's menu section is the source of its sidebar section (MenuSection.cs reads it); these are the properties it reads
MENU_SECTION_PROPS = {"order", "titleKey", "title", "icon", "rule", "badge", "activeControllers", "activeArea", "hidden", "menuTitle", "servedAs", "linkSuffix",
    "items"}
MENU_ITEM_PROPS = {"key", "parent", "kind", "order", "titleKey", "title", "icon", "rule", "page", "form", "url", "newTab", "badge", "activeControllers",
                   "activeArea", "hidden", "permission", "roles"}
# a model or a screen writes its place: { in, order }, or links with several places (MenuSection.PlaceProperties)
MENU_TARGETS = ("page", "form", "model", "screen", "url")
MENU_PLACE_PROPS = {"in", "key", "order", "title", "icon", "hidden", "badge", "newTab", "permission", "roles", *MENU_TARGETS}


def menu_problems(path: str, menu, pages: set[str]) -> list[str]:
    """What is wrong with the menu section of a module container: a property nothing reads, an item that is not an object, a link
    without a title whose page no container holds (the sidebar would lose it), a key used twice. An item without a title that names no page is left
    out of the sidebar, as the menus written in code did."""
    if not isinstance(menu, dict):
        return [f"{path}: the menu is not an object"]
    out = [f"{path}: menu.{p} is not a property of a module menu" for p in menu if p not in MENU_SECTION_PROPS]
    keys = set()
    for i, item in enumerate(menu.get("items") or []):
        if not isinstance(item, dict):
            out.append(f"{path}: menu.items[{i}] is not an object")
            continue
        out += [f"{path}: menu.items[{i}].{p} is not a property of a menu item" for p in item if p not in MENU_ITEM_PROPS]
        page = item.get("page")
        if "title" not in item and "titleKey" not in item and isinstance(page, str) and page not in pages:
            out.append(f"{path}: menu.items[{i}] has no title and no published page to take it from")   # an item with neither is left out, as before
        key = item.get("key") or (page + (menu.get("linkSuffix") or "") if isinstance(page, str) else None)
        if key in keys:
            out.append(f"{path}: menu.items[{i}] uses the key {key} twice")
        keys.add(key)
    return out


def place_problems(path: str, doc: dict, pages: set[str], submenus: set[str], used: dict[str, str]) -> list[str]:
    """What is wrong with the place of a model or a screen in the side menu: a property nothing reads, a submenu no module has, a page
    no container holds, a key another entry has (`used`: key -> where)."""
    menu = doc["payload"]["menu"]
    links = menu.get("links", [menu]) if isinstance(menu, dict) else None
    if not isinstance(links, list) or not all(isinstance(p, dict) for p in links):
        return [f"{path}: menu is a place {{ in, order }} or {{ links: [places] }}"]
    out = []
    for i, place in enumerate(links):
        at = f"{path}: menu.links[{i}]" if "links" in menu else f"{path}: menu"
        out += [f"{at}.{p} is not a property of a place" for p in place if p not in MENU_PLACE_PROPS]
        if "in" in place and place["in"] not in submenus:
            out.append(f"{at}: no module has the submenu {place['in']}")
        if not isinstance(place.get("order"), int):
            out.append(f"{at}: order is a whole number")
        own = model_sections.own_page(doc["kind"], doc["payload"])
        target = next((t for t in MENU_TARGETS if t in place), None)
        opened = place[target] if target else own or doc["key"]
        if (target == "page" or target is None and own) and opened not in pages:
            out.append(f"{at}: no container holds the page {opened}")
        key = place.get("key", opened)
        if key in used:
            out.append(f"{at}: the key {key} is already in {used[key]}")
        used[key] = path
    return out


def menus_of(files: dict[str, str]) -> dict[str, dict]:
    """The containers with a menu section, by path (a file that is not valid JSON is told elsewhere)."""
    out = {}
    for path, text in sorted(files.items()):
        try:
            doc = json.loads(text)
        except json.JSONDecodeError:
            continue
        if isinstance(doc, dict) and isinstance(doc.get("payload"), dict) and doc["payload"].get("menu") is not None:
            out[path] = doc
    return out


def twice_said(path: str, doc: dict) -> list[str]:
    """What a container says that stands somewhere else already (chapter 10, section 0.2a): the key says the module and the slug, a flow names its model, the
    module writes the starting rows, and a screen is a page."""
    kind, key, payload = doc["kind"], doc["key"], doc["payload"]
    head, (module, _, slug) = payload[HEAD[kind]], key.partition(".")
    out = [f"{path}: {HEAD[kind]}.{name} is not what the key says" for name, value in (("module", module), ("slug", slug or key))
           if kind in ("model", "screen") and head.get(name, value) != value]
    gone = {"model": ("legacy", "workflow", "origin"), "flow": ("origin",), "screen": ("origin", "replaces"), "module": ("origin",)}[kind]
    out += [f"{path}: {HEAD[kind]}.{name} is read by nothing" for name in gone if name in head]
    if kind == "model" and "seed" in payload:
        out.append(f"{path}: the starting rows stand in the module")
    if kind == "screen" and not payload.get("pages") and not set(head) - HEAD_OWN:
        out.append(f"{path}: a screen is a page; what belongs to no page stands in the module")
    return out


def contents_problems(files: dict[str, str]) -> list[str]:
    """The module of a model, flow or screen (the module switch goes by it) is the one its key starts with; one of another module is listed in the
    `contents` of exactly one, and a module lists nothing else."""
    listed, there = defaultdict(list), set()
    for path, text in sorted(files.items()):
        kind, _, name = path.split("/", 2)
        if kind != "module":
            there.add((kind, name.removesuffix(".json")))
            continue
        try:
            contents = json.loads(text)["payload"].get("contents") or {}
            for of in ("model", "flow", "screen"):
                for key in contents.get(of + "s") or []:
                    listed[(of, key)].append(name.removesuffix(".json"))
        except (json.JSONDecodeError, KeyError, TypeError, AttributeError):
            continue   # named by the checks above
    modules = {path.split("/")[2].removesuffix(".json") for path in files if path.startswith("module/")}
    problems = [f"{of} {key}: of no module; one of them lists it in its contents" for (of, key) in sorted(there)
                if (of, key) not in listed and key.split(".")[0] not in modules]
    problems += [f"{of} {key}: in the contents of {len(by)} modules {by}" for (of, key), by in sorted(listed.items()) if len(by) > 1]
    problems += [f"module {by[0]}: lists its own {of} {key}, whose key says it" for (of, key), by in sorted(listed.items()) if key.split(".")[0] in by]
    return problems + [f"module {', '.join(by)}: lists the {of} {key}, which is not there" for (of, key), by in sorted(listed.items())
        if (of, key) not in there]


def regions_of(node) -> set[str]:
    """The regions a layout draws."""
    if isinstance(node, list):
        return set().union(*map(regions_of, node))
    if not isinstance(node, dict):
        return set()
    return ({node["region"]} if isinstance(node.get("region"), str) else set()).union(*map(regions_of, node.values()))


ADMIN = json.loads((ROOT / DEFS / "module/core/admin.json").read_text(encoding="utf-8"))["payload"]
LAYOUTS = {key: regions_of(layout["payload"]) for key, layout in ADMIN["layouts"].items()}
BUTTON = set(json.loads((ROOT / CATALOG / "definition-catalog.json").read_text(encoding="utf-8"))["definitions"]["rowButton"]["properties"])


def region_problems(path: str, page: dict) -> list[str]:
    """A page fills only regions its layout draws; the program would log the others and show nothing."""
    filled, drawn = page["payload"].get("regions"), LAYOUTS.get(str(page["payload"].get("layout")))
    lost = [name for name, parts in filled.items() if parts and name not in drawn] if drawn and isinstance(filled, dict) else []
    return [f"{path}: page {page['key']} fills {lost}, which the layout {page['payload']['layout']} does not have"] if lost else []


def button_problems(path: str, node) -> list[str]:
    """A button of a row has only inputs of the catalog (definitions/rowButton)."""
    if isinstance(node, list):
        return [p for one in node for p in button_problems(path, one)]
    if not isinstance(node, dict):
        return []
    buttons = [b for b in node["buttons"] if isinstance(b, dict)] if isinstance(node.get("buttons"), list) else []
    return [f"{path}: button {b.get('key')} has the unknown inputs {sorted({*b} - BUTTON)}" for b in buttons if {*b} - BUTTON] \
        + [p for one in node.values() for p in button_problems(path, one)]


def apart(files: dict[str, str]) -> tuple[dict[str, str], list[str]]:
    """The files with each held workflow and screen as a container beside the one that holds it, and the keys two of them hold."""
    out, twice = {}, []
    for path, text in files.items():
        try:
            held = nested.apart({path: json.loads(text)})
        except (json.JSONDecodeError, KeyError, TypeError, AttributeError):
            held = None   # check_containers says what is wrong with it
        twice += [f"{p}: held by 2 files, one of them {path}" for p in (held or {}) if p in out]
        out |= {path: text} if held is None else {p: text if p == path and len(held) == 1 else dump(doc) for p, doc in held.items()}
    return out, twice


def check_containers(files: dict[str, str]) -> list[str]:
    """What is wrong with the containers (path relative to the definitions folder -> text): each file is a container of the four kinds at its path, with known
    sections; each
    (kind, key) is held by exactly one container; each menu is well formed; no file is over the size guard."""
    (parts, problems), held = apart(files), defaultdict(list)
    for path, text in sorted(parts.items()):
        try:
            doc = json.loads(text)
        except json.JSONDecodeError as ex:
            problems.append(f"{path}: not valid JSON ({ex})")
            continue
        kind, key, app = doc.get("kind"), doc.get("key"), doc.get("appKey", "core")
        if kind not in NEW_KINDS or not isinstance(key, str) or path != f"{kind}/{app}/{key}.json":
            problems.append(f"{path}: not a container of the four kinds at {kind}/{app}/{key}.json")
            continue
        payload = doc.get("payload")
        if not isinstance(payload, dict) or not isinstance(payload.get(HEAD[kind]), dict):
            problems.append(f"{path}: the payload has no '{HEAD[kind]}' section")
            continue
        unknown = [name for name in payload if name not in SECTION_ORDER[kind]]
        if unknown:
            problems.append(f"{path}: sections {unknown} are not in the spec of a {kind} (docs/guidelines/14-four-kinds-structure.md)")
        named = (payload.get("access") or {}).get("permissions") if kind == "model" else None
        if isinstance(named, dict) and set(named) != RIGHTS:
            problems.append(f"{path}: access.permissions names one permission for each of read, create, edit and delete")   # ModelRights.Validate
        problems += twice_said(path, doc)
        for section in MEMBER_KIND:
            members = payload.get(section)
            if members is None or section not in SECTION_ORDER[kind]:
                continue
            if not isinstance(members,
                    dict) or not all(isinstance(m, dict) and isinstance(m.get("payload"), (dict, list)) or section in model_sections.HELD
                    and isinstance(m, dict) and not {"payload", "appKey"} & {*m} for m in members.values()):
                problems.append(f"{path}: the section '{section}' is not an object of old documents, or of short entries, by old key")
                break
        else:
            try:
                for old in unpack(doc):
                    held[(old["kind"], old["key"])].append(path)
                    problems += region_problems(path, old) if old["kind"] == "page" else []
                problems += button_problems(path, shared_pieces.whole(doc)["payload"].get("list"))
            except (KeyError, TypeError, AttributeError, IndexError) as ex:
                problems.append(f"{path}: the head, or an entry of a section, does not give what it holds ({ex!r})")
    for (kind, key), paths in sorted(held.items()):
        if len(paths) > 1:
            problems.append(f"{kind} {key}: held by {len(paths)} containers {paths}")
    problems += contents_problems(parts)
    pages = {key for (kind, key) in held if kind == "page"}
    placed = menus_of(parts)
    submenus, used = set(), {}
    for path, doc in placed.items():
        if path.startswith("module/"):
            problems += menu_problems(path, doc["payload"]["menu"], pages)
            menu = doc["payload"]["menu"] if isinstance(doc["payload"]["menu"], dict) else {}
            submenus.update([doc["key"], *(i.get("key") for i in menu.get("items") or [] if isinstance(i, dict) and i.get("kind", "link") != "link")])
    for path, doc in placed.items():
        if not path.startswith("module/"):
            problems += place_problems(path, doc, pages, submenus, used)
    problems += oversize({p: t.encode("utf-8") for p, t in sorted(files.items())})
    return problems


def read_containers(root: Path) -> dict[str, str]:
    base = root / DEFS
    return {p.relative_to(base).as_posix(): p.read_text(encoding="utf-8-sig") for k in NEW_KINDS for p in sorted((base / k).rglob("*.json"))}


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--check", action="store_true", required=True, help="check the containers on disk; write nothing")
    ap.parse_args(argv)
    sys.stdout.reconfigure(encoding="utf-8")
    files = read_containers(ROOT)
    problems = [f"{p}: a workflow stands in its model and a screen in its module" for p in files if p.startswith(("flow/", "screen/"))] + check_containers(files)
    for p in problems:
        print("PROBLEM " + p)
    print(f"{len(files)} containers checked, {len(problems)} problems")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
