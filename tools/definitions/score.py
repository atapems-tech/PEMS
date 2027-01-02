#!/usr/bin/env python3
"""The one audit: every criterion of the score table as a count with its places. No opinion; the same tree gives the same table.

    python tools/definitions/score.py              # the table: per category the percentage, the open places and the work that is left
    python tools/definitions/score.py --open       # and every open place, the work list
    python tools/definitions/score.py --check      # answers 1 when a count is above the stored one: going backward
    python tools/definitions/score.py --update     # stores lower counts; never a higher one
    python tools/definitions/score.py --ready      # before a push: this and the guards, at the same time, about a minute

What each criterion means, what makes it worse and better, and how the percentage is made: docs/guidelines/16-criteria-and-checks.md. The limits, the start
values, the places kept with a reason and what only a person can see stand in docs/audits/score.json. Standard library only."""
from __future__ import annotations

import argparse
import json
import re
import subprocess
import sys
from collections import defaultdict
from concurrent.futures import ProcessPoolExecutor, ThreadPoolExecutor
from functools import cache
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path[:0] = [str(Path(__file__).resolve().parent), str(ROOT / "tools/module-guard"), str(ROOT / "tools/unify")]
import code_faults  # noqa: E402
import convert  # noqa: E402
import editor_places  # noqa: E402
import faults  # noqa: E402
import file_audit  # noqa: E402
import g3_literals  # noqa: E402
import homes  # noqa: E402
import lost_parts  # noqa: E402
import module_code  # noqa: E402
import readable  # noqa: E402
import simple  # noqa: E402
import shorten  # noqa: E402
import spare  # noqa: E402

STORE = ROOT / "docs/audits/score.json"
SHIPPED, GOLDENS = "PEMS.Persistence/Definitions/System/", ROOT / "PEMS.Tests/Surface/Goldens"
CATEGORIES = ("Works", "Safe", "Editable", "Clear", "Reusable", "Simple")   # in the order of repair: what users notice first
BLOCK, CONDITION = 25, 240   # values of a repeated block; characters of a condition
BULK = 50   # more places of one kind are repaired by a script, so they count as this many
ENTITIES = "PEMS.Domain.Entities"
SECONDS = 5   # of a thousand tokens, the waiting for tools with it: an estimate until a batch measured it
NOBODY_ON_PURPOSE = {"/a/execution-gate-emergency-override", "/d/permit-gate-override"}   # the same two as in SurfaceParityTests


@cache
def tree() -> dict[str, str]:
    return module_code.read_tree(ROOT, None)


@cache
def product() -> dict[str, str]:
    return simple.product(tree())


@cache
def definitions() -> list[tuple[str, dict]]:
    return [(path.rsplit("/", 1)[-1], json.loads(text)) for path, text in sorted(tree().items()) if path.startswith(SHIPPED) and path.endswith(".json")]


