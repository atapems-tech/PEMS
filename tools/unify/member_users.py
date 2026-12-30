"""Which definitions use a member of a container, found by its address or by its name. Standard library only."""
from __future__ import annotations

import re

import model_sections as ms

URL = re.compile(r"(?:^|[^A-Za-z0-9_])/(p|f|d|a|x)/([A-Za-z0-9][A-Za-z0-9._-]*)")
BADGE = re.compile(r"source:([A-Za-z0-9][A-Za-z0-9._-]*)(?::\w+)?")   # the number beside a menu entry
URL_SECTION = {"p": "pages", "f": "forms", "d": "sources", "a": "actions", "x": "sources"}
BUILT = re.compile(r"/(p|f|d|a|x)/\{\{params\.(\w+)[^}]*\}\}([A-Za-z0-9._-]*)")   # an address the page puts together from a parameter
GIVEN = re.compile(r"[?&;](\w+)=([A-Za-z0-9][A-Za-z0-9._-]*)")   # a parameter an address hands over
DEF = "def:"   # a component that is a definition
# properties that never hold the key of a source, an action or a form
NO_KEY = {"model", "service", "slug", "field", "name", "id", "key", "type", "kind", "value"}
MEMBERS = ["pages", "forms", "sources", "actions", ms.TABLES]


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
    if node.startswith(DEF):
        return {(ms.TABLES, node.removeprefix(DEF))}
    if badge := BADGE.fullmatch(node):
        return {("sources", badge[1])}
    return {(URL_SECTION[a], b.rstrip(".")) for a, b in URL.findall(node)} | ({("", node)} if prop not in NO_KEY else set())


def users(containers: dict[str, dict]) -> dict[tuple[str, str], set]:
    """Who names each member of the containers: ("pages", key) and so on for a member, the container's path for its other sections."""
    documents = []
    for path, doc in containers.items():
        documents += [((s, k), e["payload"]) for s in MEMBERS for k, e in members(doc["payload"], s).items()]
        if doc["kind"] == "model":
            documents += [((s, k), d["payload"]) for s, k, d, _ in ms.expand(doc["key"], doc)]
            documents += [(path, e) for s in ms.SECTIONS for k, e in (doc["payload"].get(s) or {}).items() if ms.gives_screen(doc["payload"], s, k)]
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
