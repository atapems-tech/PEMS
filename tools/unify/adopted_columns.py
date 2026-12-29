"""The columns of an adopted table as its model writes them: short in the file, whole for the engine. Standard library only."""
from __future__ import annotations

import re
import sys

from section_words import as_state, whole_field

OWN = "own"
STEPS = ("statuses", "transitions")
USUAL = {"created-at": "CreatedDate", "created-by": "CreatedBy", "is-active": "IsActive", "updated-at": "ModifiedDate", "updated-by": "ModifiedBy"}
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
    if "flow" in payload:
        payload = {k: [as_state(line) for line in v] if k in STEPS and isinstance(v, list) else v for k, v in payload.items()}
    return whole_storage({**payload, "fields": [whole_field(f) for f in payload["fields"]]} if isinstance(payload.get("fields"), list) else payload)


def whole_system(system):
    """The system columns written out: a list names the fields the table keeps under their usual column, and has none of the others."""
    return {slug: column if slug in system else None for slug, column in USUAL.items()} if isinstance(system, list) else system


def short_system(system):
    """The system columns as a list, where each of the five is the usual one or none."""
    usual = isinstance(system, dict) and system.keys() == USUAL.keys() and all(v in (None, USUAL[k]) for k, v in system.items())
    return [slug for slug in USUAL if system[slug]] if usual else system


def whole_storage(payload: dict) -> dict:
    """The sections of a model with the column of every field: the one `columns` names, else the one with the name of the field. A field of `own` has a column
    of its own, and so has a field whose type changed."""
    storage = payload.get("storage") or {}
    adopt = storage.get("adopt")
    if not isinstance(adopt, dict):
        return payload
    fields = {f["slug"]: f for f in payload.get("fields") or [] if f.get("slug")}
    left = {*(adopt.get(OWN) or []), *(storage.get("changed") or {})}
    columns = {**{slug: column_of(field, slug) for slug, field in fields.items() if slug not in left}, **(adopt.get("columns") or {})}
    return {**payload, "storage": {**storage, "adopt": {**adopt, **({"system": whole_system(adopt["system"])} if "system" in adopt else {}), "columns": columns}}}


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
    said = {"columns": others, OWN: own, **({"system": short_system(written["system"])} if "system" in written else {})}
    kept = {k: said.pop(k, v) for k, v in written.items()}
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
