#!/usr/bin/env python3
"""What a version may bring: files of the program, definitions, and rows of the basics. The one list of it is PEMS.Licensing/Formats/shipped-content.json; the
program and the vendor tool read the same one (ShippedContent.cs). Every other table holds data of the users.

    python tools/release/shipped_content.py                     # the definitions of the source
    python tools/release/shipped_content.py <program folder>    # a built version

Exit 1 when something has to be taken out. score.py --ready and release_list.py run it. Standard library only."""
from __future__ import annotations

import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
CONTENT = json.loads((ROOT / "PEMS.Licensing/Formats/shipped-content.json").read_text(encoding="utf-8"))
ALLOWED, LEFT_OUT = re.compile("|".join(CONTENT["files"])), re.compile("|".join(CONTENT["leftOut"]))
TABLES = {*CONTENT["tables"]}


def lists(node):
    """Every list with rows below a node; its rows stand in it or in a file of the program."""
    if isinstance(node, dict) and (isinstance(node.get("rows"), list) or isinstance(node.get("file"), dict)):
        yield node
    elif isinstance(node, (dict, list)):
        for inner in node.values() if isinstance(node, dict) else node:
            yield from lists(inner)


def tables_of(rows: dict, modules: dict[str, dict]) -> set[str | None]:
    """The tables a list fills: its own, those it makes sure of and those of its links; None when it names none."""
    def target(held: dict) -> str | None:
        return held.get("model") or (held.get("table") or {}).get("entity")
    own = target(rows)
    if not own and (name := rows.get("use")):
        module, piece = name.split(".", 1) if "." in name else ("help", name)
        own = target(modules.get(module, {}).get("shared", {}).get(piece) or {})
    return {own, *(e.get("model") for e in rows.get("ensure") or []),
            *(link["through"] for link in ((rows.get("table") or {}).get("links") or {}).values() if link.get("through"))}


def around(at: list[str], module: dict) -> dict:
    """The list a change inside it belongs to."""
    held = (module.get("seed") or {}).get(at[3] if len(at) > 3 else "", {}).get("payload") or {}
    return next((one for one in held["lists"] if len(at) > 6 and one.get("key") == at[6]), {}) if "lists" in held else held


def brought(change: dict, modules: dict[str, dict]):
    """The lists with rows that one change of a migration file writes."""
    at, value = change.get("at") or "", change.get("add", change.get("change"))
    if "remove" in change or at and not at.startswith("/payload/seed"):
        return []
    if not at:
        return list(lists(((value or {}).get("payload") or {}).get("seed")))
    return list(lists(value)) or [around(at.split("/"), modules.get(change.get("key"), {}))]


def foreign(definitions: dict[str, dict]) -> list[str]:
    """Each table of the users a list would fill, with its file; `definitions` are the module and migration files by their names."""
    modules = {doc["key"]: doc["payload"] for doc in definitions.values() if doc.get("kind") == "module"}
    found = []
    for name, doc in definitions.items():
        held = lists(doc["payload"].get("seed")) if doc.get("kind") == "module" else (one for c in doc.get("changes", []) for one in brought(c, modules))
        for rows in held:
            found += [f"{table or 'a list without a table'} ({name})" for table in sorted(tables_of(rows, modules), key=str) if rows.get("sample") or table not in TABLES]
    return list(dict.fromkeys(found))


def read(folder: Path, modules: str, migrations: str) -> dict[str, dict]:
    return {path.relative_to(folder).as_posix(): json.loads(path.read_text(encoding="utf-8-sig")) for place in (modules, migrations)
            for path in sorted((folder / place).glob("*.json"))}


def problems(folder: Path | None = None) -> list[str]:
    docs = read(folder, "definitions-system/module/core", "definitions-migrations") if folder \
        else read(ROOT / "PEMS.Persistence/Definitions", "System/module/core", "Migrations")
    return [f"{one}: a version brings no data of the users. Records of a demo go to PEMS.Persistence/Definitions/Samples; the table of a new value list "
            "of the product is named in PEMS.Licensing/Formats/shipped-content.json." for one in foreign(docs)]


def main(argv: list[str]) -> int:
    found = problems(Path(argv[0]) if argv else None)
    print("\n".join(found) or "the definitions bring rows of the basics only")
    return int(bool(found))


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    sys.exit(main(sys.argv[1:]))
