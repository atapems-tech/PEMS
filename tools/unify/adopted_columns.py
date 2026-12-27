"""The columns of an adopted table as its model writes them: short in the file, whole for the engine. Standard library only."""
from __future__ import annotations

from section_words import whole_field

SAME = "same"


def column_of(field: dict | None, slug: str) -> str:
    """The column of an adopted table that has the name of its field: OrderDate of order-date, and SupplierId of the lookup supplier."""
    return "".join(w[:1].upper() + w[1:] for w in slug.split("-")) + ("Id" if (field or {}).get("type") == "lookup" else "")


def whole(payload: dict) -> dict:
    """The sections of a model with what its fields and its storage leave out."""
    return whole_storage({**payload, "fields": [whole_field(f) for f in payload["fields"]]} if isinstance(payload.get("fields"), list) else payload)


def whole_storage(payload: dict) -> dict:
    """The sections of a model with every column its adoption names: `same` lists the fields whose column has their own name."""
    adopt = (payload.get("storage") or {}).get("adopt")
    if not isinstance(adopt, dict) or SAME not in adopt:
        return payload
    fields = {f.get("slug"): f for f in payload.get("fields") or []}
    columns = {**{slug: column_of(fields.get(slug), slug) for slug in adopt[SAME]}, **(adopt.get("columns") or {})}
    return {**payload, "storage": {**payload["storage"], "adopt": {**{k: v for k, v in adopt.items() if k != SAME}, "columns": columns}}}
