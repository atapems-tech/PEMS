#!/usr/bin/env python3
"""What a change takes away from the users: a link, an action, a question before an action, a right, a filter, a field, a column or a count that stood in the
definitions before and stands in no changed definition now.

    python tools/definitions/taken_away.py                    # this branch against origin/main
    python tools/definitions/taken_away.py --base A --head B  # any two commits

Each line is either put back, or wanted and then said in the body of a commit, so that the tester and the owner know it:

    Taken away: tile totalCount, column old-code - the list shows the same number

A name may end with *, for example `column *`. A part that moved to another definition of the same change is not told. Standard library only."""
from __future__ import annotations

import argparse
import json
import re
import subprocess
import sys
from collections import Counter
from fnmatch import fnmatchcase
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SHIPPED = "PEMS.Persistence/Definitions/System/"
LISTS = {"columns": "column", "fields": "field", "filters": "filter", "measures": "count"}   # a list of named parts: what one of them is called
SAID = re.compile(r"^Taken away:(.+?)(?: - .*)?$", re.M | re.I)


def git(*args: str, given: str | None = None) -> bytes:
    return subprocess.run(["git", *args], cwd=ROOT, input=given and given.encode(), capture_output=True, check=True).stdout


def text_of(value) -> str:
    return str(value.get("en") or value.get("use") or "") if isinstance(value, dict) else str(value or "")


def parts(node, name: str = "") -> Counter:
    """The things a user can see, press or be asked in a definition, each by its kind and name; name is the nearest named part above."""
    found: Counter = Counter()
    if isinstance(node, list):
        for value in node:
            found += parts(value, name)
    if not isinstance(node, dict):
        return found
    name = next((node[k] for k in ("key", "id", "slug", "name") if isinstance(node.get(k), str)), name)
    for key, value in node.items():
        if key in ("url", "href") and isinstance(value, str) and value.startswith("/"):
            found[f"link {re.split('[?#]', value)[0]}"] += 1
        elif key in ("action", "actionKey") and isinstance(value, str):
            found[f"action {value}"] += 1
        elif key == "confirm" and value:
            found[f"question of {name}"] += 1
        elif key in ("permission", "byGrant"):
            found[f"right {value if key == 'permission' else key} of {name}"] += 1
        elif key in LISTS and isinstance(value, list):
            for one in value:
                called = next((one[k] for k in ("key", "name", "slug") if isinstance(one.get(k), str)), None) if isinstance(one, dict) else None
                if called:
                    found[f"{LISTS[key]} {called}"] += 1
        found += parts(value, key if isinstance(value, dict) else name)   # "sources": { "open-orders": { ... } }: named by its own key
    return found


def texts(names: list[str]) -> list[str]:
    """The texts of many files of git in one call; a file that is not there is empty."""
    out, at, found = git("cat-file", "--batch", given="\n".join(names) + "\n"), 0, []
    for _ in names:
        end = out.index(b"\n", at)
        head = out[at:end].split()
        size = 0 if head[-1] == b"missing" else int(head[-1])
        found.append(out[end + 1:end + 1 + size].decode("utf-8-sig"))
        at = end + 1 + (size + 1 if head[-1] != b"missing" else 0)
    return found


def taken(before: list[str], after: list[str]) -> dict[str, list[str]]:
    """The parts of the definitions before that none of them has after; by the key of the definition."""
    now: set[str] = set().union(*(parts(json.loads(t)) for t in after if t))
    gone: dict[str, list[str]] = {}
    for text in filter(None, before):
        definition = json.loads(text)
        if lost := sorted(parts(definition).keys() - now):
            gone[text_of(definition.get("key"))] = lost
    return gone


def said(messages: str) -> list[str]:
    return [name.strip() for line in SAID.findall(messages) for name in line.split(",") if name.strip()]


def main() -> int:
    ask = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ask.add_argument("--base", default="origin/main")
    ask.add_argument("--head", default="HEAD")
    given = ask.parse_args()
    start = git("merge-base", given.base, given.head).decode().strip()
    changed = git("diff", "--name-only", "--no-renames", start, given.head, "--", SHIPPED).decode().split()
    if not changed:
        print("no definition changed")
        return 0
    old = texts([f"{start}:{p}" for p in changed])
    new = texts([f"{given.head}:{p}" for p in changed])
    wanted = said(git("log", "--format=%B", f"{start}..{given.head}").decode("utf-8", "replace"))
    open_ = {key: left for key, names in taken(old, new).items() if (left := [n for n in names if not any(fnmatchcase(n, w) for w in wanted)])}
    for key, names in open_.items():
        print(f"{key}: {', '.join(names)}")
    print(f"{sum(map(len, open_.values()))} parts taken away and not said. Put them back, or say in a commit body: Taken away: <part>, <part> - <why>"
          if open_ else f"nothing is taken away unsaid, in {len(changed)} definitions")
    return 1 if open_ else 0


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    sys.exit(main())
