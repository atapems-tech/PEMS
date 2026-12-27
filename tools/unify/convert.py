#!/usr/bin/env python3
"""The containers of the definitions on disk: reads them, unpacks the old documents each holds, and checks them (docs/guidelines/14-four-kinds-structure.md).

    python tools/unify/convert.py --check   # every key held once, known sections, every container in the contents of one module, sound menus, no file too large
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
import shared_pieces
import grant_shapes
import model_sections
import step_shapes

ROOT = Path(__file__).resolve().parents[2]
DEFS = "PEMS.Persistence/Definitions/System"
HERE = Path(__file__).resolve().parent
CATALOG = "PEMS.Application/Definitions"
MAX_BYTES = 1_048_576   # the store refuses a larger file (DefinitionLimits.MaxPayloadBytes, FileDefinitionStore; tools/module-guard)
MAX_SHARE = 0.70        # SCRUM-1316: a container over 70% of the limit is a problem (room for later members; the light test ContainerSizeTests says the same)

NEW_KINDS = ["module", "model", "flow", "screen"]

# The member sections: old documents kept whole (envelope without kind and key), by old key.
MEMBER_KIND = {"pages": "page", "forms": "form", "sources": "data-source", "actions": "action", "permissions": "permission-set",
               "routes": "route", "seed": "reference-data", "components": "component"}
HEAD = {"model": "model", "flow": "flow", "screen": "screen", "module": "module"}
SECTION_ORDER = {
    "model": ["model", "shared", "menu", "storage", "fields", "rules", "numbering", "access", "list", "form", "detail", "views", "pdf", "reminders", "search",
    "index",
              "defaults", "seed", "import", "link", "palette", "pages", "forms", "sources", "actions", "components"],
    "flow": ["flow", "shared", "facts", "statuses", "transitions", "actors", "timers", "effects", "legacy", "rows"],
    "screen": ["screen", "shared", "menu", "pages", "forms", "sources", "actions", "components"],
    "module": ["module", "shared", "contents", "access", "menu", "permissions", "settings", "routes",
               "seed", "pages", "forms", "sources", "actions", "components"],
}

# Old payload property -> (section, property in the section; None = the whole section). Extensible: an unknown property stops the run, so a
# new one gets its row here and in the guideline (chapter 14) in the same commit.
HEAD_MAP = {
    "record-type": {"titleField": ("model", "titleField"), "fields": ("fields", None), "permissions": ("access", "permissions"),
                    "listPage": ("list", "page"), "unique": ("rules", "unique"), "rules": ("rules", "validation"),
                    "rowAccess": ("access", "rowAccess"), "defaults": ("defaults", None), "reminders": ("reminders", None),
                    "search": ("search", None)},
    "model": {"titleField": ("model", "titleField"), "legacy": ("model", "legacy"), "workflow": ("model", "workflow"),
              "system": ("model", "system"), "fields": ("fields", None), "indexes": ("storage", "indexes"), "unique": ("rules", "unique"),
              "rules": ("rules", "validation"), "rowAccess": ("access", "rowAccess"), "rights": ("access", "rights"),
              "adopt": ("storage", "adopt"),   # SCRUM-1323: an adopted EF table (F1 of the fast waves)
              "changed": ("storage", "changed"),   # SCRUM-1418: the fields whose type changed after they were published
              "singleton": ("model", "singleton"), "reminders": ("reminders", None), "search": ("search", None),   # SCRUM-1250 (N4)
              "index": ("index", None),   # SCRUM-1250 (wave 2f): the knowledge-base entry of a record
              "everyone": ("access", "everyone"), "accessOf": ("access", "of"), "derivedOff": ("access", "derivedOff"), "derived": ("access", "derived"),
              "grants": ("access", "grants"), "fixed": ("access", "fixed"),   # SCRUM-1398: who reads a few fields, and the roles that come with the product
              # SCRUM-1250 (wave 2, P19)   # SCRUM-1250 (E11, E6, E6c)
              "gates": ("access", "gates"), "conditions": ("access", "conditions"), "phaseAccess": ("access", "phaseAccess"),
              "permissions": ("access", "permissions"), "listPage": ("list", "page"),   # SCRUM-1420: the permissions the model names itself, and its list
              "detailPage": ("detail", "page"),   # SCRUM-1250 (T3): the page the model names as its detail page
              # SCRUM-1250 (E7): the files of a record (ModelAttachments)
              "attachments": ("storage", "attachments"), "follows": ("storage", "follows"), "persons": ("storage", "persons"), "link": ("link", None),
              "palette": ("palette", None)},
    "workflow": {"module": ("flow", "module"), "context": ("flow", "context"), "name": ("flow", "name"), "description": ("flow", "description"),
                 "slug": ("flow", "slug"), "model": ("flow", "model"), "of": ("flow", "of"), "start": ("flow", "start"), "stages": ("statuses", None),
                 "statuses": ("statuses", None),
                 "transitions": ("transitions", None), "legacy": ("legacy", None), "timers": ("timers", None),
                 "facts": ("facts", None), "rows": ("rows", None), "contract": ("flow", "contract")},   # SCRUM-1250 (N4): flow timers
    "screen": None,   # every property of an old screen goes to the screen section unchanged
    # SCRUM-1250 (wave 2f): the shell reads the settings groups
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

DEFAULT_ORIGIN = {"model": "model", "flow": "workflow", "screen": "screen", "module": "module"}   # DefinitionSections.cs: DefaultOrigin
HEAD_OWN = {"module", "slug", "origin", "replaces"}


def origin_of(container: dict) -> dict:
    """What the head of a container was made from: its `origin`, or without one its own kind's document under its key (DefinitionSections.cs: Head); empty
    when that document has no property."""
    kind, payload = container["kind"], container["payload"]
    head = payload.get(HEAD[kind])
    if not isinstance(head, dict) or "origin" in head:
        return (head or {}).get("origin") or {}
    old, props, taken = DEFAULT_ORIGIN[kind], [], set()
    if HEAD_MAP[old] is None:
        props = [name for name in head if name not in HEAD_OWN]
    for prop, (section, sub) in (HEAD_MAP[old] or {}).items():
        held = payload.get(section) if sub is None else (payload.get(section) or {}).get(sub)
        if held is not None and (section, sub) not in taken and not (prop == "stages" and "model" in head):
            taken.add((section, sub))
            props.append(prop)
    return {"kind": old, "key": container["key"], "props": props} if props else {}


def origin_is_spare(container: dict) -> bool:
    """Whether the container gives the same head without its `origin`."""
    head = container["payload"].get(HEAD[container["kind"]])
    if not isinstance(head, dict) or "origin" not in head:
        return False
    said = head["origin"]
    left = origin_of({**container, "payload": {**container["payload"], HEAD[container["kind"]]: {k: v for k, v in head.items() if k != "origin"}}})
    if said["kind"] == "page":
        return not left   # a page heads its own screen, and so it does without an origin when the screen section says nothing else
    if not left or (said["kind"], said["key"]) != (left["kind"], left["key"]):
        return False
    # every place of the mapping is read with or without a name in props; only a flow reads its statuses and its legacy by what props says
    return said["kind"] != "workflow" or all((prop in said["props"]) == (prop in left["props"]) for prop in ("stages", "legacy"))


def written_out(container: dict) -> dict:
    """The container with every short shape written out."""
    return model_sections.titled(derived_words.whole(grant_shapes.whole(step_shapes.whole(part_shapes.whole(shared_pieces.whole(container))))))


def unpack(container: dict) -> list[dict]:
    """The old documents a container holds, rebuilt: the head from its sections (origin.props), the members whole."""
    out = []
    container = written_out(container)
    kind, payload = container["kind"], model_sections.whole(container["payload"])
    origin = origin_of({**container, "payload": payload})
    app = container.get("appKey", "core")
    if origin and origin["kind"] != "page":
        mapping = HEAD_MAP[origin["kind"]]
        old_payload = {}
        for prop in origin["props"]:
            section, sub = ("screen", prop) if mapping is None else mapping[prop]
            old_payload[prop] = payload[section] if sub is None else payload[section][sub]
        doc = {"kind": origin["kind"], "key": origin["key"]}
        doc.update({k: v for k, v in container.items() if k not in ("kind", "key", "payload")})
        doc["payload"] = old_payload
        out.append(doc)
    for section, old_kind in MEMBER_KIND.items():
        for old_key, member in (payload.get(section) or {}).items():
            if section in model_sections.HELD and "payload" not in member:
                continue   # a short entry (SCRUM-1429): below, with what it gives
            doc = {"kind": old_kind, "key": old_key}
            if "appKey" not in member:
                doc["appKey"] = app
            doc.update(member)
            out.append(doc)
    # SCRUM-1328: what the entries of list, detail, views and form give, and the short entries of the member sections
    out += [{"kind": MEMBER_KIND[section], "key": key, "appKey": app, **member}
        for section, key, member, _ in model_sections.expand(container["key"], container)]
    return out


def oversize(files: dict[str, bytes]) -> list[str]:
    """SCRUM-1316: the containers over MAX_SHARE of the store limit (the size guard)."""
    limit = int(MAX_BYTES * MAX_SHARE)
    return [f"{path}: {len(data)} bytes, over {int(MAX_SHARE * 100)}% of the store limit ({limit} of {MAX_BYTES}); move members to another container"
            for path, data in files.items() if len(data) > limit]


# SCRUM-1250 (N1): a module's menu section is the source of its sidebar section (MenuSection.cs reads it); these are the properties it reads
MENU_SECTION_PROPS = {"order", "titleKey", "title", "icon", "rule", "badge", "activeControllers", "activeArea", "hidden", "menuTitle", "servedAs", "linkSuffix",
    "items"}
MENU_ITEM_PROPS = {"key", "parent", "kind", "order", "titleKey", "title", "icon", "rule", "page", "form", "url", "newTab", "badge", "activeControllers",
                   "activeArea", "hidden", "permission", "roles"}
# SCRUM-1387: a model or a screen writes its place: { in, order }, or links with several places (MenuSection.PlaceProperties)
MENU_TARGETS = ("page", "form", "model", "screen", "url")
MENU_PLACE_PROPS = {"in", "key", "order", "title", "icon", "hidden", "badge", "newTab", "permission", "roles", *MENU_TARGETS}


def menu_problems(path: str, menu, pages: set[str]) -> list[str]:
    """SCRUM-1250 (N1): what is wrong with the menu section of a module container: a property nothing reads, an item that is not an object, a link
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
    """SCRUM-1387: what is wrong with the place of a model or a screen in the side menu: a property nothing reads, a submenu no module has, a page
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


def contents_problems(files: dict[str, str]) -> list[str]:
    """SCRUM-1417: the module of a container is the module that lists it in `contents` (the module switch goes by it), so every model, flow and
    screen is listed by exactly one module, and a module lists only what there is."""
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
    problems = [f"{of} {key}: {'in the contents of no module' if key_modules == [] else f'in the contents of {len(key_modules)} modules {key_modules}'}"
                for (of, key) in sorted(there) if len(key_modules := listed.get((of, key), [])) != 1]
    return problems + [f"module {', '.join(modules)}: lists the {of} {key}, which is not there" for (of, key), modules in sorted(listed.items())
        if (of, key) not in there]


def regions_of(node) -> set[str]:
    """The regions a layout draws."""
    if isinstance(node, list):
        return set().union(*map(regions_of, node))
    if not isinstance(node, dict):
        return set()
    return ({node["region"]} if isinstance(node.get("region"), str) else set()).union(*map(regions_of, node.values()))


LAYOUTS = {f.stem: regions_of(json.loads(f.read_text(encoding="utf-8"))) for f in (ROOT / CATALOG / "Registered" / "layout").glob("*.json")}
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


def check_containers(files: dict[str, str]) -> list[str]:
    """What is wrong with the containers (path relative to the definitions folder -> text): each file is a container of the four kinds at its path, with known
    sections; each
    (kind, key) is held by exactly one container; each menu is well formed; no file is over the size guard."""
    problems, held = [], defaultdict(list)
    for path, text in sorted(files.items()):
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
                problems.append(f"{path}: the head does not give back its old document by origin.props, or an entry of a section its page or form ({ex!r})")
    for (kind, key), paths in sorted(held.items()):
        if len(paths) > 1:
            problems.append(f"{kind} {key}: held by {len(paths)} containers {paths}")
    problems += contents_problems(files)
    pages = {key for (kind, key) in held if kind == "page"}
    placed = menus_of(files)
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
    problems = check_containers(files)
    for p in problems:
        print("PROBLEM " + p)
    print(f"{len(files)} containers checked, {len(problems)} problems")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
