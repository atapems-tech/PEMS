#!/usr/bin/env python3
"""Shortens the model beside a new migration (`<id>.Designer.cs`): only the columns EF reads there stay - those of a unique index without a filter (a column that may be
empty gives a filter), and the whole table of a column change or of rows the migration writes. Everything else is a copy of the snapshot that only costs compile time
(SCRUM-1490: 115 MB in 152 files). Run it once after `dotnet ef migrations add`; a short file stays as it is. Standard library only.

    python tools/migrations/shorten.py"""
from __future__ import annotations

import re
from collections import defaultdict
from pathlib import Path

FOLDER, LONG = Path(__file__).parents[2] / "PEMS.Migrations" / "Migrations", 20_000
TABLE = re.compile(r'            modelBuilder\.Entity\("[^"]+", b =>\n                \{\n.*?\n                \}\);\n', re.S)
WHOLE, ALL = {"InsertData", "UpdateData", "DeleteData", "AlterColumn"}, "*"


def calls(code: str):
    """(operation, its arguments) of each call of migrationBuilder."""
    for m in re.finditer(r"migrationBuilder\.(\w+)(?:<[^(]*>)?\(", code):
        at, depth = m.end(), 1
        while depth:
            text = re.compile(r'"(?:\\.|[^"\\])*"').match(code, at)
            depth += 0 if text else {"(": 1, ")": -1}.get(code[at], 0)
            at = text.end() if text else at + 1
        yield m[1], code[m.end():at - 1]


def read_there(code: str) -> dict[str, set[str]]:
    """Table to the columns the model is asked for."""
    found = defaultdict(set)
    for operation, given in calls(code):
        table = re.search(r'\btable: "([^"]+)"', given)
        if operation in WHOLE:
            found[table[1]].add(ALL)
        elif operation == "CreateIndex" and "unique: true" in given and "filter:" not in given:
            found[table[1]].update(re.findall(r'"([^"]+)"', re.search(r'columns?: ((?:new[^{]*\{[^}]*\})|"[^"]+")', given)[1]))
    return found


def shortened(model: str, tables: dict[str, set[str]]) -> str:
    """The designer file with these columns only."""
    def kept(block: str) -> str | None:
        columns = tables.get((re.search(r'b\.ToTable\("([^"]+)"', block) or ["", ""])[1])
        if not columns:
            return None
        head, body = block.split("{\n", 1)
        parts = [p.strip("\n") for p in body[:body.rindex("                });")].split("\n\n")]
        key = {n for p in parts if "b.HasKey" in p for n in re.findall(r'"([^"]+)"', p.split(";")[0])}

        def stays(part: str) -> bool:
            if field := re.match(r'\s*b\.Property<[^(]*>\("([^"]+)"\)', part):
                named = re.search(r'HasColumnName\("([^"]+)"\)', part) or field
                return ALL in columns or named[1] in columns or field[1] in key
            return bool(re.match(r"\s*b\.(HasKey|ToTable)", part)) or ALL in columns and "b.HasIndex" in part
        return head + "{\n" + "\n\n".join(filter(stays, parts)) + "\n                });\n"
    blocks = list(filter(None, map(kept, TABLE.findall(model))))
    version = re.search(r'\.HasAnnotation\("ProductVersion", "[^"]+"\)', model)[0]   # EF compares a changed column with the old one only when it stands there
    start, end = model.index("        /// <inheritdoc />"), model.rindex("    }\n}")
    method = ("        protected override void BuildTargetModel(ModelBuilder modelBuilder)\n        {\n            modelBuilder" + version + ";\n\n" + "\n".join(blocks) + "        }\n") if blocks else ""
    return model[:start] + method + model[end:]


def main() -> None:
    for path in FOLDER.glob("*.Designer.cs"):
        if path.stat().st_size > LONG:
            model = path.read_text("utf-8-sig").replace("\r\n", "\n")
            path.write_text(shortened(model, read_there(path.with_name(path.name.replace(".Designer", "")).read_text("utf-8-sig"))), "utf-8", newline="\n")
            print(path.name, path.stat().st_size, "bytes")


if __name__ == "__main__":
    main()
