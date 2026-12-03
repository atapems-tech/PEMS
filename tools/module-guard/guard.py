#!/usr/bin/env python3
"""Module guard (SCRUM-998, ADR-0017, guideline chapter 10): a module is data, code grows only in engines and the library.

Checks a branch against its base:
  1. module code     - a NEW controller, Razor view outside the library, static script or style outside the library, domain entity,
                       C# seeder or module service fails; an owner exception is `owner-exception: SCRUM-n` in the PR description.
  2. engine/library  - any other NEW code file (.cs .cshtml .razor .js .ts .css .scss) outside tests and tools needs
                       `engine-change: SCRUM-n` (or `library-change: SCRUM-n`) in the PR description.
  3. definitions     - every file under PEMS.Persistence/Definitions/System has the ADR-0014 envelope, the path kind/appKey/key.json,
                       a registered kind (tools/module-guard/kinds.txt), fa and en in every translatable text; changed files also carry
                       no script, event handler, inline style or external address.

Standard library only. Usage:
  python tools/module-guard/guard.py --base origin/main [--body-file pr.md]   (PR description also read from $PR_BODY)
  python tools/module-guard/guard.py --self-test
"""
from __future__ import annotations

import argparse
import fnmatch
import json
import os
import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
DEFS = "PEMS.Persistence/Definitions/System/"
KINDS_FILE = Path(__file__).with_name("kinds.txt")
LANGS = ("fa", "en")
LANG_KEY = re.compile(r"^[a-z]{2}(-[A-Za-z]{2})?$")
NOT_TEXT_SUFFIXES = ("/args", "/optionsArgs", "/options")
ENVELOPE = {"kind", "key", "appKey", "version", "title", "payload", "description", "$schema"}
MAX_BYTES = 1_048_576
MAX_DEPTH = 32
CODE_EXT = {".cs", ".cshtml", ".razor", ".js", ".mjs", ".ts", ".css", ".scss"}

# new files here are module code: refused (ADR-0017 point 6)
MODULE_CODE = [
    "*/Controllers/*.cs", "*/Controllers/**/*.cs",
    "PEMS.Web/Views/*", "PEMS.Web/Views/**", "PEMS.Web/Pages/*", "PEMS.Web/Pages/**", "PEMS.Web/Areas/**",
    "PEMS.Web/wwwroot/**/*.js", "PEMS.Web/wwwroot/**/*.css", "PEMS.Web/wwwroot/*.js", "PEMS.Web/wwwroot/*.css",
    "PEMS.Domain/Entities/*", "PEMS.Domain/Entities/**",
    "PEMS.Persistence/Seed/*", "PEMS.Persistence/Seed/**",
    "PEMS.Web/Resources/**/*.resx",
]
# new files here are never checked (tests, tooling, docs, plan, definitions themselves)
FREE = [
    "*.Tests/**", "*.Tests.*/**", "PEMS.Tests/**", "PEMS.UI.Tests/**", "tools/**", "docs/**", "plan/**", ".github/**", ".claude/**",
    "env/**", "deploy/**", "scripts/**", "dev/**", DEFS + "**", "legacy-trash/**", "0 - trash/**", "graphify-out/**",
]
DECLARE = re.compile(r"(engine-change|library-change)\s*:\s*SCRUM-\d+", re.I)
EXCEPTION = re.compile(r"owner-exception\s*:\s*SCRUM-\d+", re.I)
UNSAFE = [
    (re.compile(r"<\s*script", re.I), "a script tag"),
    (re.compile(r"javascript\s*:", re.I), "a javascript: address"),
    (re.compile(r"\bon[a-z]+\s*=", re.I), "an inline event handler"),
    (re.compile(r"\bstyle\s*=", re.I), "an inline style"),
    (re.compile(r"\b(https?|ftp)://(?!localhost\b)", re.I), "an external address"),
]


def match(path: str, patterns: list[str]) -> bool:
    return any(fnmatch.fnmatchcase(path, p) for p in patterns)


def classify(path: str) -> str:
    """free | module | engine | other (not code)."""
    if match(path, FREE):
        return "free"
    if match(path, MODULE_CODE):
        return "module"
    if Path(path).suffix.lower() in CODE_EXT:
        return "engine"
    return "other"


