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
    """What the workflow of a flow, and the record type it ran on, was called: shop-order for shop.order."""
    return key.replace(".", "-")


def of_flow(legacy, key: str):
    """`legacy` of a flow written out: a stage in a list was called like its status, and only a flow over an old table had no record type."""
    if not isinstance(legacy, dict) or "stages" not in legacy:
        return legacy
    stages = legacy["stages"]
    whole_one = {**legacy, "stages": {s: s for s in stages} if isinstance(stages, list) else stages}
    return whole_one if legacy.keys() & OF_TABLE else {"recordType": former(key), "workflow": former(key), **whole_one}


def whole_legacy(payload: dict, key: str) -> dict:
    """The sections of a flow with what its `legacy` leaves out."""
    return {**payload, "legacy": of_flow(payload["legacy"], key)} if "flow" in payload and "legacy" in payload else payload


def short_legacy(payload: dict, key: str) -> dict:
    """The sections of a flow whose `legacy` says only what nobody would guess."""
    if "flow" in payload and isinstance(payload.get("legacy"), dict) and "stages" in payload["legacy"]:
        legacy, table = payload["legacy"], payload["legacy"].keys() & OF_TABLE
        stages = legacy["stages"]
        same = isinstance(stages, dict) and stages and all(k == v for k, v in stages.items())
        said = {k: v for k, v in legacy.items() if table or k not in ("recordType", "workflow") or v != former(key)}
        return {**payload, "legacy": {**said, "stages": list(stages) if same else stages}}
    return payload


def whole(payload: dict, key: str) -> dict:
    """The sections of a definition with what its fields, its storage and its old names leave out."""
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
