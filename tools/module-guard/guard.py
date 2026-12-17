#!/usr/bin/env python3
"""Module guard (SCRUM-998, ADR-0017, guideline chapter 10): a module is data, code grows only in engines and the library.

Checks a branch against its base:
  1. module code     - a NEW controller, Razor view outside the library, static script or style outside the library, domain entity,
                       C# seeder or module service fails; an owner exception is the module code lock's approval (LOCK_APPROVAL, an
                       admin's approving review with `lock-exception: SCRUM-n`, SCRUM-1250), never the PR description.
  2. engine/library  - any other NEW code file (.cs .cshtml .razor .js .ts .css .scss) outside tests and tools needs
                       `engine-change: SCRUM-n` (or `library-change: SCRUM-n`) in the PR description: a declaration, not an exception.
     module function - (SCRUM-1318) a NEW file in PEMS.Web/Functions/<Module>/ is a named function of that module, the one place where code
                       may name a module: the folder is a module key in PascalCase (a module/<appKey>/<key>.json exists), every function name
                       in the file starts with that module key, and the PR declares `engine-change: SCRUM-n`. Since 2026-12-16 module_code.py
                       refuses every new file there, every new C# name or call target and more product code outside the engines, compared
                       with the base commit, in its own CI job that runs no code of the PR; its exceptions come only from an admin's
                       approving review, not from the PR text (SCRUM-1250). This guard runs the PR's own copy, so the lock is what binds.
  3. definitions     - every file under PEMS.Persistence/Definitions/System has the ADR-0014 envelope, the path kind/appKey/key.json,
                       a registered kind (tools/module-guard/kinds.txt), fa and en in every translatable text; changed files also carry
                       no script, event handler, inline style or external address.
  4. bilingual       - (SCRUM-1003) the envelope title is a fa/en text; a Persian twin {x}Fa has its English {x} (record-type text fields,
                       list rows; a list of a record type fills both of every twin); a workflow stage has name and nameFa, a transition
                       label and labelFa together; a help article (one, or each of a bundle) has title, summary and body in fa and en.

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
NOT_TEXT_SUFFIXES = ("/args", "/optionsArgs", "/options", "/map", "/match", "/values", "/defaults", "/where", "/tones")   # SCRUM-1026: the same list as FileDefinitionStore.NotText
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
# SCRUM-1318 (W0-1): the home of the named functions (INamedFunction), one folder per module (EngineRegistrations.Functions.cs scans it)
FUNCTION_FILE = re.compile(r"^PEMS\.Web/Functions/(?P<folder>[A-Z][A-Za-z0-9]*)/.+\.cs$")
FUNCTION_NAME = re.compile(r"\bName\s*(?:=>|\{\s*get;\s*\}\s*=)\s*\"(?P<name>[^\"]*)\"")
DECLARE = re.compile(r"(engine-change|library-change)\s*:\s*SCRUM-\d+", re.I)
EXCEPTION = re.compile(r"\block-exception\s*:\s*SCRUM-\d+", re.I)   # read from LOCK_APPROVAL (the lock job's GitHub review), not the PR text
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
    """free | module | function | engine | other (not code)."""
    if match(path, FREE):
        return "free"
    if match(path, MODULE_CODE):
        return "module"
    if FUNCTION_FILE.match(path):
        return "function"
    if Path(path).suffix.lower() in CODE_EXT:
        return "engine"
    return "other"


def kebab(name: str) -> str:
    return re.sub(r"(?<=[a-z0-9])([A-Z])", r"-\1", name).lower()


def module_keys() -> set[str]:
    """The module keys: the module containers on disk (module/<appKey>/<key>.json)."""
    return {p.stem for p in (ROOT / DEFS / "module").glob("*/*.json")}


def check_function(path: str, text: str, modules: set[str]) -> list[str]:
    """SCRUM-1318: a module function file: its folder is a module, and each function it names belongs to that module (`<module>.<slug>`)."""
    module = kebab(FUNCTION_FILE.match(path).group("folder"))
    if module not in modules:
        return [f"{path}: the folder is not a module: '{module}' has no module container (module/<appKey>/{module}.json); "
                "a named function lives in the folder of its module (PascalCase of the module key)."]
    return [f"{path}: the function name '{m.group('name')}' does not start with its module '{module}.' (INamedFunction: the module first)"
            for m in FUNCTION_NAME.finditer(text) if not m.group("name").startswith(module + ".")]


def check_files(added: list[str], body: str, read=None, modules: set[str] | None = None, approval: str | None = None) -> list[str]:
    problems = []
    declared = bool(DECLARE.search(body or ""))   # a declaration only: the module code lock refuses what it must
    excepted = bool(EXCEPTION.search(os.environ.get("LOCK_APPROVAL", "") if approval is None else approval))
    read = read or (lambda p: (ROOT / p).read_text(encoding="utf-8-sig") if (ROOT / p).exists() else "")
    for path in sorted(added):
        c = classify(path)
        if c == "module" and not excepted:
            problems.append(f"{path}: new module code is not allowed (a module is definitions only, guideline 10 section 3). "
                            "Write the definitions, or ask for a generic engine/library change.")
        elif c == "engine" and not declared:
            problems.append(f"{path}: new engine or library code needs `engine-change: SCRUM-n` in the pull request description "
                            "(generic, no module name in the code, guideline 10 section 4).")
        elif c == "function":
            if not declared:
                problems.append(f"{path}: a new module function needs `engine-change: SCRUM-n` in the pull request description "
                                "(guideline 10 section 4a).")
            problems += check_function(path, read(path), module_keys() if modules is None else modules)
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
        # SCRUM-1189: nothing inside a where is a text (an operator object such as {"ne": "Closed"} or {"lt": "$now"})
        if node and not pointer.endswith(NOT_TEXT_SUFFIXES) and "/where/" not in pointer and all(LANG_KEY.match(k) and isinstance(v, str) for k, v in node.items()):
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


def _filled(v) -> bool:
    return isinstance(v, str) and v.strip() != ""


def _is_twin(name) -> bool:
    return isinstance(name, str) and len(name) > 2 and name.endswith("Fa")


def record_twins(payload: dict) -> set[str]:
    """The English names of the Persian twins of a record type: text fields x and xFa."""
    text = {f.get("name") for f in payload.get("fields", []) if isinstance(f, dict) and f.get("type") == "text"}
    return {n[:-2] for n in text if _is_twin(n) and n[:-2] in text}


def check_bilingual(kind: str, payload: dict, bad, twins: dict[str, set[str]]) -> None:
    """SCRUM-1003: texts kept as plain strings come in fa and en (texts written as { fa, en } are checked by check_texts)."""
    if kind == "record-type":
        fields = [f for f in payload.get("fields", []) if isinstance(f, dict)]
        text = {f.get("name") for f in fields if f.get("type") == "text"}
        for i, f in enumerate(fields):
            if f.get("type") == "text" and _is_twin(f.get("name")) and f["name"][:-2] not in text:
                bad(f"/payload/fields/{i}/name", f"'{f['name']}' is the Persian twin of the text field '{f['name'][:-2]}', which is missing")
    elif kind == "reference-data":
        pairs = twins.get(payload.get("recordType") or "", set())
        for i, row in enumerate(payload.get("rows", [])):
            values = row.get("values") if isinstance(row, dict) else None
            if not isinstance(values, dict):
                continue
            for k, v in values.items():
                if _is_twin(k) and not (_filled(v) and _filled(values.get(k[:-2]))):
                    bad(f"/payload/rows/{i}/values/{k}", f"'{k}' and '{k[:-2]}' are the fa and en of one text: both are filled")
            for x in sorted(pairs):
                if _filled(values.get(x)) and not _filled(values.get(x + "Fa")):
                    bad(f"/payload/rows/{i}/values/{x}Fa", f"'{x}' has no Persian '{x}Fa' (fa and en are both required)")
    elif kind == "workflow":
        for i, st in enumerate(payload.get("stages", [])):
            for name in ("name", "nameFa"):
                if isinstance(st, dict) and not _filled(st.get(name)):
                    bad(f"/payload/stages/{i}/{name}", "a stage has name (en) and nameFa (fa)")
        for i, t in enumerate(payload.get("transitions", [])):
            if isinstance(t, dict) and _filled(t.get("label")) != _filled(t.get("labelFa")):
                bad(f"/payload/transitions/{i}/labelFa", "label (en) and labelFa (fa) are given together")
    elif kind == "help-article":
        # SCRUM-1232/1279: a payload is one article or a bundle { category, categoryTitle, ..., articles: [...] } (HelpArticleKind.Articles)
        articles = payload.get("articles")
        if isinstance(articles, list):
            if not isinstance(payload.get("categoryTitle"), dict):
                bad("/payload/categoryTitle", "categoryTitle is a text in fa and en")
            if not articles:
                bad("/payload/articles", "a bundle has at least one article")
            items = []
            for i, a in enumerate(articles):
                if isinstance(a, dict):
                    items.append((f"/payload/articles/{i}", a))
                else:
                    bad(f"/payload/articles/{i}", "an article is an object { code, title, summary, body, ... }")
        else:
            items = [("/payload", payload)]
        for at, article in items:
            for name in ("title", "summary", "body"):
                if not isinstance(article.get(name), dict):
                    bad(f"{at}/{name}", f"{name} is a text in fa and en")


CONTAINERS = {"model", "flow", "screen", "module"}   # SCRUM-1313: the four sectioned kinds (docs/guidelines/14-four-kinds-structure.md)


def old_documents(root: dict) -> list[dict]:
    """SCRUM-1313: the old documents a container of the four kinds holds (tools/unify/convert.py unpack), so their bilingual rules still apply."""
    if root.get("kind") not in CONTAINERS or not isinstance(root.get("payload"), dict):
        return []
    sys.path.insert(0, str(ROOT / "tools" / "unify"))
    try:
        from convert import unpack   # noqa: PLC0415
        return unpack(root)
    except (ImportError, KeyError, TypeError, AttributeError):
        return []   # a container the converter did not make: its sections are checked as texts only
    finally:
        sys.path.pop(0)


def check_definition(rel: str, text: str, known: set[str], content: bool, twins: dict[str, set[str]] | None = None) -> list[str]:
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
    if not isinstance(root.get("title"), dict):
        bad("/title", "title is required as a text in fa and en")
    if not isinstance(root.get("payload"), dict):
        bad("/payload", "payload must be an object")
    for name in root:
        if name not in ENVELOPE:
            bad("/" + name, f'"{name}" is not a property of the envelope')
    check_texts(root, "", bad)
    if isinstance(root.get("payload"), dict):
        check_bilingual(kind, root["payload"], bad, twins or {})
        for old in old_documents(root):   # SCRUM-1313: an old payload inside a section keeps its old kind's rule
            if isinstance(old.get("payload"), dict):
                check_bilingual(old["kind"], old["payload"], lambda p, m, o=old: bad(f"[{o['kind']} {o['key']}]{p}", m), twins or {})
    if content:
        check_unsafe(root.get("payload"), "/payload", bad)
    return out


def check_definitions(changed: set[str]) -> list[str]:
    known = kinds()
    problems = []
    base = ROOT / DEFS
    files = {path.relative_to(base).as_posix(): path.read_text(encoding="utf-8-sig") for path in sorted(base.rglob("*.json"))}
    twins: dict[str, set[str]] = {}
    for rel, text in files.items():
        if rel.startswith(("record-type/", "model/")):
            try:
                doc = json.loads(text)
                for old in [doc] + old_documents(doc):   # SCRUM-1313: a record type now sits in a model container
                    if old.get("kind") == "record-type":
                        twins[old["key"]] = record_twins(old["payload"])
            except (json.JSONDecodeError, KeyError, TypeError, AttributeError):
                pass   # reported by check_definition
    for rel, text in files.items():
        problems += check_definition(rel, text, known, (DEFS + rel) in changed, twins)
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
    # SCRUM-1318: the home of the module functions
    expect(classify("PEMS.Web/Functions/Warehouse/PostInventory.cs") == "function", "a file in a module folder of the home is a module function")
    expect(classify("PEMS.Web/Functions/PartCatalogue/Sub/Retry.cs") == "function", "a file below a module folder is a module function")
    expect(classify("PEMS.Web/Functions/EngineRegistrations.Functions.cs") == "engine", "the home's own scan is engine code")
    expect(classify("PEMS.Web/Definitions/Warehouse/PostInventory.cs") == "engine", "a module folder elsewhere is engine code")
    fn = 'public sealed class PostInventory : INamedFunction { public string Name => "warehouse.post-inventory"; }'
    mods = {"warehouse", "part-catalogue"}
    expect(check_files(["PEMS.Web/Functions/Warehouse/PostInventory.cs"], "engine-change: SCRUM-1318", lambda p: fn, mods) == [], "a declared module function passes")
    expect(any("engine-change" in p for p in check_files(["PEMS.Web/Functions/Warehouse/PostInventory.cs"], "", lambda p: fn, mods)), "an undeclared module function refused")
    expect(any("not a module" in p for p in check_files(["PEMS.Web/Functions/Shop/X.cs"], "engine-change: SCRUM-1", lambda p: fn, mods)), "a folder that is no module refused")
    expect(check_files(["PEMS.Web/Functions/PartCatalogue/Retry.cs"], "engine-change: SCRUM-1", lambda p: 'Name { get; } = "part-catalogue.retry";', mods) == [], "a kebab module from its PascalCase folder")
    expect(any("does not start with its module" in p for p in check_files(["PEMS.Web/Functions/Warehouse/PostInventory.cs"], "engine-change: SCRUM-1", lambda p: fn.replace("warehouse.", "supply."), mods)), "a function named for another module refused")
    expect("supply" in module_keys() and "core" in module_keys(), "the module keys are read from the module containers")
    expect(len(check_files(["PEMS.Web/Controllers/XController.cs"], "", approval="")) == 1, "controller refused")
    expect(len(check_files(["PEMS.Web/Controllers/XController.cs"], "", approval="lock-exception: SCRUM-1")) == 0, "owner exception (the lock job's approval)")
    expect(len(check_files(["PEMS.Web/Controllers/XController.cs"], "owner-exception: SCRUM-1\nlock-exception: SCRUM-1", approval="")) == 1,
           "Y5: an owner exception in the pull request text is ignored")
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
    for name in ("map", "match", "values", "defaults", "where", "tones"):   # SCRUM-1026
        maps = dict(good, payload={"steps": [{name: {"id": "itemId"}}]})
        expect(check_definition("form/m/a.json", json.dumps(maps), known, True) == [], f"a one-key {name} is not a text")
    expect(any("no \"en\"" in p for p in check_definition("form/m/a.json", json.dumps(dict(good, payload={"label": {"fa": "ب"}})), known, True)), "a one-language label is still refused")
    expect(not any("translation" in p for p in check_definition("form/m/a.json", json.dumps(dict(good, payload={"where": {"Status": {"ne": "Closed"}, "Due": {"lt": "$now"}}, "counts": [{"where": {"S": {"eq": "x"}}}]})), known, True)), "an operator object inside a where is not a text (SCRUM-1189)")
    # SCRUM-1003 bilingual rule
    known_all = known | {"record-type", "reference-data", "workflow", "help-article"}
    expect(any("/title" in p for p in check_definition("form/m/a.json", json.dumps(dict(good, title="A")), known, True)), "a one-language title refused")
    rt = dict(good, kind="record-type", payload={"fields": [{"name": "titleFa", "type": "text", "title": {"fa": "ع", "en": "T"}}]})
    expect(any("twin" in p for p in check_definition("record-type/m/a.json", json.dumps(rt), known_all, True)), "a Persian twin without its English field refused")
    # SCRUM-1313: the bilingual rules of an old payload still apply inside a container of the four kinds
    known4 = known | {"model", "flow"}
    rt_in_model = dict(good, kind="model", key="m.a", payload={"model": {"module": "m", "slug": "a", "origin": {"kind": "record-type", "key": "m-a", "props": ["fields"]}},
                                                              "fields": [{"name": "titleFa", "type": "text"}]})
    expect(any("[record-type m-a]" in p and "twin" in p for p in check_definition("model/m/m.a.json", json.dumps(rt_in_model), known4, True)), "a record type in a model container keeps its twin rule")
    wf_in_flow = dict(good, kind="flow", key="m.w", payload={"flow": {"name": "W", "origin": {"kind": "workflow", "key": "m-w", "props": ["name", "stages", "transitions"]}},
                                                            "statuses": [{"key": "s", "name": "S"}], "transitions": []})
    expect(any("[workflow m-w]" in p and "nameFa" in p for p in check_definition("flow/m/m.w.json", json.dumps(wf_in_flow), known4, True)), "a workflow in a flow container keeps its stage rule")
    rows = lambda values: dict(good, kind="reference-data", payload={"list": "x", "recordType": "m-cat", "owner": "platform", "rows": [{"key": "A", "values": values}]})
    tw = {"m-cat": {"title"}}
    expect(check_definition("reference-data/m/a.json", json.dumps(rows({"title": "Hand", "titleFa": "دستی"})), known_all, True, tw) == [], "a row with both languages passes")
    expect(any("titleFa" in p for p in check_definition("reference-data/m/a.json", json.dumps(rows({"title": "Hand"})), known_all, True, tw)), "a row without the Persian twin refused")
    expect(any("both are filled" in p for p in check_definition("reference-data/m/a.json", json.dumps(rows({"nameFa": "دستی"})), known_all, True)), "a Persian value without English refused")
    wf = dict(good, kind="workflow", payload={"stages": [{"key": "a", "name": "A"}], "transitions": [{"label": "Go"}]})
    expect(len(check_definition("workflow/m/a.json", json.dumps(wf), known_all, True)) == 2, "stage nameFa and transition labelFa refused")
    ha = dict(good, kind="help-article", payload={"title": {"fa": "ع", "en": "T"}, "summary": "only one language", "body": {"fa": "ب", "en": "B"}})
    expect(any("/summary" in p for p in check_definition("help-article/m/a.json", json.dumps(ha), known_all, True)), "a help text in one language refused")
    art = {"code": "a", "title": {"fa": "ع", "en": "T"}, "summary": {"fa": "خ", "en": "S"}, "body": {"fa": "ب", "en": "B"}}
    bundle = lambda *arts: dict(good, kind="help-article", payload={"category": "c", "categoryTitle": {"fa": "د", "en": "C"}, "articles": list(arts)})
    expect(check_definition("help-article/m/a.json", json.dumps(bundle(art)), known_all, True) == [], "a bundle of bilingual help articles passes (SCRUM-1232)")
    expect(any("/articles/1/body" in p for p in check_definition("help-article/m/a.json", json.dumps(bundle(art, dict(art, body="only one language"))), known_all, True)), "a bundled help text in one language refused")
    expect(any(p.endswith("/payload/articles: a bundle has at least one article") for p in check_definition("help-article/m/a.json", json.dumps(bundle()), known_all, True)), "an empty bundle of help articles refused")
    expect(any("/payload/articles/1:" in p for p in check_definition("help-article/m/a.json", json.dumps(bundle(art, "not an article")), known_all, True)), "a bundle entry that is not an article object refused")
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
