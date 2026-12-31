"""What stands in a file, without reading it: its classes and members, or the parts of a definition, each with its line.

    python tools/definitions/outline.py RecordLookups                  # every file of a class: its members and what they say about themselves
    python tools/definitions/outline.py correspondence.letter          # a definition: its sections and the names in them
    python tools/definitions/outline.py PEMS.Web/Definitions/GridRows.cs supply.contract     # several at once, a path works too

Read then only the lines you need. Which file: where.py. Read from the code when it is asked, so it is never old. Standard library only.
"""
from __future__ import annotations

import re
import sys
from pathlib import Path

from where import KINDS, ROOT, SAID, files, git

MEMBER = re.compile(r"^ {0,8}(?:\[[^\]]+\] *)*(?:public|internal|private|protected|static|sealed|abstract|partial|async|override|record|class|interface|enum|export|function|def|const)\b[^;={]*\(?")
STEP = re.compile(r"^\s*(?:def |class |(?:export )?(?:async )?function )")
PART = re.compile(r'^( {4}| {6})"([^"]+)": ?(.*)')
WIDE = 170


def said(lines: list[str], at: int) -> str:
    """The summary written right above a member."""
    top = at
    while top and lines[top - 1].lstrip().startswith(("///", "[")):
        top -= 1
    found = SAID[0].search("\n".join(lines[top:at]))
    return " - " + " ".join(re.sub(r"///|<[^>]+>", " ", found[1]).split()) if found else ""


def of_code(text: str) -> list[str]:
    lines = text.splitlines()
    rows = []
    for at, line in enumerate(lines):
        fits = MEMBER.match(line) if "(" in line or re.search(r"\b(class|record|struct|interface|enum)\b", line) else None
        if fits or STEP.match(line):
            head = re.split(r" => | \{|;$|:$", line.rstrip())[0]
            rows.append(f"{at + 1:5} {head}{said(lines, at)}"[:WIDE])
    return rows


def of_definition(text: str) -> list[str]:
    """The sections of a definition; what is named in a section stands behind it with its line."""
    rows: list[str] = []
    for at, line in enumerate(text.splitlines(), 1):
        part = PART.match(line)
        if part and len(part[1]) == 4:
            rows.append(f"{at:5} {part[2]}" + ("" if part[3] in ("{", "[") else f": {part[3]}"[:WIDE]))
        elif part and rows:
            rows[-1] += f"  {part[2]}@{at}"
    return rows


def found(asked: str) -> list[str]:
    """The files somebody means: a path, a class with all its parts, or the key of a definition."""
    if (ROOT / asked).is_file():
        return [asked]
    shipped = git("ls-files", "--", f"PEMS.Persistence/Definitions/System/*/core/{asked}.json")
    return shipped or [f for f in files() if Path(f).stem.split(".")[0] == asked.split(".")[0] and Path(f).stem.startswith(asked)]


def main(asked: list[str]) -> int:
    if not asked:
        print(__doc__)
        return 1
    missing = 0
    for name in asked:
        paths = found(name)
        missing += not paths
        if not paths:
            print(f"{name}: no such file; ask where.py")
        for path in paths:
            text = (ROOT / path).read_text(encoding="utf-8-sig")
            rows = of_code(text) if Path(path).suffix in KINDS else of_definition(text)
            print(f"{path}  ({len(text.splitlines())} lines)")
            print("\n".join(rows))
    return 1 if missing else 0


if __name__ == "__main__":
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    sys.exit(main(sys.argv[1:]))
