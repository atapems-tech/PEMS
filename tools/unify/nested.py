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
