#!/usr/bin/env python3
"""The one audit: every criterion of the score table as a count with its places. No opinion, no percentage somebody guessed; the same tree gives the same table.

    python tools/definitions/score.py              # the table: what is open, per column
    python tools/definitions/score.py --open       # and every open place, the work list
    python tools/definitions/score.py --check      # answers 1 when a count is above the stored one: going backward
    python tools/definitions/score.py --update     # stores lower counts; never a higher one
    python tools/definitions/score.py --ready      # before a push: this and the guards, at the same time, about a minute

The limits, and what only a person can see (edits tried in the program, findings of a reader), stand in docs/audits/score.json: an open line goes out when it
is repaired or works. A new criterion is a line in CRITERIA and starts with the count it finds. Standard library only."""
from __future__ import annotations

import argparse
import json
import re
import subprocess
import sys
from collections import defaultdict
from concurrent.futures import ThreadPoolExecutor
from functools import cache
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path[:0] = [str(Path(__file__).resolve().parent), str(ROOT / "tools/module-guard"), str(ROOT / "tools/unify")]
import code_faults  # noqa: E402
import editor_places  # noqa: E402
import faults  # noqa: E402
import file_audit  # noqa: E402
import g3_literals  # noqa: E402
import module_code  # noqa: E402
import simple  # noqa: E402

STORE = ROOT / "docs/audits/score.json"
COLUMNS = ("Works", "Reusable", "Simple", "Editable from the database", "Easy to edit")
BLOCK, CONDITION = 25, 240   # values of a block that counts as repeated; characters of a condition nobody reads at once


@cache
def tree() -> dict[str, str]:
    return module_code.read_tree(ROOT, None)


@cache
def product() -> dict[str, str]:
    return simple.product(tree())


@cache
def definitions() -> list[tuple[str, dict]]:
    return list(editor_places.shipped())


