#!/usr/bin/env python3
"""A part that follows the filters of its page, the same rule as PEMS.Application/Definitions/FilteredParts.cs.

    python tools/unify/filtered_parts.py --write [module ...]    # writes these parts short (of every module when none is named)
    python tools/unify/filtered_parts.py --check [module ...]    # answers 1 when a part could be shorter

`"filtered": true`: every address of rows (/d/key) in the part asks `f.{name}` for each filter of the page, with the value of the page. A list names the
filters it follows; a filter the address asks already stays as it is written. The `exportUrl` of a list and what a table is `asked` (`"asked": "?"`)
follow them too, as does the link (`href`) of an export (`/a/key`) or a document (`/x/key`, which takes the plain names), and the `args` of a list page say `filtered` as a part does. A part is kept short only when it gives back the same part. Standard library only.
"""
from __future__ import annotations

import sys

import section_words as ms

ROWS = "/d/"
DOWNLOAD = "/x/"


def whole_regions(regions):
    """The regions with the filters in the addresses of the parts that follow them."""
    if not any(ms.FILTERED in p for p in ms.parts_of(regions)):
        return regions
    every = names_of(regions)
    return changed(regions, lambda p: follow(p, every) if ms.FILTERED in p else p)


def follow(part: dict, every: list[str]) -> dict:
    return ask({k: v for k, v in part.items() if k != ms.FILTERED}, every if part[ms.FILTERED] is True else part[ms.FILTERED] or [])


def whole_lists(node):
    """The sections with the filters in the addresses of the list pages that follow them (`args` beside `parts`)."""
    if isinstance(node, list):
        return [whole_lists(v) for v in node]
    if not isinstance(node, dict):
        return node
    out = {k: whole_lists(v) for k, v in node.items()}
    if isinstance(out.get("args"), dict) and ms.FILTERED in out["args"]:
        out["args"] = follow(out["args"], names_of(out.get("parts")))
    return out


def names_of(regions) -> list[str]:
    """The filters of a page by name, in their order."""
    fields = [f for p in ms.parts_of(regions)
        for f in (p["filters"] if isinstance(p.get("filters"), list) else (p.get("inputs") or {}).get("fields") or [] if p.get("component") == ms.FILTERS
        else [])]
    return list(dict.fromkeys(n for f in fields if (n := f.get("name") if isinstance(f, dict) else f)))


def is_address(node, key=None) -> bool:
    return isinstance(node, str) and (node.startswith(ROWS) or key in ("exportUrl", "asked") or key == "href" and node.startswith((DOWNLOAD, "/a/")))


def ask(node, names: list[str], key=None):
    if isinstance(node, dict):
        return {k: ask(v, names, k) for k, v in node.items()}
    if isinstance(node, list):
        return [ask(v, names) for v in node]
    if not is_address(node, key):
        return node
    before = before_of(node)
    for name in names:
        if f"?{before}{name}=" not in node and f"&{before}{name}=" not in node:
            node += f"{'' if node.endswith('?') else '&' if '?' in node else '?'}{asked(name, before)}"
    return node


def before_of(address: str) -> str:
    """A document takes the plain names, every other address the filters (`f.`)."""
    return "" if address.startswith(DOWNLOAD) else "f."


def asked_in(node, every: list[str], key=None) -> set[str]:
    """The filters the addresses of a part ask."""
    if isinstance(node, dict):
        return set().union(*(asked_in(v, every, k) for k, v in node.items()))
    if isinstance(node, list):
        return set().union(*(asked_in(v, every) for v in node))
    return {n for n in every if asked(n, before_of(node)) in node.partition("?")[2].split("&")} if is_address(node, key) else set()


def asked(name: str, before: str = "f.") -> str:
    return f"{before}{name}={{{{params.{name}|url}}}}"


def changed(regions, change):
    return ({name: [change(p) if isinstance(p, dict) else p for p in parts] if isinstance(parts, list) else parts for name, parts in regions.items()}
        if isinstance(regions, dict) else regions)


# ------------------------------------------------------------------------------------------------------------------------------ writing short
def short_part(part: dict, every: list[str]) -> dict:
    """The part without the filters its addresses ask."""
    if ms.FILTERED in part or not every:
        return part
    asks = asked_in(part, every)
    names = [n for n in every if n in asks]

    def without(node, key=None):
        if isinstance(node, dict):
            return {k: without(v, k) for k, v in node.items()}
        if isinstance(node, list):
            return [without(v) for v in node]
        if not is_address(node, key) or "?" not in node:
            return node
        address, query = node.split("?", 1)
        rest = [q for q in query.split("&") if q not in {asked(n, before_of(address)) for n in names}]
        return address + ("?" + "&".join(rest) if rest or not address else "")
    new = {**without(part), ms.FILTERED: True if names == every else names}
    return new if names and ask({k: v for k, v in new.items() if k != ms.FILTERED}, names) == part else part


def short(doc: dict) -> dict:
    """The container with the parts that follow the filters of their page written short."""
    def go(node):
        if isinstance(node, list):
            return [go(v) for v in node]
        if not isinstance(node, dict):
            return node
        out = {k: go(v) for k, v in node.items()}
        if isinstance(out.get("parts"), dict) and (every := names_of(out["parts"])):
            out["parts"] = changed(out["parts"], lambda p: short_part(p, every))
            if isinstance(out.get("args"), dict):
                out["args"] = short_part(out["args"], every)
        return out
    return {**doc, "payload": go(doc["payload"])}


if __name__ == "__main__":
    import shorten
    sys.exit(shorten.shape_files(short, "parts", __doc__))
