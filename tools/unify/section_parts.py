"""The regions of a page: its parts written out, its list, its filters. Standard library only."""
from __future__ import annotations

import filtered_parts
import part_shapes
from section_words import BLOCKS, LIST, LIST_PAGE, PART, TABLE, TILES, TITLED, line, over, parts_of, standard, with_options

def whole_parts(regions):
    """The regions with their short parts written out, after the filters they follow: `blocks` is a part of texts and links, `tiles` a row of figures of one
    source, each tile with the field its `value` shows."""
    def parts(p):
        if not isinstance(p, dict) or "component" in p or not (BLOCKS in p or TILES in p):
            return [part_shapes.whole_part(p)]
        if BLOCKS in p:
            return [{**{k: v for k, v in p.items() if k != BLOCKS}, "component": "content-blocks", "inputs": {"id": p["id"], BLOCKS: p[BLOCKS]}}]
        all_of = {k: v for k, v in p.items() if k not in (TILES, "source")}
        return [{**all_of, **{k: v for k, v in tile.items() if k in PART}, "component": "kpi-tile",
            "inputs": {k: v for k, v in tile.items() if k not in PART and k != "value"},
                 "bindings": {"record": {"source": p["source"], "first": True, "map": {"value": tile["value"]}}}} for tile in p[TILES]]
    regions = filtered_parts.whole_regions(regions)
    return ({name: [w for p in some for w in parts(p)] if isinstance(some, list) else some for name, some in regions.items()} if isinstance(regions, dict)
        else regions)


def list_part(regions) -> dict | None:
    """The part that shows the list of its entry; None when the page is the list alone."""
    return next((p for p in parts_of(regions) if LIST in p), None)


def list_args(key: str, e: dict, place: dict | None) -> dict:
    """What a list is given when its entry says nothing else: its rows, and as a list page also its look and the key of its saved views; a titled table its
    title."""
    args = ({"url": "/d/" + ((e.get("rows") or {}).get("key") or key + ("" if TABLE in e else "-grid"))}
        | ({"id": place["id"]} if place and "id" in place else {}))
    if place and place[LIST] == TITLED:
        return args | {"title": e["title"], "density": "compact"}
    return args | ({"viewsKey": key, "variant": "minimal", "fit": "viewport", "density": "compact"} if place is None or place[LIST] == LIST_PAGE else {})


def with_list(regions: dict, args: dict) -> dict:
    """The regions with the list where its part stands."""
    def part(p):
        return {**{k: v for k, v in p.items() if k != LIST}, "component": p[LIST], "inputs": args} if isinstance(p, dict) and LIST in p else p
    return {name: [part(p) for p in parts] if isinstance(parts, list) else parts for name, parts in regions.items()}


def filter_line(written) -> dict:
    """A filter of a page: without a label it has the standard text of its name."""
    return with_options(line(written, lambda n: over({"name": n, "label": standard(n)}, {}), "name"))


def shown_parts(regions, change):
    """The regions of a page with the fields of every record-view changed: `change(fields, the address of its record)`."""
    def part(p):
        fields = (p.get("inputs") or {}).get("fields") if isinstance(p, dict) and p.get("component") == "record-view" else None
        source = ((p.get("bindings") or {}).get("record") or {}).get("source") if fields else None
        return {**p, "inputs": {**p["inputs"], "fields": change(fields, source)}} if isinstance(fields, list) else p
    return {name: [part(p) for p in parts] if isinstance(parts, list) else parts for name, parts in regions.items()} if isinstance(regions, dict) else regions