def json_of(path: Path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def definition_faults():
    return [f"{at}: {what}" for n, found in faults.hits(faults.Shipped()).items() for at, what in found if faults.reason(n, at) is None]


def engine_faults():
    return [f"{at}: {what}" for c, found in code_faults.hits(code_faults.files()).items() for at, what in found if code_faults.reason(c, at) is None]


def module_lines():
    return [f"{path}: {what}" for path, found in file_audit.problems_of(tree()).items() for what, n in found.items() if what in ("module-code", "module-calls")
            for _ in range(n)]


def module_names():
    """Without the keys of texts: "organization.noPosition" is a message, no model."""
    texts, found = editor_places.TEXTS.read_text(encoding="utf-8-sig"), module_code.snapshot(tree())
    slug = re.compile(r":: slug (\S+)")
    return [name for name in sorted({*found["engine-names"], *found["loose-names"]}) if not ((s := slug.search(name)) and f'"{s[1]}"' in texts)]


def repeated_blocks():
    places = defaultdict(list)

    def walk(node, at: str) -> int:
        inner = node.items() if isinstance(node, dict) else enumerate(node) if isinstance(node, list) else ()
        size = 1 + sum(walk(v, f"{at}/{k}") for k, v in inner)
        if size >= BLOCK and isinstance(node, (dict, list)):
            places[json.dumps(node, sort_keys=True, ensure_ascii=False)].append(at)
        return size
    for name, document in definitions():
        walk(document["payload"], name)
    return [f"{at}: stands at {found[0]} too" for found in places.values() for at in found[1:]]


def not_simple(*wanted: str):
    return [f"{path}:{line}: {text}" for path, code in product().items() for what, _, line, text in simple.findings(code) if what in wanted]


def repeated_lines():
    return [f"{path}:{line}: repeated" for path, lines in simple.copies(product()).items() for line in lines]


def long_conditions():
    found = []

    def walk(node, at: str):
        for k, v in node.items() if isinstance(node, dict) else enumerate(node):
            if isinstance(v, (dict, list)) and k not in ("seed", "description", "help", "texts"):
                walk(v, f"{at}/{k}")
            elif isinstance(v, str) and len(v) > CONDITION and re.search(r"==|!=|&&|\|\||\?", v) and not re.search(r"[\u0600-\u06ff]{3}", v):
                found.append(f"{at}: {len(v)} characters")
    for name, document in definitions():
        walk(document["payload"], name)
    return found


def no_place():
    texts = json_of(editor_places.TEXTS)
    return [f"{at}: {why}" for at, why in editor_places.without_a_place(json_of(editor_places.CATALOG), texts, editor_places.tabs_of(d for _, d in definitions()))]


def not_allowed():
    catalog = json_of(editor_places.CATALOG)
    return [f"{name} {at}: {why}" for name, d in definitions() if d.get("kind") in catalog["kinds"]
            for at, why in editor_places.refused(catalog, catalog["kinds"][d["kind"]], d["payload"], "")]


def one_language():
    return [f"{path}: a text in one language" for path, n in g3_literals.scan().items() for _ in range(n)]


CRITERIA = {   # key: (column, what is counted, its places)
    "definition-faults": ("Works", "faults of the known classes in the definitions", definition_faults),
    "code-faults": ("Works", "faults of the known classes in the engines", engine_faults),
    "module-lines": ("Reusable", "code lines and calls for one module", module_lines),
    "module-names": ("Reusable", "names of a module in generic code", module_names),
    "repeated-blocks": ("Reusable", f"definition parts of {BLOCK} values or more that stand twice", repeated_blocks),
    "long-code": ("Simple", "methods and files that are too long, deep or packed", lambda: not_simple("long-method", "long-file", "deep", "packed")),
    "repeated-lines": ("Simple", "code lines that stand twice", repeated_lines),
    "reads-in-loops": ("Simple", "database calls inside a loop", lambda: not_simple("db-in-loop")),
    "long-conditions": ("Simple", f"conditions of more than {CONDITION} characters in the definitions", long_conditions),
    "no-place": ("Editable from the database", "settings without a place or a title in the editor", no_place),
    "not-allowed": ("Editable from the database", "shipped settings the editor would refuse", not_allowed),
    "one-language": ("Easy to edit", "texts in one language", one_language),
}
GUARDS = ("guard.py --base {base}", "simple.py --check --base {base} --head HEAD", "file_audit.py --check", "g3_literals.py", "module_code.py --base {base} --head HEAD")


def table(places: dict[str, list[str]], by_hand: dict[str, dict]) -> list[str]:
    rows = [(column, what, len(places[key])) for key, (column, what, _) in CRITERIA.items()] + [(h["column"], h["what"], len(h["open"])) for h in by_hand.values()]
    lines = ["| Column | Criteria at 0 | Open places | What is open |", "|---|---|---|---|"]
    for column in COLUMNS:
        of = [(what, n) for c, what, n in rows if c == column]
        lines.append(f"| {column} | {sum(not n for _, n in of)} of {len(of)} | {sum(n for _, n in of)} | " + ("; ".join(f"{n} {what}" for what, n in of if n) or "nothing") + " |")
    return [*lines, f"| **Total** | **{sum(not n for *_, n in rows)} of {len(rows)}** | **{sum(n for *_, n in rows)}** | |"]


def backward(counts: dict[str, int], allowed: dict[str, int]) -> list[str]:
    return [f"BACKWARD {key}: {n} {CRITERIA[key][1]}, {allowed.get(key, 0)} allowed. Repair what the change added." for key, n in counts.items() if n > allowed.get(key, 0)]


def ready(base: str) -> int:
    def run(command: str):
        done = subprocess.run([sys.executable, *command.split()], cwd=ROOT, capture_output=True, text=True, encoding="utf-8", errors="replace")
        return command, done.returncode, (done.stdout + done.stderr).strip().splitlines()
    commands = ["tools/definitions/score.py --check", *(f"tools/module-guard/{g.format(base=base)}" for g in GUARDS)]
    bad = 0
    with ThreadPoolExecutor(3) as pool:   # three at once: a build may run beside it
        for command, code, lines in pool.map(run, commands):
            bad += code != 0
            print(("ok   " if code == 0 else "STOP ") + command, *(["    " + x for x in lines if " note" not in x][-12:] if code else []), sep="\n")
    print("ready to push" if not bad else f"{bad} to repair first")
    return int(bad > 0)


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    for flag in ("open", "check", "update", "ready"):
        parser.add_argument("--" + flag, action="store_true")
    parser.add_argument("--base", default="origin/main")
    args = parser.parse_args(argv)
    if args.ready:
        return ready(args.base)
    store = json_of(STORE)
    places = {key: list(find()) for key, (*_, find) in CRITERIA.items()}
    counts = {key: len(found) for key, found in places.items()}
    print(*table(places, store["byHand"]), sep="\n")
    if args.open:
        for key, found in [*places.items(), *((k, h["open"]) for k, h in store["byHand"].items())]:
            print(*(["", key] + [f"  {p}" for p in found] if found else []), sep="\n", end="\n" if found else "")
    if args.update:
        store["allowed"] = {key: min(n, store["allowed"].get(key, n)) for key, n in counts.items()}
        STORE.write_text(json.dumps(store, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
    worse = backward(counts, store["allowed"])
    print(*worse, sep="\n", end="\n" if worse else "")
    return int(args.check and bool(worse))


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    sys.exit(main())
