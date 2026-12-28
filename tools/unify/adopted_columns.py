"""The columns of an adopted table as its model writes them: short in the file, whole for the engine. Standard library only."""
from __future__ import annotations

import re

from section_words import whole_field

SAME = "same"
OF_TABLE = {"entity", "objectTypes"}   # a flow that names one of these had no record type


def column_of(field: dict | None, slug: str) -> str:
    """The column of an adopted table that has the name of its field: OrderDate of order-date, and SupplierId of the lookup supplier."""
    name = old_name(field, slug)
    return name[:1].upper() + name[1:]


def old_name(field: dict | None, slug: str) -> str:
    """The name of a field of a record type: orderDate of order-date, and supplierId of the lookup supplier."""
    return re.sub("-(.)", lambda c: c[1].upper(), slug) + ("Id" if (field or {}).get("type") == "lookup" else "")


def former(key: str) -> str:
    """What the record type of a model, or the workflow of its flow, was called: shop-order for shop.order."""
    return key.replace(".", "-")


def old_names(payload: dict, legacy: dict) -> dict:
    """The old names of the fields that `legacy.columns` of a converted model does not name; not those of the fields its `choices` fill."""
    known = {*(legacy.get("columns") or {}).values(), *(c.get("field") for c in legacy.get("choices") or [])}
    names = {f["slug"]: old_name(f, f["slug"]) for f in payload.get("fields") or [] if f.get("slug")}
    return {old: slug for slug, old in names.items() if old != slug and slug not in known}


def of_model(payload: dict, legacy, key: str):
    """`legacy` of a model written out; `true` when only its name changed."""
    legacy = {} if legacy is True else legacy
    if not isinstance(legacy, dict):
        return legacy
    columns = {**old_names(payload, legacy), **(legacy.get("columns") or {})}
    views = [{"key": v} if isinstance(v, str) else v for v in legacy.get("views") or []]
    rest = {k: v for k, v in legacy.items() if k not in ("columns", "views")}
    return {"recordType": former(key), **rest, **({"views": views} if views else {}), **({"columns": columns} if columns else {})}


def of_flow(legacy, key: str):
    """`legacy` of a flow written out: a stage in a list was called like its status, and only a flow over an old table had no record type."""
    if not isinstance(legacy, dict) or "stages" not in legacy:
        return legacy
    stages = legacy["stages"]
    whole_one = {**legacy, "stages": {s: s for s in stages} if isinstance(stages, list) else stages}
    return whole_one if legacy.keys() & OF_TABLE else {"recordType": former(key), "workflow": former(key), **whole_one}


def whole_legacy(payload: dict, key: str) -> dict:
    """The sections of a converted model or flow with what its `legacy` leaves out."""
    head = payload.get("model")
    if isinstance(head, dict) and "legacy" in head:
        return {**payload, "model": {**head, "legacy": of_model(payload, head["legacy"], key)}}
    return {**payload, "legacy": of_flow(payload["legacy"], key)} if "flow" in payload and "legacy" in payload else payload


def short_legacy(payload: dict, key: str) -> dict:
    """The sections of a converted model or flow whose `legacy` says only what nobody would guess."""
    head = payload.get("model")
    if isinstance(head, dict) and isinstance(head.get("legacy"), dict):
        legacy = {k: v for k, v in head["legacy"].items() if (k, v) != ("recordType", former(key)) and k != "columns"}
        guessed = old_names(payload, legacy)
        columns = {old: slug for old, slug in (head["legacy"].get("columns") or {}).items() if guessed.get(old) != slug}
        if "views" in legacy:
            legacy["views"] = [v["key"] if isinstance(v, dict) and v.keys() == {"key"} else v for v in legacy["views"]]
        return {**payload, "model": {**head, "legacy": {**legacy, **({"columns": columns} if columns else {})} or True}}
    if "flow" in payload and isinstance(payload.get("legacy"), dict) and "stages" in payload["legacy"]:
        legacy, table = payload["legacy"], payload["legacy"].keys() & OF_TABLE
        stages = legacy["stages"]
        same = isinstance(stages, dict) and stages and all(k == v for k, v in stages.items())
        said = {k: v for k, v in legacy.items() if table or k not in ("recordType", "workflow") or v != former(key)}
        return {**payload, "legacy": {**said, "stages": list(stages) if same else stages}}
    return payload


def whole(payload: dict, key: str) -> dict:
    """The sections of a model with what its fields, its storage and its old names leave out."""
    payload = whole_legacy(payload, key)
    return whole_storage({**payload, "fields": [whole_field(f) for f in payload["fields"]]} if isinstance(payload.get("fields"), list) else payload)


def whole_storage(payload: dict) -> dict:
    """The sections of a model with every column its adoption names: `same` lists the fields whose column has their own name."""
    adopt = (payload.get("storage") or {}).get("adopt")
    if not isinstance(adopt, dict) or SAME not in adopt:
        return payload
    fields = {f.get("slug"): f for f in payload.get("fields") or []}
    columns = {**{slug: column_of(fields.get(slug), slug) for slug in adopt[SAME]}, **(adopt.get("columns") or {})}
    return {**payload, "storage": {**payload["storage"], "adopt": {**{k: v for k, v in adopt.items() if k != SAME}, "columns": columns}}}
