#!/usr/bin/env python3
"""Starting rows as a table, the same rule as PEMS.Application/Definitions/SeedRows.cs.

    python tools/unify/seed_rows.py --write [module ...]    # writes the starting rows as tables (of every module when none is named)
    python tools/unify/seed_rows.py --check [module ...]    # answers 1 when rows could be shorter

`{ "columns": ["key", "name", "links.classes"], "rows": [["PUMP", "Pump", ["ROTATING"]]] }`: `columns` names the values once, a row is the list of its values and
null gives no value. Without the column `key` the key of a row is what tells it from the others (`table.matchBy`, `keyField`, the first of `addMissing`).
Standard library only.
"""
from __future__ import annotations

import sys

COLUMNS, ROWS, KEY, VALUES, PARTS = "columns", "rows", "key", "values", ("links", "fill")
FEW = 3   # fewer rows are no shorter as a table


def key_names(entry: dict) -> list[str]:
    several = (entry.get("table") or {}).get("matchBy")
    if isinstance(several, list):
        return several
    return [entry["keyField"]] if isinstance(entry.get("keyField"), str) else (entry.get("addMissing") or [])[:1]


def text(value) -> str:
    return "" if value is None else str(value).lower() if isinstance(value, bool) else str(value)


def whole_list(entry: dict) -> dict:
    """The list with every row an object; a row of another length stays as it is, the check of the rows refuses it."""
    columns = entry.get(COLUMNS)
    if not isinstance(columns, list):
        return entry
    keys = key_names(entry)
    return {k: [whole_row(columns, r, keys) if isinstance(r, list) and len(r) == len(columns) else r for r in v] if k == ROWS else v
        for k, v in entry.items() if k != COLUMNS}


def whole_row(columns: list[str], given: list, keys: list[str]) -> dict:
    row, values = {KEY: None}, {}
    for name, value in zip(columns, given):
        part, _, of = name.partition(".")
        if value is None:
            continue
        if name == KEY:
            row[KEY] = value
        elif part in PARTS and of:
            row.setdefault(part, {})[of] = value
        else:
            values[name] = value
    row[KEY] = row[KEY] if row[KEY] is not None else ".".join(text(values.get(k)) for k in keys)
    return {**row, VALUES: values}


def short_list(entry: dict) -> dict:
    """The list as a table; the list itself when its rows are few or say something a table cannot."""
    rows = entry.get(ROWS)
    if not isinstance(rows, list) or COLUMNS in entry or len(rows) < FEW or not all(isinstance(r, dict) for r in rows):
        return entry
    names = list(dict.fromkeys([*(n for r in rows for n in r.get(VALUES, {})), *(f"{p}.{n}" for p in PARTS for r in rows for n in r.get(p, {}))]))
    for columns in (names, [KEY, *names]):
        table = {k: v for k, v in entry.items() if k != ROWS} | {COLUMNS: columns, ROWS: [[cell(r, n) for n in columns] for r in rows]}
        if whole_list(table).get(ROWS) == rows:
            return table
    return entry


def cell(row: dict, name: str):
    part, _, of = name.partition(".")
    return row.get(KEY) if name == KEY else row.get(part, {}).get(of) if part in PARTS and of else row.get(VALUES, {}).get(name)


def changed(doc: dict, change) -> dict:
    seed = doc["payload"].get("seed")
    if not isinstance(seed, dict):
        return doc

    def held(entry):
        return {**entry, "lists": [change(e) for e in entry["lists"]]} if isinstance(entry.get("lists"), list) else change(entry)
    new = {k: {**e, "payload": held(e["payload"])} if isinstance(e.get("payload"), dict) else held(e) for k, e in seed.items()}
    return doc if new == seed else {**doc, "payload": {**doc["payload"], "seed": new}}


def whole(doc: dict) -> dict:
    """The container with every starting row written out."""
    return changed(doc, whole_list)


def short(doc: dict) -> dict:
    """The container with its starting rows as tables."""
    return changed(doc, short_list)


if __name__ == "__main__":
    import shorten
    sys.exit(shorten.shape_files(short, "starting rows", __doc__))