def json_of(path: Path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def definition_faults():
    return [f"{at}: {what}" for n, found in faults.hits(faults.Shipped()).items() for at, what in found if faults.reason(n, at) is None]


def engine_faults():
    return [f"{at}: {what}" for c, found in code_faults.hits(code_faults.files()).items() for at, what in found if code_faults.reason(c, at) is None]


def fields_lost():
    given = readable.given(readable.load())
    actions = {key: d["payload"] for (kind, key), d in given.items() if kind == "action"}
    return [f"{key}: {name}" for (kind, key), d in given.items() if kind == "form" for name in lost_parts.lost(d["payload"], actions)]


def closed_addresses():
    there, opens = set(), set()
    for file in GOLDENS.rglob("*.json"):
        golden = json_of(file)
        there.update(at for at, a in (golden.get("addresses") or {}).items() if "found" not in a and a.get("kind") in ("page", "form", "action", "data-source"))
        opens.update(at for role in (golden.get("roles") or {}).values() for at in role.get("may") or {})
    return sorted(there - opens - NOBODY_ON_PURPOSE)


def exceptions():
    return [f"{of}: {place}" for known in (faults.ACCEPTED, code_faults.ACCEPTED) for (of, _), places in known.items() for place in places]


def idle_settings():
    allowed, used = set(), set()

    def names(node, into: set, of=lambda d: d):
        for inner in of(node) if isinstance(node, dict) else ():
            into.add(inner)
        for inner in node.values() if isinstance(node, dict) else node if isinstance(node, list) else ():
            names(inner, into, of)
    names(json_of(editor_places.CATALOG), allowed, lambda d: d["properties"] if isinstance(d.get("properties"), dict) else ())
    for _, document in definitions():
        payload = document["payload"]
        names(payload, used)
        # the engines ask for a setting of a head by another name than it is written with: list.page is listPage
        used.update(name for name, (section, inner) in convert.HEAD_MAP.get(document["kind"], {}).items()
            if inner and isinstance(payload.get(section), dict) and inner in payload[section])
    return sorted(allowed - used)


def not_translated():
    found = []

    def walk(node, at: str):
        if isinstance(node, dict) and isinstance(en := node.get("en"), str) and en == node.get("fa") and re.search("[A-Za-z]{4}", re.sub(r"{[^}]*}", "", en)):
            found.append(f"{at}: {en}")
        for k, v in node.items() if isinstance(node, dict) else enumerate(node) if isinstance(node, list) else ():
            walk(v, f"{at}/{k}")
    for name, document in definitions():
        walk(document["payload"], name)
    return found


def wrong_home():
    return [f"{path} {section}/{key}: {why}" for (section, key), path, why, _ in homes.Homes(readable.load()).wrong()]


def spare_values():
    return [f"{path}: {sum(less.values())} values the engine has anyway" for path, doc in readable.files().items() if (less := spare.without_spare(doc)[1])]


def other_forms():
    return [f"{path}: written another way than the rest" for path in shorten.other_forms()]


def module_lines():
    return [f"{path}: {what}" for path, found in file_audit.problems_of(tree()).items() for what, n in found.items() if what in ("module-code", "module-calls")
            for _ in range(n)]


def module_names():
    """Without the keys of texts ("organization.noPosition" is a message, no model) and the words of a C# file that cannot reach the entities: Letter is
    a paper size there, and Document a class of the PDF library."""
    texts, found = editor_places.TEXTS.read_text(encoding="utf-8-sig"), module_code.snapshot(tree())

    def only_a_word(name: str) -> bool:
        path, _, what = name.partition(" :: ")
        kind, word = what.split()[:2]
        return f'"{word}"' in texts if kind == "slug" else kind == "entity" and path.endswith(".cs") and ENTITIES not in tree().get(path, ENTITIES)
    return [name for name in sorted({*found["engine-names"], *found["loose-names"]}) if not only_a_word(name)]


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


CRITERIA = {   # key: (category, what is counted, tokens in thousands to repair one place, its places)
    "definition-faults": ("Works", "known faults in definitions", 5, definition_faults),
    "engine-faults": ("Works", "known faults in engines", 8, engine_faults),
    "fields-lost": ("Works", "form fields that nothing saves", 5, fields_lost),
    "closed-addresses": ("Safe", "pages, lists and actions nobody can open", 15, closed_addresses),
    "exceptions": ("Safe", "accepted exceptions of the fault checks, not read again", 1, exceptions),
    "no-place": ("Editable", "settings without a place or title in the editor", 2, no_place),
    "not-allowed": ("Editable", "shipped settings the editor would refuse", 3, not_allowed),
    "one-language": ("Clear", "texts in one language", 1, one_language),
    "not-translated": ("Clear", "texts with the same words in both languages", 1, not_translated),
    "module-lines": ("Reusable", "code lines and calls for one module", 1, module_lines),
    "module-names": ("Reusable", "names of a module in generic code", 8, module_names),
    "repeated-blocks": ("Reusable", f"parts of {BLOCK} values or more that stand twice", 5, repeated_blocks),
    "wrong-home": ("Reusable", "parts outside their home", 3, wrong_home),
    "idle-settings": ("Reusable", "settings no shipped definition uses", 2, idle_settings),
    "long-code": ("Simple", "methods and files that are too long, deep or packed", 10, lambda: not_simple("long-method", "long-file", "deep", "packed")),
    "repeated-lines": ("Simple", "code lines that stand twice", 1, repeated_lines),
    "reads-in-loops": ("Simple", "database calls inside a loop", 8, lambda: not_simple("db-in-loop")),
    "long-conditions": ("Simple", f"conditions of more than {CONDITION} characters", 5, long_conditions),
    "spare-values": ("Simple", "definitions that repeat what the engine has anyway", 2, spare_values),
    "other-forms": ("Simple", "definitions that write the same thing another way than the rest", 2, other_forms),
}
GUARDS = ("guard.py --base {base}", "simple.py --check --base {base} --head HEAD", "file_audit.py --check", "g3_literals.py", "module_code.py --base {base} --head HEAD")


def places_of(key: str) -> list[str]:
    return list(CRITERIA[key][3]())


def found_now() -> dict[str, list[str]]:
    """The open places of each criterion, three criteria at a time."""
    with ProcessPoolExecutor(3) as pool:
        return dict(zip(CRITERIA, pool.map(places_of, CRITERIA)))


def rows_of(places: dict[str, list[str]], store: dict) -> list[dict]:
    """One row for each criterion: its open places, and how many there were at the start; what came later raises the start."""
    rows = [{"category": c, "what": what, "open": len(places[key]), "start": store["start"].get(key, 0), "tokens": tokens} for key, (c, what, tokens, _) in CRITERIA.items()]
    rows += [{"category": h["category"], "what": h["what"], "open": len(h["open"]), "start": h["found"], "tokens": h["tokens"]} for h in store["byHand"].values()]
    return [{**r, "left": min(BULK, r["open"]) * r["tokens"], "whole": min(BULK, max(r["open"], r["start"])) * r["tokens"]} for r in rows]


def percent(rows: list[dict]) -> int:
    """The part of the work that is done; 100 only when nothing is open."""
    left, whole = sum(r["left"] for r in rows), sum(r["whole"] for r in rows)
    return 100 * (whole - left) // whole if whole else 100


def table(rows: list[dict]) -> list[str]:
    def line(name: str, of: list[dict], what: str) -> str:
        left = sum(r["left"] for r in of)
        return (f"| {name} | {percent(of)}% | {sum(not r['open'] for r in of)} of {len(of)} | {sum(r['open'] for r in of)} | {left} thousand tokens, {left * SECONDS / 3600:.1f} h | {what} |")
    by = {c: [r for r in rows if r["category"] == c] for c in CATEGORIES}
    return ["| Category | Done | Criteria at 0 | Open places | Work left, estimated | What lowers it |", "|---|---|---|---|---|---|",
            *(line(c, of, "; ".join(f"{r['open']} {r['what']}" for r in sorted(of, key=lambda r: -r["left"]) if r["open"]) or "nothing") for c, of in by.items()),
            line("**All**", rows, "")]


def kept_out(places: dict[str, list[str]], kept: dict[str, dict[str, list[str]]]) -> tuple[dict[str, list[str]], list[str]]:
    """The places without those a reason keeps, and the kept ones that are not there any more."""
    gone = [f"KEPT {key}: {at} is not there any more, take it out" for key, why in kept.items() for of in why.values() for at in of if not any(p.startswith(at) for p in places[key])]
    return {key: [p for p in found if not any(p.startswith(at) for of in kept.get(key, {}).values() for at in of)] for key, found in places.items()}, gone


def backward(counts: dict[str, int], allowed: dict[str, int]) -> list[str]:
    return [f"BACKWARD {key}: {n} {CRITERIA[key][1]}, {allowed.get(key, 0)} allowed. Repair what the change added." for key, n in counts.items() if n > allowed.get(key, 0)]


NOT_IN_PASSING = {"exceptions"}   # read once and closed with its reason


def left_open(places: dict[str, list[str]], base: str) -> list[str]:
    """What a change leaves open in the files it touches: a touched file is finished with the change, and closed."""
    names = {Path(p).name for p in subprocess.run(["git", "diff", "--name-only", base], cwd=ROOT, capture_output=True, text=True, encoding="utf-8").stdout.split()}
    return [f"TOUCHED {key}: {p}" for key, found in places.items() if key not in NOT_IN_PASSING for p in found
            if names & {Path(f).name for f in re.findall(r"[\w./-]+\.(?:json|cs|cshtml|razor|js)\b", p)}]


def ready(base: str) -> int:
    def run(command: str):
        done = subprocess.run([sys.executable, *command.split()], cwd=ROOT, capture_output=True, text=True, encoding="utf-8", errors="replace")
        return command, done.returncode, (done.stdout + done.stderr).strip().splitlines()
    commands = [f"tools/definitions/score.py --check --touched --base {base}", "tools/unify/persian_words.py --check", "tools/definitions/code_faults.py --check",
                "tools/definitions/module_versions.py", "tools/release/notices.py --check", "tools/release/shipped_content.py", f"tools/definitions/migrations.py --base {base}",
                f"tools/definitions/taken_away.py --base {base}", f"tools/commit-key-check/check_commit_keys.py --base {base}", *(f"tools/module-guard/{g.format(base=base)}" for g in GUARDS)]
    bad = 0
    with ThreadPoolExecutor(3) as pool:   # three at once: a build may run beside it
        for command, code, lines in pool.map(run, commands):
            bad += code != 0
            print(("ok   " if code == 0 else "STOP ") + command, *(["    " + x for x in lines if " note" not in x][-12:] if code else []), sep="\n")
    print("ready to push" if not bad else f"{bad} to repair first")
    return int(bad > 0)


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    for flag in ("open", "check", "touched", "update", "ready"):
        parser.add_argument("--" + flag, action="store_true")
    parser.add_argument("--base", default="origin/main")
    args = parser.parse_args(argv)
    if args.ready:
        return ready(args.base)
    store = json_of(STORE)
    places, gone = kept_out(found_now(), store["kept"])
    counts = {key: len(found) for key, found in places.items()}
    print(*table(rows_of(places, store)), sep="\n")
    if args.open:
        for key, found in [*places.items(), *((k, h["open"]) for k, h in store["byHand"].items())]:
            print(*(["", key] + [f"  {p}" for p in found] if found else []), sep="\n", end="\n" if found else "")
    if args.update:
        store["allowed"] = {key: min(n, store["allowed"].get(key, n)) for key, n in counts.items()}
        store["start"] = {key: store["start"].get(key, n) for key, n in counts.items()}
        STORE.write_text(json.dumps(store, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
    worse = backward(counts, store["allowed"]) + gone + (left_open(places, args.base) if args.touched else [])
    print(*worse, sep="\n", end="\n" if worse else "")
    return int(args.check and bool(worse))


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    sys.exit(main())
