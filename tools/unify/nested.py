"""A model holds its workflows and a module its screens (NestedDefinitions.cs): each entry { title, description, payload } is a definition of its own."""
from __future__ import annotations

SECTIONS = {"model": ("workflows", "flow"), "module": ("screens", "screen")}


def named(holder: dict, key: str, payload: dict) -> dict:
    """A workflow with the model it stands in, when it does not name one itself."""
    flow = payload.get("flow") or {}
    if "model" in flow or "of" in flow:
        return payload
    own = {"model": key.split(".", 1)[1]} if holder["key"] == key else {"of": holder["key"]}
    return {**payload, "flow": {**flow, **own}}


def apart(docs: dict[str, dict]) -> dict[str, dict]:
    """The definitions of the files, each held one beside the one that holds it, under the path it would have alone."""
    out = {}
    for path, doc in docs.items():
        section, kind = SECTIONS.get(doc["kind"], ("", ""))
        held = doc["payload"].get(section) or {}
        out[path] = {**doc, "payload": {k: v for k, v in doc["payload"].items() if k != section}} if held else doc
        for key, entry in held.items():
            payload = named(doc, key, entry["payload"]) if kind == "flow" else entry["payload"]
            own = {"kind": kind, "key": key, "appKey": doc.get("appKey", "core"), "version": doc.get("version", 1)}
            out[f"{kind}/{own['appKey']}/{key}.json"] = {**own, **entry, "payload": payload}
    return out


def holds(holder: dict, doc: dict) -> bool:
    return any((d["kind"], d["key"]) == (doc["kind"], doc["key"]) for d in apart({"": holder}).values())


def put(holder: dict, doc: dict) -> dict:
    """The definition of a file with `doc` (one of `apart`) in its place: what the file holds beside it stays."""
    section, kind = SECTIONS.get(holder["kind"], ("", ""))
    held = holder["payload"].get(section)
    if (doc["kind"], doc["key"]) == (holder["kind"], holder["key"]):
        return {**doc, "payload": {**doc["payload"], section: held}} if held else doc
    entry, payload = held[doc["key"]], doc["payload"]
    if kind == "flow":   # the model it stands in is named by `named`, not in the file
        said = entry["payload"].get("flow") or {}
        head = {k: v for k, v in payload["flow"].items() if k in said or k not in ("model", "of")}
        payload = {k: head if k == "flow" else v for k, v in payload.items() if k != "flow" or head or "flow" in entry["payload"]}
    own = {k: doc[k] for k in ("title", "description") if k in doc} | {"payload": payload}
    return {**holder, "payload": {**holder["payload"], section: {**held, doc["key"]: own}}}