def check_files(added: list[str], body: str) -> list[str]:
    problems = []
    declared = bool(DECLARE.search(body or ""))
    excepted = bool(EXCEPTION.search(body or ""))
    for path in sorted(added):
        c = classify(path)
        if c == "module" and not excepted:
            problems.append(f"{path}: new module code is not allowed (a module is definitions only, guideline 10 section 3). "
                            "Write the definitions, or ask for a generic engine/library change.")
        elif c == "engine" and not declared:
            problems.append(f"{path}: new engine or library code needs `engine-change: SCRUM-n` in the pull request description "
                            "(generic, no module name in the code, guideline 10 section 4).")
    return problems


def kinds() -> set[str]:
    return {ln.split("#", 1)[0].strip() for ln in KINDS_FILE.read_text(encoding="utf-8").splitlines() if ln.split("#", 1)[0].strip()}


def depth(node, d=1) -> int:
    if isinstance(node, dict):
        return max([d] + [depth(v, d + 1) for v in node.values()])
    if isinstance(node, list):
        return max([d] + [depth(v, d + 1) for v in node])
    return d


def check_texts(node, pointer: str, bad) -> None:
    if isinstance(node, dict):
        if node and not pointer.endswith(NOT_TEXT_SUFFIXES) and all(LANG_KEY.match(k) and isinstance(v, str) for k, v in node.items()):
            for lang in LANGS:
                v = node.get(lang)
                if not (isinstance(v, str) and v.strip()):
                    bad(pointer, f'the text has no "{lang}" translation')
            return
        for k, v in node.items():
            check_texts(v, f"{pointer}/{k}", bad)
    elif isinstance(node, list):
        for i, v in enumerate(node):
            check_texts(v, f"{pointer}/{i}", bad)


def check_unsafe(node, pointer: str, bad) -> None:
    if isinstance(node, dict):
        for k, v in node.items():
            check_unsafe(v, f"{pointer}/{k}", bad)
    elif isinstance(node, list):
        for i, v in enumerate(node):
            check_unsafe(v, f"{pointer}/{i}", bad)
    elif isinstance(node, str):
        for rx, what in UNSAFE:
            if rx.search(node):
                bad(pointer, f"contains {what}")


def check_definition(rel: str, text: str, known: set[str], content: bool) -> list[str]:
    out = []

    def bad(pointer: str, message: str) -> None:
        out.append(f"{DEFS}{rel}{(' ' + pointer) if pointer else ''}: {message}")

    if len(text.encode("utf-8")) > MAX_BYTES:
        bad("", f"larger than {MAX_BYTES} bytes")
        return out
    try:
        root = json.loads(text)
    except json.JSONDecodeError as ex:
        bad("", f"not valid JSON: {ex}")
        return out
    if not isinstance(root, dict):
        bad("", "the file must be one JSON object")
        return out
    if depth(root) > MAX_DEPTH:
        bad("", f"deeper than {MAX_DEPTH} levels")
    kind, key, app = root.get("kind"), root.get("key"), root.get("appKey", "core")
    if not isinstance(kind, str) or not kind.strip():
        bad("/kind", "kind is required")
        return out
    if not isinstance(key, str) or not key.strip():
        bad("/key", "key is required")
        return out
    parts = rel.split("/")
    if len(parts) != 3 or parts[0] != kind or parts[1] != app or Path(parts[2]).stem != key:
        bad("", f"the path must be {kind}/{app}/{key}.json")
    if kind not in known:
        bad("/kind", f'"{kind}" is not a registered definition kind on main (tools/module-guard/kinds.txt); '
                     "an engine pull request registers a kind before a module uses it")
    if "title" not in root:
        bad("/title", "title is required (fa and en)")
    if not isinstance(root.get("payload"), dict):
        bad("/payload", "payload must be an object")
    for name in root:
        if name not in ENVELOPE:
            bad("/" + name, f'"{name}" is not a property of the envelope')
    check_texts(root, "", bad)
    if content:
        check_unsafe(root.get("payload"), "/payload", bad)
    return out


def check_definitions(changed: set[str]) -> list[str]:
    known = kinds()
    problems = []
    base = ROOT / DEFS
    for path in sorted(base.rglob("*.json")):
        rel = path.relative_to(base).as_posix()
        problems += check_definition(rel, path.read_text(encoding="utf-8-sig"), known, (DEFS + rel) in changed)
    return problems


def git(*args: str) -> str:
    return subprocess.run(["git", *args], cwd=ROOT, check=True, capture_output=True, text=True, encoding="utf-8").stdout


