"""Which areas of the code are read and closed, and what changed in them since: only that is read again.

    python tools/definitions/areas.py                          # every area: closed at, files and lines open now
    python tools/definitions/areas.py engines                  # the open files of one area, and the command that shows their changes
    python tools/definitions/areas.py --close engines          # its open lines were read and are right: closed at the present commit

The areas and their commits stand in docs/audits/areas.json. A definition belongs to the area `definitions/<module>`. Standard library only.
"""
from __future__ import annotations

import json
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
STORE = ROOT / "docs" / "audits" / "areas.json"
SHIPPED = "PEMS.Persistence/Definitions/System/"


def git(*args: str) -> str:
    return subprocess.run(["git", *args], cwd=ROOT, capture_output=True, encoding="utf-8", check=True).stdout.strip()


def area_of(path: str, folders: dict[str, str]) -> str | None:
    """The area of a file: the module of a definition, else the longest folder that holds it."""
    if path.startswith(SHIPPED):
        return "definitions/" + Path(path).name.split(".")[0]
    fits = [folder for folder in folders if path.startswith(folder)]
    return folders[max(fits, key=len)] if fits else None


def open_files(store: dict) -> dict[str, list[tuple[str, int]]]:
    """Per area the files that changed since it was closed, with the number of changed lines."""
    found: dict[str, list[tuple[str, int]]] = {area: [] for area in store["closed"]}
    for commit in set(store["closed"].values()):
        for row in git("diff", "--numstat", "--no-renames", commit, "HEAD").splitlines():
            added, removed, path = row.split("\t")
            area = area_of(path, store["folders"])
            if added != "-" and store["closed"].get(area) == commit:
                found[area].append((path, int(added) + int(removed)))
    return found


def main(asked: list[str]) -> int:
    store = json.loads(STORE.read_text(encoding="utf-8"))
    names = [a for a in asked if a != "--close"]
    unknown = [a for a in names if a not in store["closed"]]
    if unknown:
        print("no such area: " + ", ".join(unknown) + "\nareas: " + ", ".join(store["closed"]))
        return 1
    if "--close" in asked:
        store["closed"].update({name: git("rev-parse", "HEAD") for name in names})
        STORE.write_text(json.dumps(store, indent=2) + "\n", encoding="utf-8", newline="\n")
        return 0
    found = open_files(store)
    for area in names:
        for path, lines in sorted(found[area], key=lambda f: -f[1]):
            print(f"{lines:6} {path}")
            print(f"       git diff {store['closed'][area][:10]} -- {path}")
    if not names:
        for area, files in sorted(found.items(), key=lambda a: -sum(n for _, n in a[1])):
            state = f"open: {sum(n for _, n in files)} lines in {len(files)} files" if files else "closed"
            print(f"{area:32} {store['closed'][area][:10]}  {state}")
        print(f"{sum(not f for f in found.values())} of {len(found)} areas closed, {sum(n for f in found.values() for _, n in f)} lines open")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
