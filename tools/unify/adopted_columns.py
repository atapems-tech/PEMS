"""The columns of an adopted table as its model writes them: short in the file, whole for the engine. Standard library only."""
from __future__ import annotations

import re
import sys

from section_words import whole_field

OWN, SAME = "own", "same"   # SAME: only until every file and every stored model is written the short way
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
    """The sections of a model with the column of every field: the one `columns` names, else the one with the name of the field. A field of `own` has a column
    of its own, and so has a field whose type changed."""
    storage = payload.get("storage") or {}
    adopt = storage.get("adopt")
    if not isinstance(adopt, dict):
        return payload
    fields = {f["slug"]: f for f in payload.get("fields") or [] if f.get("slug")}
    left = {*(adopt.get(OWN) or []), *(storage.get("changed") or {})}
    named = adopt.get(SAME) or [slug for slug in fields if slug not in left]
    columns = {**{slug: column_of(fields.get(slug), slug) for slug in named}, **(adopt.get("columns") or {})}
    return {**payload, "storage": {**storage, "adopt": {**{k: v for k, v in adopt.items() if k != SAME}, "columns": columns}}}


def short_storage(payload: dict) -> dict:
    """The sections of a model whose adoption names only the columns nobody would guess, and the fields with a column of their own."""
    storage = whole_storage(payload).get("storage") or {}
    adopt = storage.get("adopt")
    if not isinstance(adopt, dict):
        return payload
    fields = {f["slug"]: f for f in payload.get("fields") or [] if f.get("slug")}
    written = payload["storage"]["adopt"]
    others = {slug: column for slug, column in adopt["columns"].items() if slug not in fields or column != column_of(fields[slug], slug)}
    own = [slug for slug in fields if slug not in adopt["columns"] and slug not in (storage.get("changed") or {})]
    said = {"columns": others, OWN: own}
    kept = {k: said.pop(k, v) for k, v in written.items() if k != SAME}
    return {**payload, "storage": {**storage, "adopt": {k: v for k, v in {**kept, **said}.items() if v or k not in ("columns", OWN)}}}


def main(args: list[str]) -> int:
    """`python tools/unify/adopted_columns.py [--write]`: the adopted models that name more columns than they need."""
    import convert as cv
    import readable as rd
    found = 0
    for path, doc in rd.files().items():
        if doc["kind"] != "model" or (payload := short_storage(doc["payload"])) == doc["payload"]:
            continue
        found += 1
        if whole_storage(payload)["storage"]["adopt"]["columns"] != whole_storage(doc["payload"])["storage"]["adopt"]["columns"]:
            raise SystemExit(f"{path}: the columns would change")
        if "--write" in args:
            at = cv.ROOT / cv.DEFS / path
            at.write_text(rd.as_before(at.read_text(encoding="utf-8-sig"), {**doc, "payload": payload}), encoding="utf-8", newline="\n")
    print(f"{found} models {'written' if '--write' in args else 'name columns their fields give'}")
    return 1 if found and "--write" not in args else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
