"""Which model a screen shows: the names of its records, its sources and the places that lead to it. Standard library only."""
from __future__ import annotations

import convert as cv
from folding import list_url
from member_users import MEMBERS, named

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
    if cv.origin_of(doc).get("kind", "page") != "page" or set(head) - {"module", "slug", "origin"} or len(p.get("pages") or {}) != 1 or set(p) - {"screen",
            "menu", *MEMBERS}:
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
