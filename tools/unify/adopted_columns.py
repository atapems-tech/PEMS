"""The columns of an adopted table as its model writes them: short in the file, whole for the engine. Standard library only."""
from __future__ import annotations

import re

from section_words import whole_field

SAME = "same"


def column_of(field: dict | None, slug: str) -> str:
    """The column of an adopted table that has the name of its field: OrderDate of order-date, and SupplierId of the lookup supplier."""
    name = old_name(field, slug)
    return name[:1].upper() + name[1:]


def old_name(field: dict | None, slug: str) -> str:
    """The name of a field of a record type: orderDate of order-date, and supplierId of the lookup supplier."""
    return re.sub("-(.)", lambda c: c[1].upper(), slug) + ("Id" if (field or {}).get("type") == "lookup" else "")


def old_names(payload: dict, columns: dict) -> dict:
    """The old names of the fields that `legacy.columns` of a converted model does not name; not those of the fields its `choices` fill."""
    legacy = payload["model"]["legacy"]
    known = {*columns.values(), *(c.get("field") for c in legacy.get("choices") or [])}
    names = {f["slug"]: old_name(f, f["slug"]) for f in payload.get("fields") or [] if f.get("slug")}
    return {old: slug for slug, old in names.items() if old != slug and slug not in known}


def whole_legacy(payload: dict) -> dict:
    """The sections of a converted model with the old names it leaves out."""
    head = payload.get("model")
    legacy = head.get("legacy") if isinstance(head, dict) else None
    if not isinstance(legacy, dict) or "recordType" not in legacy:
        return payload
    said = legacy.get("columns") or {}
    columns = {**old_names(payload, said), **said}
    rest = {k: v for k, v in legacy.items() if k != "columns"}
    return {**payload, "model": {**head, "legacy": {**rest, **({"columns": columns} if columns else {})}}}


def short_legacy(payload: dict) -> dict:
    """The sections of a converted model that name only the old names nobody would guess."""
    head = payload.get("model")
    if not isinstance(head, dict) or not isinstance(head.get("legacy"), dict):
        return payload
    rest = {k: v for k, v in head["legacy"].items() if k != "columns"}
    guessed = old_names({**payload, "model": {"legacy": rest}}, {})
    columns = {old: slug for old, slug in (head["legacy"].get("columns") or {}).items() if guessed.get(old) != slug}
    return {**payload, "model": {**head, "legacy": {**rest, **({"columns": columns} if columns else {})}}}


def whole(payload: dict) -> dict:
    """The sections of a model with what its fields, its storage and its old names leave out."""
    payload = whole_legacy(payload)
    return whole_storage({**payload, "fields": [whole_field(f) for f in payload["fields"]]} if isinstance(payload.get("fields"), list) else payload)


def whole_storage(payload: dict) -> dict:
    """The sections of a model with every column its adoption names: `same` lists the fields whose column has their own name."""
    adopt = (payload.get("storage") or {}).get("adopt")
    if not isinstance(adopt, dict) or SAME not in adopt:
        return payload
    fields = {f.get("slug"): f for f in payload.get("fields") or []}
    columns = {**{slug: column_of(fields.get(slug), slug) for slug in adopt[SAME]}, **(adopt.get("columns") or {})}
    return {**payload, "storage": {**payload["storage"], "adopt": {**{k: v for k, v in adopt.items() if k != SAME}, "columns": columns}}}
