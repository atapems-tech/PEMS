#!/usr/bin/env python3
"""The migrations of a change: none that is in main or was released is changed, renamed or taken away (a correction is a new one), and a new one that
loses or rewrites data says why:

    // data-loss-approved: SCRUM-n why, and where the data went          (tables)
    "dataLossApproved": "SCRUM-n why, and where the data went"           (definitions)

    python tools/definitions/migrations.py                     # against origin/main and the tag of the last release
    python tools/definitions/migrations.py --base origin/main

Since 2027.1 a migration only adds, because the version before opens the database again on the way back (plan/adr/0018): a new column may be empty or has a
default of the database. What was given up is taken away at the earliest one version later. One that cannot wait says it, and that version has no way back
without a loss:

    // no-way-back: SCRUM-n why                                         "noWayBack": "SCRUM-n why"

A migration changes the form of the data of users and brings no records: rows are added to the tables of the product only (shipped-content.json).

Two kinds: the tables (PEMS.Migrations/Migrations/*.cs) and the definitions (PEMS.Persistence/Definitions/Migrations/*.json). Guideline 01 section 3 and 05,
"Seeds and migrations". Exit 1 when something has to be repaired. score.py --ready runs it. Standard library only."""
from __future__ import annotations

import argparse
import json
import re
import sys

from module_versions import ROOT, SHIPPED, git, last_release

sys.path.insert(0, str(ROOT / "tools/release"))
from shipped_content import CONTENT, brought, tables_of  # noqa: E402

TABLES, DEFINITIONS = "PEMS.Migrations/Migrations/", "PEMS.Persistence/Definitions/Migrations/"
MIGRATION = re.compile(rf"({re.escape(TABLES)}\d{{14}}_\w+(?<!\.Designer)\.cs|{re.escape(DEFINITIONS)}\d{{14}}_[\w-]+\.json)")


def not_kept(status: str, since: str) -> list[str]:
    """What `git diff --name-status` says of migrations that are there at `since`."""
    lines = [line.split("\t", 1) for line in status.splitlines() if "\t" in line]
    return [f"{path} is in {since} and was {'taken away' if how == 'D' else 'changed'}: put it back and write a new migration."
            for how, path in lines if how in ("M", "D") and MIGRATION.fullmatch(path)]


LOSES = {
    "drops a table or a column": re.compile(r"\bDrop(?:Table|Column)\(|\bDROP\s+(?:TABLE|COLUMN)\b(?!\s+(?:IF\s+EXISTS\s+)?#)", re.I),
    "deletes rows": re.compile(r"\bDeleteData\(|\bTRUNCATE\s+TABLE\s+(?!#)|(?<!ON )\bDELETE\s+(?:FROM\s+|TOP\b|\[|\w+\s+FROM\b)(?!#)", re.I),
}
APPROVED = re.compile(r"SCRUM-\d+\s+\S.{8,}")
CALL = re.compile(r"\b(AddColumn|AlterColumn)<[^>]+>\((.*?)\);", re.S)
UPDATE = re.compile(r"\bUPDATE\s+(?!STATISTICS\b)[\w\[\].#@]+\s+SET\b(.*?)(?=;|\"\)|\bUPDATE\b|\bINSERT\b|\Z)", re.S | re.I)


def _given(call: str, name: str) -> str | None:
    hit = re.search(rf"\b{name}:\s*([^,)]+)", call)
    return hit.group(1).strip() if hit else None


def _narrows(call: str) -> bool:
    size, old, now, before = (_given(call, n) for n in ("maxLength", "oldMaxLength", "type", "oldType"))
    return (_given(call, "nullable") == "false" and _given(call, "oldNullable") == "true" or now != before and not (size and old and int(size) > int(old))
            or bool(size and old and int(size) < int(old)))


def table_loss(code: str) -> list[str]:
    """What a migration of the tables does to rows that are there; the way back (Down) does not count."""
    up = re.sub(r"^\s*//.*$", "", code.split("void Down(")[0], flags=re.M)
    found = [what for what, shape in LOSES.items() if shape.search(up)]
    calls = [(kind, re.sub(r'"[^"]*"', lambda m: m.group(0).replace(",", ";").replace(")", "]"), body)) for kind, body in CALL.findall(up)]
    if any(kind == "AlterColumn" and _narrows(body) for kind, body in calls):
        found.append("makes a column narrower, of another type or required")
    if any(kind == "AddColumn" and _given(body, "nullable") == "false" and "defaultValue" not in body and "computedColumnSql" not in body for kind, body in calls):
        found.append("adds a required column without a default")
    if any(not re.search(r"\bWHERE\b", body, re.I) for body in UPDATE.findall(up)):
        found.append("updates rows without WHERE")
    return found


RENAMES = re.compile(r"\bRename(?:Table|Column)\(|\bsp_rename\b", re.I)


