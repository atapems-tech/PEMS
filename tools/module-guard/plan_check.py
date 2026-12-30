#!/usr/bin/env python3
"""Plan check (SCRUM-1250, owner 2026-12-17): run it at the START of a module task, before any code.

It reads what the task needs and answers, per need, with the pattern-based way (patterns.json, the same table the module code lock
teaches from): "fits: use <engine input>" or "needs engine extension: add a generic input to <engine>, allowed". It never answers
"write module C#": module code is what module_code.py refuses.

Input:
  a plan file, markdown or text: one need per bullet or line; a heading or a 'pages:' / 'forms:' / 'lists:' / 'actions:' / 'rules:' /
      'calcs:' / 'files:' / 'imports:' / 'notifications:' prefix gives the category
  a plan file, JSON: ["need", ...] or {"needs": [...]} or {"pages": [...], "forms": [...], ...} (items are strings or {"need": ...})
  '-' reads the plan from stdin;  --need "text" (repeatable) for one need
  a module key (or --module KEY): reads the module's C# operations and named functions in PEMS.Web/Functions/<Module>, the contracts
      they implement and the definitions that call them, and proposes the pattern for each operation

Offline, standard library only, no build. Usage:
  python tools/module-guard/plan_check.py plan.md
  python tools/module-guard/plan_check.py moc
  python tools/module-guard/plan_check.py --self-test
"""
from __future__ import annotations

import argparse
import json
import re
import subprocess
import sys
import tempfile
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import module_code as mc   # noqa: E402  words_of, pick, load_patterns: one table for the lock and the plan

DEFS = mc.DEFS
HOME = mc.HOME
EXTEND_WORDS = {"extend", "extension", "missing", "unsupported", "cannot", "new input", "not supported", "no input", "lacks"}
OP = re.compile(r"PemsOperation(?:Attribute)?\s*\(\s*\"(\w+)\"\s*,\s*\"(\w+)\"")
NAME = re.compile(r"\b(?:Name|Key)\s*(?:=>|\{\s*get;\s*\}\s*=)\s*\"([^\"]+)\"")
CLASS = re.compile(r"\b(?:class|record)\s+(\w+)[^{;]*?(?::\s*([^{]+))?\{")
IFACE_HINT = {"INamedQuery": "list", "IImportStep": "import", "IRowGrantSource": "access", "INamedDownload": "files",
              "IGridDataProvider": "list", "IDataSourceProvider": "list", "IActionHandler": "write"}


def advise(need: str, category: str | None, patterns: dict) -> str:
    """One answer for one need: fits (an engine input) or engine extension (allowed); never module C#."""
    hint = patterns.get("categories", {}).get((category or "").lower())
    words = mc.words_of(need)
    p = mc.pick(patterns, words, hint)
    text = need.lower()
    unknown = mc.pick(patterns, words).get("id") == patterns["fallback"]["id"]   # the category alone does not make a need fit
    if unknown or any(w in text for w in EXTEND_WORDS):
        engine = (p if not unknown else next((x for x in patterns["patterns"] if x["id"] == hint), patterns["fallback"])).get("engine")
        return (f"needs engine extension: add a generic, optional input for '{need}' to {engine} (named for what it controls, default = "
                f"today's behaviour), then set it in the definition; allowed, no approval ({patterns['fallback']['guideline']})")
    return f"fits: use {p['use']} (example {p['example']}; {p['guideline']}). Missing an input? Extend {p['engine']} generically: allowed"


