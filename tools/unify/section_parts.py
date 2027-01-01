"""The regions of a page: its list, its records. Standard library only."""
from __future__ import annotations

from section_words import LIST, LIST_PAGE, TABLE, TITLED, parts_of


def list_part(regions) -> dict | None:
    """The part that shows the list of its entry; None when the page is the list alone."""
    return next((p for p in parts_of(regions) if LIST in p), None)


def list_args(key: str, e: dict, place: dict | None) -> dict:
    """What a list is given when its entry says nothing else: its rows, and as a list page also its look and the key of its saved views; a titled table its
    title."""
    args = ({"url": "/d/" + ((e.get("rows") or {}).get("key") or key + ("" if TABLE in e else "-grid"))}
        | ({"id": place["id"]} if place and "id" in place else {}))
    if place and place[LIST] == TITLED:
        return args | {"title": e["title"]}
    return args | ({"viewsKey": key} if place is None or place[LIST] == LIST_PAGE else {})


def with_list(regions: dict, args: dict) -> dict:
    """The regions with the list where its part stands."""
    def part(p):
        return {**{k: v for k, v in p.items() if k != LIST}, "component": p[LIST], "inputs": args} if isinstance(p, dict) and LIST in p else p
    return {name: [part(p) for p in parts] if isinstance(parts, list) else parts for name, parts in regions.items()}


def shown_parts(regions, change):
    """The regions of a page with the fields of every record-view changed: `change(fields, the address of its record)`."""
    def part(p):
        fields = (p.get("inputs") or {}).get("fields") if isinstance(p, dict) and p.get("component") == "record-view" else None
        source = ((p.get("bindings") or {}).get("record") or {}).get("source") if fields else None
        return {**p, "inputs": {**p["inputs"], "fields": change(fields, source)}} if isinstance(fields, list) else p
    return {name: [part(p) for p in parts] if isinstance(parts, list) else parts for name, parts in regions.items()} if isinstance(regions, dict) else regions
