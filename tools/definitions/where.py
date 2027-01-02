#!/usr/bin/env python3
"""Where a thing is in the code: files found by the words of their name and of the line each file says about itself.

    python tools/definitions/where.py calendar             # every engine, component, script and tool that names it
    python tools/definitions/where.py row access           # all words must fit; the best files first
    python tools/definitions/where.py RecordLookups        # a class: its files, who uses it, its tests, its last changes
    python tools/definitions/where.py record.save          # the key of an action, source or effect: the file that runs it

Read from the code at the moment it is asked, so it is never old. For a class it adds what the graph of graphify knows (tools/graphify/update.py),
only from files that did not change since the graph was made. The ways a request takes: docs/how-to/find-your-way.md. Standard library only.
"""
from __future__ import annotations

import json
import re
import subprocess
import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
FOLDERS = ["PEMS.Web", "PEMS.Application", "PEMS.Persistence", "PEMS.UI", "PEMS.UI.Abstractions", "PEMS.Domain", "PEMS.Shared", "PEMS.Licensing", "PEMS.Updater", "PEMS.Tests", "PEMS.UI.Tests", "tools"]
KINDS = {".cs", ".razor", ".js", ".py"}
SKIP = re.compile(r"/(Migrations|wwwroot/lib|vendor|js-tests)/|\.min\.js$|\.(Designer|g)\.cs$")
SAID = [re.compile(p, re.S) for p in (r"<summary>(.*?)</summary>", r"@\*(.*?)\*@", r"/\*+(.*?)\*/", r'"""(.*?)"""', r"\A\s*((?://[^\n]*\n)+)")]
MOST, HEAD = 15, 6000


def git(*args: str) -> list[str]:
    done = subprocess.run(["git", *args], cwd=ROOT, capture_output=True, encoding="utf-8", errors="replace")
    return done.stdout.splitlines()


def says(path: str) -> str:
    """The first thing a file says about itself, on one line."""
    try:
        with open(ROOT / path, encoding="utf-8-sig", errors="replace") as file:
            text = file.read(HEAD)
    except FileNotFoundError:   # deleted, not committed yet
        return ""
    found = [m for m in (p.search(text) for p in SAID) if m]
    first = min(found, key=lambda m: m.start())[1] if found else ""
    first = re.sub(r'<\w+ \w+="([^"]*)"\s*/>', r"\1", first)
    return re.sub(r"\s*///?\s*|<[^>]+>|\s+", " ", first).strip()


def files() -> list[str]:
    return [f for f in git("ls-files", "--", *FOLDERS) if Path(f).suffix in KINDS and not SKIP.search("/" + f)]


def rank(path: str, line: str, words: list[str]) -> int:
    """0: a word fits nowhere. A word in the name counts more than one in the line, and code more than its test."""
    name, line = Path(path).stem.lower().replace("-", ""), line.lower()
    points = [4 * (w == name) + 3 * (w in name) + (w in line) for w in words]
    return 0 if 0 in points else 2 * sum(points) - ("Tests/" in path)


def handlers(key: str) -> list[str]:
    """The files that register a key a definition names."""
    named = f'"{re.escape(key)}"'
    return git("grep", "-lE", rf"(DefinitionHandler\(|Key = |Name = |case ){named}|^ *{named} =>", "--", "PEMS.Web/*.cs")


def definitions(key: str) -> list[str]:
    """The shipped definitions that name a key."""
    return [Path(f).stem for f in git("grep", "-lF", f'"{key}"', "--", "PEMS.Persistence/Definitions/System")]


def linked(name: str, graph: dict, changed: set[str]) -> tuple[list[str], list[str], int]:
    """What the graph says a class uses and is used by, and how many of its links are too old to show."""
    owner = {n["id"]: n["label"].split(".")[0] for n in graph["nodes"] if n.get("source_file")}
    uses, users, old = set(), set(), 0
    for link in graph["links"]:
        a, b = owner.get(link["source"]), owner.get(link["target"])
        if a == b or name not in (a, b) or not a or not b or link["relation"] == "contains":
            continue
        if link.get("source_file") in changed:
            old += 1
        elif a == name:
            uses.add(b)
        else:
            users.add(a)
    return sorted(uses), sorted(users), old


def graph_lines(name: str) -> list[str]:
    """The lines of the graph for a class; none without a graph, or when git does not know the commit it was made of."""
    file = Path(git("rev-parse", "--path-format=absolute", "--git-common-dir")[0]) / "graphify-out" / "graph.json"
    if not file.exists():
        return []
    graph = json.loads(file.read_text(encoding="utf-8"))
    made = graph.get("built_at_commit") or "none"
    day = git("log", "-1", "--format=%ad", "--date=short", made)
    if not day:
        return []
    uses, users, old = linked(name, graph, set(git("diff", "--name-only", made)))
    lines = [f"graph of {day[0]}, {title}: " + ", ".join(some[:MOST]) for title, some in (("uses", uses), ("used by", users)) if some]
    return lines + ([f"graph of {day[0]}: {old} links are left out, their files changed since"] if old else [])


def main(asked: list[str]) -> int:
    words = [w.lower() for w in asked]
    if not words:
        print(__doc__)
        return 1
    paths = files()
    with ThreadPoolExecutor(16) as pool:
        told = dict(zip(paths, pool.map(says, paths)))
    runs = handlers(asked[0]) if len(asked) == 1 else []
    found = runs + sorted((f for f in told if f not in runs and rank(f, told[f], words)), key=lambda f: (-rank(f, told[f], words), f))
    for f in found[:MOST]:
        print(f"{f}\n    {told.get(f, '')[:230]}")
    if len(found) > MOST:
        print(f"... and {len(found) - MOST} more: say one more word")
    name = asked[0]
    named = definitions(name) if len(asked) == 1 else []
    if named:
        print(f"named in {len(named)} definitions: " + ", ".join(named[:MOST]))
    if len(asked) == 1 and any(Path(f).stem.split(".")[0] == name for f in found):
        users = [f for f in git("grep", "-lw", name, "--", *FOLDERS) if Path(f).stem.split(".")[0] != name]
        for title, some in (("used by", [f for f in users if "Tests/" not in f]), ("tests", [f for f in users if "Tests/" in f])):
            print(f"{title} ({len(some)}): " + (", ".join(Path(f).stem for f in some[:MOST]) or "none"))
        for change in git("log", "-3", "--format=last changes: %h %ad %s", "--date=short", "--", *(f for f in found if Path(f).stem.split(".")[0] == name)):
            print(change[:200])
        print("\n".join(graph_lines(name)))
    return 0 if found else 1


if __name__ == "__main__":
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    sys.exit(main(sys.argv[1:]))