def parse_plan(text: str) -> list[tuple[str, str | None]]:
    """[(need, category)] from markdown, text or JSON."""
    try:
        data = json.loads(text)
    except ValueError:
        data = None
    out: list[tuple[str, str | None]] = []

    def item(x, cat):
        need = x if isinstance(x, str) else (x.get("need") or x.get("name") or json.dumps(x, ensure_ascii=False)) if isinstance(x, dict) else str(x)
        out.append((need.strip(), cat))

    if isinstance(data, list):
        for x in data:
            item(x, None)
    elif isinstance(data, dict):
        for cat, items in data.items():
            for x in (items if isinstance(items, list) else [items]):
                item(x, None if cat == "needs" else cat)
    else:
        cat = None
        for line in text.splitlines():
            s = line.strip()
            if not s:
                continue
            if s.startswith("#"):
                cat = s.lstrip("#").strip().rstrip(":").lower()
                continue
            s = re.sub(r"^(?:[-*+]|\d+[.)])\s+", "", s)
            m = re.match(r"([A-Za-z]+)\s*:\s*(.*)$", s)
            if m and m.group(1).lower() in {"pages", "page", "forms", "form", "lists", "list", "actions", "action", "rules", "rule", "calcs",
                                            "calc", "files", "file", "imports", "import", "notifications", "notification", "flows", "flow",
                                            "access", "numbering", "dashboards", "screens", "reports", "prints"}:
                if m.group(2).strip():
                    out.append((m.group(2).strip(), m.group(1).lower()))
                else:
                    cat = m.group(1).lower()
                continue
            out.append((s, cat))
    return [(n, c) for n, c in out if n]


def pascal(key: str) -> str:
    return "".join(p[:1].upper() + p[1:] for p in key.split("-"))