def closes_way_back(path: str, text: str) -> list[str]:
    """What of a new migration the version before could not work with: it reads and writes every column it knows."""
    if path.startswith(DEFINITIONS):
        root = json.loads(text)
        what, said, how = definition_loss(root), str(root.get("noWayBack", "")), '"noWayBack": "SCRUM-n why"'
    else:
        up = re.sub(r"^\s*//.*$", "", text.split("void Down(")[0], flags=re.M)
        what = [w for w in table_loss(text) if w not in ("deletes rows", "updates rows without WHERE")] + (["renames a table or a column"] if RENAMES.search(up) else [])
        said, how = " ".join(re.findall(r"//\s*no-way-back:\s*(.+)", text)), "// no-way-back: SCRUM-n why"
    return [] if not what or APPROVED.match(said) else [
        f"{path} {', '.join(what)}: the version before could not open the database again. Only add now and take away one version later, or say {how}"]


def definition_loss(root: dict) -> list[str]:
    """What a migration of the definitions does to a model that has rows: the model or a field of it goes, or a field is stored in another way."""
    found = []
    for change in root.get("changes", []):
        at = str(change.get("at", "")).strip("/").split("/")
        of_field = at[:2] == ["payload", "fields"] and (len(at) < 4 or at[3] in ("type", "maxLength", "column", "storage", "required"))
        if change.get("kind") == "model" and ("remove" in change and (at == [""] or of_field or at == ["payload"]) or "change" in change and (of_field or at == ["payload"])):
            found.append(f"changes how {change.get('key')}/{'/'.join(at[2:])} is stored".replace("/ ", " "))
    return found


OWN = {*CONTENT["tables"], *CONTENT["definitionTables"]}
INSERT = re.compile(r"\bInsertData\(\s*(?:table:\s*)?\"(\w+)\"(?:,\s*schema:\s*\"([\w-]+)\")?|"
                    r"\bINSERT\s+(?:INTO\s+)?((?:\[?[\w-]+\]?\.)?\[?[\w-]+\]?)\s*(\([^()]*\))?\s*(VALUES\b|SELECT\b.*?(?=;|\"\)|\bINSERT\b|\Z))", re.S | re.I)


def entities() -> dict[str, str]:
    """The entity of each table of the platform, from the model of the last migration."""
    text = (ROOT / TABLES / "PEMSDbContextModelSnapshot.cs").read_text(encoding="utf-8-sig")
    return {table: name.rsplit(".", 1)[-1] for name, body in re.findall(r'\.Entity\("([^"]+)", b =>(.*?)\n {16}\}\);', text, re.S)
            for table in re.findall(r'\.ToTable\("(\w+)"', body)}


def rows_of_users(path: str, text: str, platform: dict[str, str]) -> list[str]:
    """The tables of users a migration writes records into. Rows that come from rows (INSERT with SELECT FROM) only move."""
    if path.startswith(DEFINITIONS):
        modules = {doc["key"]: doc["payload"] for doc in map(lambda p: json.loads(p.read_text(encoding="utf-8-sig")), (ROOT / SHIPPED / "module/core").glob("*.json"))}
        found = {table or "a list without a table" for change in json.loads(text).get("changes", []) for rows in brought(change, modules)
                 for table in tables_of(rows, modules) if rows.get("sample") or table not in CONTENT["tables"]}
    else:
        up = re.sub(r"^\s*//.*$", "", text.split("void Down(")[0], flags=re.M)
        found = set()
        for table, schema, full, _, source in INSERT.findall(up):
            name = re.sub(r"[\[\]]|^dbo\.", "", full) if full else f"{schema}.{table}" if schema else table
            if name not in OWN and platform.get(name) not in OWN and not name.startswith("#") and not re.search(r"\bFROM\b", source, re.I):
                found.add(name)
    return [f"{path} brings records for {table}, a table of the users: a migration changes the form of their data and adds none." for table in sorted(found)]


def not_approved(path: str, text: str) -> list[str]:
    if path.startswith(DEFINITIONS):
        root = json.loads(text)
        loss, said, how = definition_loss(root), str(root.get("dataLossApproved", "")), '"dataLossApproved": "SCRUM-n why, and where the data went"'
    else:
        said = " ".join(re.findall(r"//\s*data-loss-approved:\s*(.+)", text))
        loss, how = table_loss(text), "// data-loss-approved: SCRUM-n why, and where the data went"
    return [] if not loss or APPROVED.match(said) else [f"{path} {', '.join(loss)}: say it with {how}"]


def problems(base: str) -> list[str]:
    found = {}
    new = git("diff", "--name-only", "--diff-filter=A", "--no-renames", git("merge-base", base, "HEAD").decode().strip(), "--", TABLES, DEFINITIONS).decode("utf-8")
    platform = entities()
    for path in filter(MIGRATION.fullmatch, new.splitlines()):
        text = (ROOT / path).read_text(encoding="utf-8-sig")
        found.update({line: line for line in not_approved(path, text) + closes_way_back(path, text) + rows_of_users(path, text, platform)})
    for since in filter(None, (base, last_release())):
        from_here = git("merge-base", since, "HEAD").decode().strip()
        status = git("diff", "--name-status", "--no-renames", from_here, "--", TABLES, DEFINITIONS).decode("utf-8")
        found.update({line.split(" is in ")[0]: line for line in not_kept(status, since)})
    return list(found.values())


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--base", default="origin/main")
    found = problems(parser.parse_args(argv).base)
    print("\n".join(found) or "every migration is as it was; a new one only adds, or says why not")
    return int(bool(found))


if __name__ == "__main__":
    sys.exit(main())