def changed_files(base: str) -> tuple[list[str], set[str]]:
    mb = git("merge-base", base, "HEAD").strip()
    added, changed = [], set()
    for line in git("diff", "--name-status", "--no-renames", mb, "HEAD").splitlines():
        status, _, path = line.partition("\t")
        path = path.strip().replace("\\", "/")
        if status.startswith("A"):
            added.append(path)
        if status[:1] in ("A", "M"):
            changed.add(path)
    return added, changed


def self_test() -> int:
    fails = []

    def expect(cond: bool, what: str) -> None:
        if not cond:
            fails.append(what)

    expect(classify("PEMS.Web/Controllers/StrategyController.cs") == "module", "controller is module code")
    expect(classify("PEMS.Web/Views/Strategy/Index.cshtml") == "module", "view is module code")
    expect(classify("PEMS.Domain/Entities/StrategyObjective.cs") == "module", "entity is module code")
    expect(classify("PEMS.Persistence/Seed/StrategySeeder.cs") == "module", "seeder is module code")
    expect(classify("PEMS.Web/wwwroot/js/strategy.js") == "module", "static script is module code")
    expect(classify("PEMS.UI/Components/Grid/Grid.cshtml") == "engine", "library view is engine code")
    expect(classify("PEMS.Web/Definitions/RecordTypes.cs") == "engine", "engine file")
    expect(classify("PEMS.Tests/Definitions/RecordTypeTests.cs") == "free", "tests are free")
    expect(classify(DEFS + "form/strategy/objective.json") == "free", "definitions are free")
    expect(classify("docs/how-to/x.md") == "free", "docs are free")
    expect(len(check_files(["PEMS.Web/Controllers/XController.cs"], "")) == 1, "controller refused")
    expect(len(check_files(["PEMS.Web/Controllers/XController.cs"], "owner-exception: SCRUM-1")) == 0, "owner exception")
    expect(len(check_files(["PEMS.Web/Definitions/X.cs"], "")) == 1, "engine needs declaration")
    expect(len(check_files(["PEMS.Web/Definitions/X.cs"], "engine-change: SCRUM-34")) == 0, "declared engine change")
    known = {"form", "page"}
    good = {"kind": "form", "key": "a", "appKey": "m", "version": 1, "title": {"fa": "الف", "en": "A"}, "payload": {"x": {"fa": "ب", "en": "B"}}}
    expect(check_definition("form/m/a.json", json.dumps(good), known, True) == [], "good definition passes")
    no_en = dict(good, payload={"x": {"fa": "ب"}})
    expect(any("no \"en\"" in p for p in check_definition("form/m/a.json", json.dumps(no_en), known, True)), "missing en refused")
    expect(any("path must be" in p for p in check_definition("form/x/a.json", json.dumps(good), known, True)), "wrong path refused")
    expect(any("not a registered" in p for p in check_definition("record-type/m/a.json", json.dumps(dict(good, kind="record-type")), known, True)), "unknown kind refused")
    expect(any("envelope" in p for p in check_definition("form/m/a.json", json.dumps(dict(good, extra=1)), known, True)), "extra envelope property refused")
    unsafe = dict(good, payload={"html": "<script>alert(1)</script>", "u": "https://example.com"})
    expect(len(check_definition("form/m/a.json", json.dumps(unsafe), known, True)) == 2, "script and external address refused")
    expect(check_definition("form/m/a.json", json.dumps(unsafe), known, False) == [], "content checked only for changed files")
    grid = dict(good, payload={"col": {"lg": 4}})
    expect(check_definition("form/m/a.json", json.dumps(grid), known, True) == [], "a breakpoint map of numbers is not a text")
    args = dict(good, payload={"args": {"id": "field:id"}})
    expect(check_definition("form/m/a.json", json.dumps(args), known, True) == [], "operation args are not a text")
    for f in fails:
        print("SELF-TEST FAIL:", f)
    print("self-test:", "ok" if not fails else f"{len(fails)} failure(s)")
    return 1 if fails else 0


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--base", default="origin/main")
    ap.add_argument("--body-file")
    ap.add_argument("--self-test", action="store_true")
    a = ap.parse_args()
    if a.self_test:
        return self_test()
    body = os.environ.get("PR_BODY", "")
    if a.body_file:
        body += "\n" + Path(a.body_file).read_text(encoding="utf-8")
    added, changed = changed_files(a.base)
    problems = check_files(added, body) + check_definitions(changed)
    for p in problems:
        print("MODULE-GUARD:", p)
    print(f"module guard: {len(added)} new file(s), {len(problems)} problem(s)")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