def module_report(root: Path, key: str, patterns: dict) -> list[str]:
    """The operations and named functions of one module, who calls them, and the pattern for each."""
    folder = root / HOME / pascal(key)
    files = sorted(folder.rglob("*.cs")) if folder.is_dir() else []
    texts = {f.relative_to(root).as_posix(): f.read_text(encoding="utf-8-sig", errors="replace") for f in files}
    ops: dict[str, tuple[str, str]] = {}   # "Model.Action" -> (file, member)
    names: dict[str, str] = {}
    name_hint: dict[str, str] = {}   # a name -> the pattern its interface suggests
    contracts: set[str] = set()
    for rel, text in texts.items():
        for m in OP.finditer(text):
            member = re.search(r"\b(\w+)\s*(?:<[^()]*>)?\s*\(", text[m.end():m.end() + 400].split("]", 1)[-1])
            ops[f"{m.group(1)}.{m.group(2)}"] = (rel, member.group(1) if member else "?")
        for m in CLASS.finditer(text):
            contracts.update(b.strip().split("<")[0].split(".")[-1] for b in (m.group(2) or "").split(",") if b.strip().startswith("I"))
        classes = list(CLASS.finditer(text))
        for m in NAME.finditer(text):
            names[m.group(1)] = rel
            owner = next((c for c in reversed(classes) if c.start() < m.start()), None)
            bases = {b.strip().split("<")[0].split(".")[-1] for b in ((owner.group(2) or "") if owner else "").split(",")}
            hint = next((IFACE_HINT[b] for b in bases if b in IFACE_HINT), None)
            if hint:
                name_hint[m.group(1)] = hint
    if contracts:   # the contracts the module's classes implement: their operations belong to the module
        for f in (root / "PEMS.Application").rglob("*.cs"):
            text = f.read_text(encoding="utf-8-sig", errors="replace")
            for c in contracts:
                if re.search(rf"\binterface\s+{re.escape(c)}\b", text):   # a base written with arguments (IFoo(x)) is no pattern
                    for m in OP.finditer(text):
                        member = re.search(r"\b(\w+)\s*(?:<[^()]*>)?\s*\(", text[m.end():m.end() + 400].split("]", 1)[-1])
                        impl = next((r for r, t in texts.items() if member and member.group(1) in t), f.relative_to(root).as_posix())
                        ops.setdefault(f"{m.group(1)}.{m.group(2)}", (impl, member.group(1) if member else "?"))
    callers: dict[str, list[str]] = {}

    def walk(node, rel, call):
        if isinstance(node, dict):
            call = (f"handler {node['handler']}" if isinstance(node.get("handler"), str) else
                    f"provider {node['provider']}" if isinstance(node.get("provider"), str) else call)
            if (service := mc.service_of(node)) and isinstance(node.get("action"), str):
                callers.setdefault(f"{service}.{node['action']}", []).append(f"{rel} ({call or 'call'})")
            for k, v in node.items():
                if isinstance(v, str) and v in names and k in mc.KEYS:
                    callers.setdefault(v, []).append(f"{rel} ({k})")
                if k not in mc.SKIP:
                    walk(v, rel, call)
        elif isinstance(node, list):
            for v in node:
                walk(v, rel, call)

    for f in sorted((root / DEFS).rglob("*.json")):
        try:
            walk(json.loads(f.read_text(encoding="utf-8-sig")), f.relative_to(root / DEFS).as_posix(), None)
        except ValueError:
            pass
    lines = sum(t.count("\n") for t in texts.values())
    out = [f"module {key}: {len(ops)} C# operations and {len(names)} named functions/queries in {HOME}/{pascal(key)} "
           f"({len(files)} files, {lines} lines). Each becomes a part of a definition; then delete it and its caller."]
    models = sorted(p.name for p in (root / DEFS / "model").glob(f"*/{key}.*.json"))
    flows = [m for m in models for p in (root / DEFS / "model").glob(f"*/{m}") if '"workflows"' in p.read_text(encoding="utf-8")]
    if models:
        out.append(f"definitions: {len(models)} model(s) ({', '.join(models[:6])}{' ...' if len(models) > 6 else ''}), {len(flows)} with a workflow. "
                   "Put each piece below into them.")
    else:
        out.append(f"no model definition yet: the first step is the model ({DEFS}/model/core/{key}.<entity>.json: fields, list, form, "
                   "actions, rules; guideline 14 section 2), then its workflow (section workflows of the same file, section 3). Every piece below goes there.")
    other = other_code(root, key)
    if other:
        total = sum(n for _, n in other)
        out.append(f"other {key} code outside {HOME} ({len(other)} files, {total} lines; module places, they only shrink: move each "
                   "behaviour into the definitions, then delete the code):")
        by_folder: dict[str, list[str]] = {}
        for rel, n in other:
            by_folder.setdefault("/".join(rel.split("/")[:-1]), []).append(f"{rel.rsplit('/', 1)[-1]} ({n})")
        for f, items in sorted(by_folder.items()):
            out.append(f"    {f}: {', '.join(items[:8])}{' ...' if len(items) > 8 else ''}")
    for op in sorted(ops):
        rel, member = ops[op]
        calls = callers.get(op, [])
        kind = calls[0].rsplit("(", 1)[-1].rstrip(")").replace(" ", ":") if calls else None
        p = mc.pick(patterns, mc.words_of(op.split(".", 1)[1]) + mc.words_of(member), kind)
        out.append(f"- {op} ({member}, {rel})")
        out.append(f"    called by: {', '.join(calls[:4]) + (' ...' if len(calls) > 4 else '') if calls else 'no definition (dead? delete it)'}")
        out.append(f"    {advise_pattern(p, patterns)}")
    for name in sorted(names):
        calls = callers.get(name, [])
        hint = f"key:{calls[0].rsplit('(', 1)[-1].rstrip(')')}" if calls else name_hint.get(name)
        p = mc.pick(patterns, mc.words_of(name.split(".", 1)[-1]), hint)
        out.append(f"- named {name} ({names[name]})")
        out.append(f"    called by: {', '.join(calls[:4]) if calls else 'no definition (dead? delete it)'}")
        out.append(f"    {advise_pattern(p, patterns)}")
    out.append("Never add module C#: no new file in PEMS.Web/Functions, no new [PemsOperation], no module service. "
               "When an engine lacks an input, extend it generically (allowed, no approval).")
    return out


