#!/usr/bin/env python3
"""Module code lock (SCRUM-1250, owner decision 2026-12-16, guideline 10 section 0.2a): module C# and definitions that call C# only go down.

Counts, against tools/module-guard/module-code-baseline.json:
  files  - the C# files in PEMS.Web/Functions/<Module>/: a file that is not in the baseline is refused
  lines  - the C# lines per module folder: more than the baseline is refused (`bug-fix: SCRUM-n` in the PR description allows 50 lines more per folder)
  calls  - the places in the shipped definitions that call C# (operation.invoke, operation, operation-options, operation-file, computed,
           computed-options, function.call, call): more than the baseline is refused, per kind of call
`owner-exception: SCRUM-n` in the PR description lets a refused count pass. A count that went down must be written to the baseline (--write),
so it cannot come back. Standard library only.

Usage:
  python tools/module-guard/module_code.py [--body-file pr.md] | --write | --self-test      (PR description also read from $PR_BODY)
"""
from __future__ import annotations

import argparse
import json
import os
import re
import sys
from collections import Counter
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
HOME = "PEMS.Web/Functions"
DEFS = "PEMS.Persistence/Definitions/System"
BASELINE = Path(__file__).with_name("module-code-baseline.json")
CALLS = {
    "handler": {"operation.invoke", "function.call"},
    "provider": {"operation", "operation-options", "operation-file", "computed", "computed-options"},
    "kind": {"call"},
}
FIX_LINES = 50
BUG_FIX = re.compile(r"bug-fix\s*:\s*SCRUM-\d+", re.I)
EXCEPTION = re.compile(r"owner-exception\s*:\s*SCRUM-\d+", re.I)


def calls_in(node, found: Counter) -> None:
    if isinstance(node, dict):
        for prop, names in CALLS.items():
            if isinstance(node.get(prop), str) and node[prop] in names:
                found[node[prop]] += 1
        for v in node.values():
            calls_in(v, found)
    elif isinstance(node, list):
        for v in node:
            calls_in(v, found)


def count(root: Path) -> dict:
    files, lines, calls = [], Counter(), Counter()
    for path in sorted((root / HOME).glob("*/**/*.cs")):
        rel = path.relative_to(root / HOME).as_posix()
        if "/obj/" in f"/{rel}" or "/bin/" in f"/{rel}":
            continue
        files.append(rel)
        lines[rel.split("/", 1)[0]] += len(path.read_text(encoding="utf-8-sig").splitlines())
    for path in sorted((root / DEFS).rglob("*.json")):
        calls_in(json.loads(path.read_text(encoding="utf-8-sig")), calls)
    return {"lines": dict(sorted(lines.items())), "calls": dict(sorted(calls.items())), "files": files}


def check(now: dict, base: dict, body: str) -> list[str]:
    if EXCEPTION.search(body or ""):
        return []
    problems = [f"{HOME}/{f}: new module C# is not allowed. Write a definition, or a generic part of an engine (guideline 10 section 0.2a)."
                for f in now["files"] if f not in set(base["files"])]
    slack = FIX_LINES if BUG_FIX.search(body or "") else 0
    for module, n in now["lines"].items():
        was = base["lines"].get(module, 0)
        if n > was + slack:
            problems.append(f"{HOME}/{module}: {n} lines of module C#, the baseline is {was}. Module C# only goes down "
                            f"(a repair: `bug-fix: SCRUM-n` in the pull request description allows {FIX_LINES} lines).")
    for call, n in now["calls"].items():
        was = base["calls"].get(call, 0)
        if n > was:
            problems.append(f"{DEFS}: {n} definitions parts call C# with '{call}', the baseline is {was}. A definition no longer calls new C#.")
    return problems


def lower(now: dict, base: dict) -> list[str]:
    gone = [f for f in base["files"] if f not in set(now["files"])]
    down = [m for m, n in base["lines"].items() if now["lines"].get(m, 0) < n]
    less = [c for c, n in base["calls"].items() if now["calls"].get(c, 0) < n]
    return gone + down + less


def self_test() -> int:
    base = {"lines": {"Shop": 10}, "calls": {"operation": 2}, "files": ["Shop/A.cs"]}
    same = json.loads(json.dumps(base))
    cases = [
        (check(same, base, "") == [], "the same counts pass"),
        (len(check({**same, "files": ["Shop/A.cs", "Shop/B.cs"]}, base, "engine-change: SCRUM-1")) == 1, "a new file is refused"),
        (len(check({**same, "lines": {"Shop": 11}}, base, "")) == 1, "one more line is refused"),
        (check({**same, "lines": {"Shop": 60}}, base, "bug-fix: SCRUM-1") == [], "a repair may add 50 lines"),
        (len(check({**same, "lines": {"Shop": 61}}, base, "bug-fix: SCRUM-1")) == 1, "a repair of 51 lines is refused"),
        (len(check({**same, "lines": {"Shop": 10, "New": 1}}, base, "")) == 1, "a new module folder is refused"),
        (len(check({**same, "calls": {"operation": 3}}, base, "")) == 1, "one more call is refused"),
        (len(check({**same, "calls": {"operation": 2, "call": 1}}, base, "bug-fix: SCRUM-1")) == 1, "another kind of call is refused"),
        (check({**same, "calls": {"operation": 9}}, base, "owner-exception: SCRUM-1") == [], "the owner may allow it"),
        (lower({**same, "lines": {"Shop": 9}}, base) == ["Shop"], "a lower count is noticed"),
        (lower({"lines": {}, "calls": {"operation": 2}, "files": []}, base) == ["Shop/A.cs", "Shop"], "a deleted module is noticed"),
        (lower(same, base) == [], "the same counts are not lower"),
    ]
    found: Counter = Counter()
    calls_in({"a": [{"handler": "operation.invoke"}, {"provider": "operation"}, {"kind": "call"}, {"kind": "page"}, {"handler": "record.update"}]}, found)
    cases.append((found == {"operation.invoke": 1, "operation": 1, "call": 1}, "the calls of a definition are counted"))
    fails = [what for ok, what in cases if not ok]
    for f in fails:
        print("SELF-TEST FAIL:", f)
    print("self-test:", "ok" if not fails else f"{len(fails)} failure(s)")
    return 1 if fails else 0


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--body-file")
    ap.add_argument("--write", action="store_true")
    ap.add_argument("--self-test", action="store_true")
    a = ap.parse_args()
    if a.self_test:
        return self_test()
    now = count(ROOT)
    if a.write:
        BASELINE.write_text(json.dumps(now, indent=1) + "\n", encoding="utf-8", newline="\n")
    base = json.loads(BASELINE.read_text(encoding="utf-8"))
    body = os.environ.get("PR_BODY", "")
    if a.body_file:
        body += "\n" + Path(a.body_file).read_text(encoding="utf-8")
    problems = check(now, base, body)
    less = lower(now, base)
    if less:
        problems.append("the counts went down (good): run `python tools/module-guard/module_code.py --write` and commit the baseline, so they stay down: "
                        + ", ".join(less[:8]) + (" ..." if len(less) > 8 else ""))
    for p in problems:
        print("MODULE-CODE:", p)
    print(f"module C#: {sum(now['lines'].values())} lines in {len(now['lines'])} module folders; "
          f"{sum(now['calls'].values())} parts of definitions call C#; {len(problems)} problem(s)")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