def other_code(root: Path, key: str) -> list[tuple[str, int]]:
    """[(path, lines)] of the product code outside the module home that is named for the module (module_code.named_module)."""
    try:
        paths = subprocess.run(["git", "-C", str(root), "ls-files"], capture_output=True, text=True, check=True).stdout.splitlines()
    except (subprocess.CalledProcessError, OSError):
        paths = [p.relative_to(root).as_posix() for p in root.rglob("*") if p.is_file()]
    out = []
    for rel in paths:
        if (rel.startswith(HOME + "/") or not mc.is_product(rel) or Path(rel).suffix.lower() not in mc.SIZE_EXT or "/wwwroot/lib/" in rel
                or (mc.open_row(rel) and not mc.open_row(rel)[0].startswith("*/") and not rel.startswith("PEMS.Domain/"))):
            continue
        if mc.named_module(rel, {key}) == key and (root / rel).is_file():
            out.append((rel, (root / rel).read_text(encoding="utf-8-sig", errors="replace").count("\n")))
    return out


def advise_pattern(p: dict, patterns: dict) -> str:
    if p.get("id") == patterns["fallback"]["id"]:
        return f"needs engine extension: add a generic, optional input to the closest engine ({p['engine']}); allowed, no approval ({p['guideline']})"
    return f"fits ({p['id']}): use {p['use']} (example {p['example']}; {p['guideline']}). Missing an input? Extend {p['engine']} generically: allowed"


def module_keys(root: Path) -> set[str]:
    return {f.stem for f in (root / DEFS / "module").glob("*/*.json")}


def self_test() -> int:
    patterns = mc.load_patterns()
    fails = []

    def expect(ok: bool, what: str) -> None:
        if not ok:
            fails.append(what)

    md = "# Forms\n- request form with title and reason\n## Rules\n- risk level must be Low, Medium or High\ncalcs: total cost of the lines\n" \
         "- approve or reject the change by the manager\nfiles: upload drawings\nnotifications: email the owner when overdue\n- quantum teleport xyz\n"
    needs = parse_plan(md)
    expect(len(needs) == 7 and needs[0] == ("request form with title and reason", "forms") and needs[2][1] == "calcs", "markdown plan with categories")
    answers = [advise(n, c, patterns) for n, c in needs]
    expect("(example" in answers[0] and "form" in answers[0], "a form need fits the model form")
    expect("rules" in answers[1] or "validation" in answers[1], "a rule need fits the model rules")
    expect("formula" in answers[2] or "rollup" in answers[2], "a calculation fits a computed field")
    expect("flow" in answers[3], "an approval fits the flow")
    expect("file" in answers[4], "an upload fits the file field")
    expect("notify" in answers[5], "a notification fits a flow effect")
    expect(answers[6].startswith("needs engine extension") and "allowed" in answers[6], "an unknown need is an engine extension, allowed")
    expect(not any("module C#" in a and "write" in a.lower() for a in answers), "never 'write module C#'")
    expect(advise("show a progress bar column, not supported yet", "lists", patterns).startswith("needs engine extension"), "a missing input is an extension")
    expect("pdf" in advise("export the ITP as a PDF", None, patterns), "an export to PDF is print")
    expect("flow" in advise("block closing an NCR while a corrective action is open", None, patterns), "closing -> close: a flow guard")
    expect("screen definition" in advise("a Gantt chart of the ITP hold points", None, patterns), "a Gantt chart is a screen")
    expect("rank" in advise("let users reorder the backlog", None, patterns), "reordering is the rank engine")
    expect(len(parse_plan(json.dumps({"pages": ["dashboard of open changes"], "needs": ["number each request"]}))) == 2, "JSON plan with categories")
    expect(len(parse_plan(json.dumps(["a", {"need": "b"}]))) == 2, "JSON list plan")
    expect(pascal("part-catalogue") == "PartCatalogue", "module folder names")
    with tempfile.TemporaryDirectory() as d:
        root = Path(d)
        files = {
            f"{HOME}/Shop/Orders.cs": 'namespace PEMS.Web.Functions.Shop;\npublic class Orders : IShopOps\n{\n    [PemsOperation("ShopPage", "List")]\n'
                                      "    public int ListAsync() => 1;\n    public int ApproveAsync() => 2;\n}\n"
                                      'public sealed class Tags : INamedQuery { public string Name => "shop.tags"; }\n',
            "PEMS.Application/Interfaces/IShopOps.cs": 'public interface IShopOps\n{\n    [PemsOperation("Shop", "Approve")]\n    int ApproveAsync();\n}\n',
            f"{DEFS}/module/core/shop.json": "{}",
            "PEMS.Persistence/Seed/ShopSeeder.cs": "public class ShopSeeder { }\n",
            f"{DEFS}/screen/core/shop.list.json": json.dumps({"payload": {"sources": {"a": {"provider": "operation", "parameters": {"service": "ShopPage", "action": "List"}}},
                                                                          "actions": {"b": {"handler": "operation.invoke", "parameters": {"service": "Shop", "action": "Approve"}}},
                                                                          "c": {"provider": "computed", "parameters": {"query": "shop.tags"}}}}),
        }
        for rel, text in files.items():
            Path(d, rel).parent.mkdir(parents=True, exist_ok=True)
            Path(d, rel).write_text(text, encoding="utf-8")
        report = "\n".join(module_report(root, "shop", patterns))
        expect("ShopPage.List" in report and "provider operation" in report and "(list)" in report, "module mode: a list operation and its caller")
        expect("Shop.Approve" in report and "handler operation.invoke" in report and "(flow)" in report, "module mode: the contract's operation is the flow")
        expect("named shop.tags" in report and "query" in report, "module mode: a named query and its caller")
        expect(re.search(r"named shop\.tags[^\n]*\n[^\n]*\n\s+fits \(list\)", report) is not None, "module mode: the caller's key (query) is the hint")
        expect("ShopSeeder.cs" in report and "other shop code" in report, "module mode: the module's code outside the home is listed")
        expect("no model definition yet" in report, "module mode: no model definition yet is said first")
        expect("shop" in module_keys(root), "module keys from the module containers")
    repo = Path(__file__).resolve().parents[2]
    missing = [p["example"] for p in patterns["patterns"] + [patterns["fallback"]] if not (repo / p["example"]).exists()]
    expect(not missing or not (repo / DEFS).is_dir(), f"every example of patterns.json exists: {missing}")
    for f in fails:
        print("SELF-TEST FAIL:", f)
    print("self-test:", "ok" if not fails else f"{len(fails)} failure(s)")
    return 1 if fails else 0


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("plan", nargs="?", help="a plan file (markdown, text or JSON), '-' for stdin, or a module key")
    ap.add_argument("--module", help="a module key: propose the pattern for each of its C# operations")
    ap.add_argument("--need", action="append", default=[], help="one need (repeatable)")
    ap.add_argument("--repo", help="the repository folder; the current one when not given")
    ap.add_argument("--self-test", action="store_true")
    a = ap.parse_args()
    if a.self_test:
        return self_test()
    try:
        root = Path(a.repo or subprocess.run(["git", "rev-parse", "--show-toplevel"], capture_output=True, text=True, check=True).stdout.strip())
    except (subprocess.CalledProcessError, OSError):
        root = Path(__file__).resolve().parents[2]
    patterns = mc.load_patterns()
    module = a.module or (a.plan if a.plan and a.plan != "-" and not Path(a.plan).is_file() and a.plan in module_keys(root) else None)
    if module:
        print("\n".join(module_report(root, module, patterns)))
        return 0
    needs = [(n, None) for n in a.need]
    if a.plan == "-":
        needs += parse_plan(sys.stdin.read())
    elif a.plan:
        if not Path(a.plan).is_file():
            print(f"plan check: '{a.plan}' is neither a file nor a module key ({', '.join(sorted(module_keys(root)))})")
            return 2
        needs += parse_plan(Path(a.plan).read_text(encoding="utf-8-sig"))
    if not needs:
        ap.print_help()
        return 2
    for need, cat in needs:
        print(f"- {need}" + (f"  [{cat}]" if cat else ""))
        print(f"    {advise(need, cat, patterns)}")
    print("Follow the pattern. If it says engine extension, extend that engine generically (allowed, no approval). Never add module C#.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
