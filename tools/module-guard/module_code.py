#!/usr/bin/env python3
"""Module code lock (SCRUM-1250, owner decision 2026-12-16, guideline 10 sections 0.2a and 4a): module C# and the calls to it only go down.

A pull request is compared with its BASE COMMIT, never with a file in the pull request. In CI the base commit's own copy of this
script runs, so a pull request cannot loosen the lock it is checked by. Base and head are compared in three ways:

  names - a NEW name is refused, a removed one is fine:
          operations     [PemsOperation("Model", "Action")] pairs anywhere in the repository (any namespace prefix)
          named          the Name of every class that implements a named interface (NAMED), directly or through a base class
          named-classes  those classes
          targets        every C# target the shipped definitions call: each {model, action} pair and each KEY below
          files          the files of the module home PEMS.Web/Functions (a new file there is refused)
          misplaced      a file of namespace PEMS.Web.Functions.<M> outside PEMS.Web/Functions/<M>/
  size  - per module code place (Functions/<M> by namespace or folder, the FOLDERS, the files that implement or declare
          [PemsOperation] interfaces): code characters (no whitespace, no comments) and code lines only go down
  calls - per kind of call in the definitions (handler, provider, kind, each KEY, model/action pairs): only go down

Exceptions are read from GitHub, never from the pull request text. LOCK_APPROVAL (set by --approval in CI) is
`lock-exception: SCRUM-n` (everything passes) or `bug-fix: SCRUM-n` (FIX_LINES code lines more in total, never a new name).
--approval accepts only the latest review of a repository admin: APPROVED, on the head commit, with that line in its body.

Standard library only. Usage:
  python tools/module-guard/module_code.py --base origin/main [--head REV] [--report]   compare (head: the working tree by default)
  python tools/module-guard/module_code.py --snapshot [--head REV]                      print the counts as JSON
  python tools/module-guard/module_code.py --approval        CI: print the owner's approval (env GITHUB_REPOSITORY, PR_NUMBER, HEAD_SHA, GH_TOKEN)
  python tools/module-guard/module_code.py --self-test | --lock-version
"""
from __future__ import annotations

import argparse
import json
import os
import re
import subprocess
import sys
import tempfile
from collections import Counter
from pathlib import Path

LOCK_VERSION = 2   # 2: compare with the base commit. The CI step uses the head copy only when the base copy has no --lock-version.

HOME = "PEMS.Web/Functions"
DEFS = "PEMS.Persistence/Definitions/System"
TESTS = ("PEMS.Tests/", "PEMS.UI.Tests/", "PEMS.UI.Tests.ExtensionPack/")   # not module code: no named classes or implementers counted there
FOLDERS = ("PEMS.Web/Services", "PEMS.Persistence/Servises", "PEMS.Web/Controllers", "PEMS.Web/Views", "PEMS.Web/wwwroot/js")
CODE_EXT = {".cs", ".cshtml", ".razor", ".js", ".mjs", ".ts", ".tsx", ".css", ".scss", ".html", ".json"}
# Engines are not capped: PEMS.Web/Definitions, PEMS.Application/Definitions, PEMS.UI and the rest are not in FOLDERS.

NAMED = {"INamedFunction", "INamedQuery", "INamedDownload", "IImportStep", "IRowGrantSource"}   # each looked up by Name through GetServices<...>()

# Where a shipped definition names C# (string values; each {model, action} pair anywhere is a target as well).
# key: (the parent key it must sit under, or None for any; who reads it)
KEYS = {
    "function": (None, "a named function: flow effect {kind: call}, status owner, vote participants (ModelWorkflowRuntime); action function.call (FunctionCallAction)"),
    "check": (None, "the check function of a transition (ModelWorkflowRuntime CheckFunction)"),
    "query": (None, "a named query: computed and computed-options sources, form load.query (FormHostController), pdf datasets (FileHostController)"),
    "parse": ("hooks", "the import step that reads the rows (StagedImportActions hooks.parse)"),
    "validate": (None, "the import step that checks the rows (StagedImportActions hooks.validate); as an object it holds a model/action pair"),
    "commit": ("hooks", "the import step run on commit (StagedImportActions hooks.commit)"),
    "hook": (None, "a single named hook"),
    "operation": (None, "an operation named in one string"),
    "source": ("grant", "a row grant source (RecordRowAccess grant.source, IRowGrantSource)"),
}
SKIP = {"args", "legacy"}   # argument values (field:x, param:x) and old-name maps are not targets
CALLS = {   # counted per kind of call (only down)
    "handler": {"operation.invoke", "function.call"},
    "provider": {"operation", "operation-options", "operation-file", "computed", "computed-options"},
    "kind": {"call"},
}
FIX_LINES = 50                 # a bug-fix approval: code lines more, in total for the pull request
FIX_CHARS = FIX_LINES * 60     # and the code characters of those lines
MARK = re.compile(r"\b(lock-exception|bug-fix)\s*:\s*(SCRUM-\d+)", re.I)

# ---- reading code: comments and string contents ----
_CS = r'"""[\s\S]*?"""|\$?@\$?"(?:[^"]|"")*"|\$?"(?:[^"\\\n]|\\.)*"|\'(?:[^\'\\\n]|\\.)*\''
_TOKENS = {
    ".cs": re.compile(_CS + r"|//[^\n]*|/\*[\s\S]*?\*/"),
    ".js": re.compile(r'`(?:[^`\\]|\\.)*`|"(?:[^"\\\n]|\\.)*"|\'(?:[^\'\\\n]|\\.)*\'|//[^\n]*|/\*[\s\S]*?\*/'),
    ".cshtml": re.compile(r"@\*[\s\S]*?\*@|<!--[\s\S]*?-->|" + _CS + r"|//[^\n]*|/\*[\s\S]*?\*/"),
    ".css": re.compile(r'"(?:[^"\\\n]|\\.)*"|\'(?:[^\'\\\n]|\\.)*\'|/\*[\s\S]*?\*/'),
    ".html": re.compile(r"<!--[\s\S]*?-->"),
}
for _a, _b in ((".mjs", ".js"), (".ts", ".js"), (".tsx", ".js"), (".razor", ".cshtml"), (".scss", ".css")):
    _TOKENS[_a] = _TOKENS[_b]
_NOT_NL = re.compile(r"[^\n]")


def _blank(s: str) -> str:
    return _NOT_NL.sub(" ", s) if "\n" in s else " " * len(s)


def strip(text: str, ext: str, mask: bool = True) -> tuple[str, str]:
    """(without comments, without comments and string contents); both keep every position. mask False: the second is not made."""
    tok = _TOKENS.get(ext)
    if not tok:
        return text, text
    nc, mk, last = [], [], 0
    for m in tok.finditer(text):
        s, start = m.group(0), m.start()
        between = text[last:start]
        last = m.end()
        if s.startswith(("//", "/*", "@*", "<!--")):
            blank = _blank(s)
            nc += (between, blank)
            if mask:
                mk += (between, blank)
        else:
            nc += (between, s)
            if mask:
                mk += (between, s[0] + _blank(s[1:-1]) + s[-1] if len(s) > 1 else s)
    nc.append(text[last:])
    mk.append(text[last:])
    return "".join(nc), "".join(mk) if mask else ""


def size(text: str) -> tuple[int, int]:
    """(code characters without whitespace, code lines) of a text without comments."""
    return len(re.sub(r"\s+", "", text)), sum(1 for line in text.splitlines() if line.strip())


DECL = re.compile(r"\b(class|interface|struct|record(?:\s+(?:class|struct))?)\s+([A-Za-z_]\w*)")
_LEAD = re.compile(r"(?:^|[;{}\]]|\b(?:public|private|protected|internal|static|sealed|abstract|partial|readonly|file|unsafe|new|ref))\s*$")


def types_in(masked: str) -> list[tuple[str, str, set[str], int, int]]:
    """(kind, name, base names, body start, body end) of every type declared in C# without comments and string contents."""
    close, stack = {}, []
    for b in re.finditer(r"[{}]", masked):
        if b.group(0) == "{":
            stack.append(b.start())
        elif stack:
            close[stack.pop()] = b.start()
    found = []
    for m in DECL.finditer(masked):
        if m.group(2) in {"where", "new", "with"} or not _LEAD.search(masked[max(0, m.start() - 40):m.start()]):
            continue
        brace, semi = masked.find("{", m.end()), masked.find(";", m.end())
        if brace < 0 or 0 <= semi < brace:
            start = end = semi if semi >= 0 else m.end()
        else:
            start, end = brace, close.get(brace, len(masked))
        head = masked[m.end():start]
        for pat in (r"<[^<>]*>", r"\([^()]*\)"):
            while re.search(pat, head):
                head = re.sub(pat, "", head)
        bases = set()
        if ":" in head:
            bases = {b.strip().split(".")[-1] for b in re.split(r"\bwhere\b", head.split(":", 1)[1])[0].split(",") if b.strip()}
        found.append((m.group(1).split()[0], m.group(2), bases, start, end))
    return found


_HEADER = re.compile(r"\s+([A-Za-z_]\w*)(?:\s*(?:<[^{;:]*>)?\s*(?:\([^{;]*?\))?\s*:([^{;]*))?")
OPERATION = re.compile(r'\bPemsOperation(?:Attribute)?\s*\(\s*"([^"]*)"\s*,\s*"([^"]*)"')
NAME = re.compile(r'\bName\s*(?:=>|\{\s*get\s*;\s*\}\s*=|\{\s*get\s*\{\s*return|\{\s*get\s*=>)\s*("(?:[^"\\]|\\.)*"|[\w.]+)')

# ---- reading a tree: the working tree or a commit ----


def relevant(rel: str) -> bool:
    parts = rel.split("/")
    if (len(parts) > 1 and parts[1] in {"bin", "obj"}) or "node_modules" in parts or parts[0] == ".git":
        return False   # only the project-level bin/obj: a nested obj inside PEMS.Web/Functions is compiled, so it is counted
    ext = os.path.splitext(rel)[1].lower()
    if ext == ".cs":
        return True
    if ext == ".json" and rel.startswith(DEFS + "/"):
        return True
    return ext in CODE_EXT and any(rel.startswith(f + "/") for f in FOLDERS + (HOME,))


def git(root: Path, *args: str, data: bytes | None = None) -> bytes:
    return subprocess.run(["git", "-C", str(root), *args], input=data, capture_output=True, check=True).stdout


def read_tree(root: Path, rev: str | None) -> dict[str, str]:
    """{path: text} of the relevant files: of the working tree (rev None) or of a commit (git cat-file, nothing is checked out)."""
    files: dict[str, str] = {}
    if rev is None:
        try:   # tracked and new files, not the ignored ones (build output)
            paths = [p for p in git(root, "ls-files", "-z", "-co", "--exclude-standard").decode("utf-8", "replace").split("\0") if p]
        except (subprocess.CalledProcessError, OSError):
            paths = [Path(d, n).relative_to(root).as_posix() for d, _, names in os.walk(root) for n in names]
        for rel in paths:
            if relevant(rel) and Path(root, rel).is_file():
                files[rel] = Path(root, rel).read_bytes().decode("utf-8-sig", "replace")
        return files
    listing = [e.split("\t", 1) for e in git(root, "ls-tree", "-r", "-z", rev).decode("utf-8", "replace").split("\0") if e]
    wanted = [(meta.split()[2], path) for meta, path in listing if meta.split()[1] == "blob" and relevant(path)]
    out = git(root, "cat-file", "--batch", data="".join(sha + "\n" for sha, _ in wanted).encode())
    pos = 0
    for _, path in wanted:
        nl = out.index(b"\n", pos)
        n = int(out[pos:nl].split()[2])
        files[path] = out[nl + 1:nl + 1 + n].decode("utf-8-sig", "replace")
        pos = nl + 1 + n + 1
    return files


# ---- the snapshot of a tree ----


def targets_in(node, found: set, calls: Counter, parent: str = "") -> None:
    if isinstance(node, dict):
        if isinstance(node.get("model"), str) and isinstance(node.get("action"), str):
            found.add(f"operation {node['model']}/{node['action']}")
            calls["model/action"] += 1
        for prop, names in CALLS.items():
            if isinstance(node.get(prop), str) and node[prop] in names:
                calls[f"{prop}:{node[prop]}"] += 1
        for k, v in node.items():
            if k in KEYS and isinstance(v, str) and KEYS[k][0] in (None, parent):
                found.add(f"{k} {v}")
                calls[f"key:{k}"] += 1
            if k not in SKIP:
                targets_in(v, found, calls, k)
    elif isinstance(node, list):
        for v in node:
            targets_in(v, found, calls, parent)


def snapshot(files: dict[str, str]) -> dict:
    ops, named, named_classes, targets, home, misplaced = set(), set(), set(), set(), set(), set()
    sizes: dict[str, list[int]] = {}
    calls: Counter = Counter()
    cs = {rel: text for rel, text in files.items() if rel.endswith(".cs")}
    product = [rel for rel in cs if not rel.startswith(TESTS)]
    stripped: dict[str, tuple[str, str]] = {}
    typed: dict[str, list] = {}

    def nc(rel: str) -> str:   # read each file once, and only when a raw-text test says it may matter (125 MB of C#)
        if rel not in stripped:
            stripped[rel] = strip(files[rel], os.path.splitext(rel)[1].lower(), rel in cs)
        return stripped[rel][0]

    def decls(rel: str) -> list:
        if rel not in typed:
            nc(rel)
            typed[rel] = types_in(stripped[rel][1])
        return typed[rel]

    quick: dict[str, tuple[set[str], set[str]]] = {}

    def quick_types(rel: str) -> tuple[set[str], set[str]]:
        """(type names declared, every name after ':' in a type header) of the raw text: a fast first filter (str.find, no regex over 125 MB)."""
        if rel not in quick:
            text, declared, after = cs[rel], set(), set()
            for kw in ("class ", "record ", "struct ", "interface "):
                i = text.find(kw)
                while i >= 0:
                    m = _HEADER.match(text, i + len(kw) - 1)
                    if m:
                        declared.add(m.group(1))
                        after.update(re.findall(r"[A-Za-z_]\w*", m.group(2) or ""))
                    i = text.find(kw, i + 1)
            quick[rel] = declared, after
        return quick[rel]

    for rel, text in files.items():
        if rel.endswith(".json") and rel.startswith(DEFS + "/"):
            try:
                targets_in(json.loads(text), targets, calls)
            except ValueError:
                pass   # guard.py refuses a broken definition
    for rel, text in cs.items():
        if "PemsOperation" in text:
            ops.update(f"{m}.{a}" for m, a in OPERATION.findall(nc(rel)))
    op_ifaces = {name for rel in product if "PemsOperation" in cs[rel] and "interface" in cs[rel]
                 for kind, name, _, start, end in decls(rel) if kind == "interface" and "PemsOperation" in nc(rel)[start:end]}
    named_types, seen, bases = set(NAMED), set(), {}
    while True:   # a class is named when it implements a named interface, directly or through a base class
        for rel in product:
            if rel not in seen and quick_types(rel)[1] & named_types:
                seen.add(rel)
                for _, name, b, _, _ in decls(rel):
                    bases.setdefault(name, set()).update(b)
        more = {n for n, b in bases.items() if b & named_types} - named_types
        if not more:
            break
        named_types |= more
    for rel in sorted(r for r in product if r in seen or (quick_types(r)[0] & named_types and "Name" in cs[r])):
        found = decls(rel)
        named_classes.update(name for kind, name, *_ in found if name in named_types and kind != "interface")
        text = nc(rel)
        for m in NAME.finditer(text):
            inner = [d for d in found if d[3] <= m.start() <= d[4]]
            if inner and min(inner, key=lambda d: d[4] - d[3])[1] in named_types:
                value = m.group(1)
                if not value.startswith('"'):
                    const = re.search(r"\bconst\s+string\s+" + re.escape(value.split(".")[-1]) + r'\s*=\s*("(?:[^"\\]|\\.)*")', text)
                    value = const.group(1) if const else "?" + value
                named.add(value.strip('"'))
    places: dict[str, str] = {}
    for rel in files:
        if rel.startswith("PEMS.Web/") and rel.endswith(".cs") and "PEMS.Web.Functions" in files[rel]:
            ns = re.search(r"^\s*namespace\s+([\w.]+)", nc(rel), re.M)
            ns = ns.group(1) if ns else ""
            if ns == "PEMS.Web.Functions" or ns.startswith("PEMS.Web.Functions."):
                module = (ns.split(".")[3:] or ["(root)"])[0]
                places[rel] = f"Functions/{module}"
                if not rel.startswith(f"{HOME}/{module}/"):
                    misplaced.add(rel)
        if rel not in places and rel.startswith(HOME + "/"):
            places[rel] = "Functions/" + (rel.split("/")[2] if rel.count("/") > 2 else "(root)")
        if rel in places:
            home.add(rel)
        elif any(rel.startswith(f + "/") for f in FOLDERS):
            places[rel] = next(f for f in FOLDERS if rel.startswith(f + "/"))
    for rel in product:
        if rel in places or not ("PemsOperation" in cs[rel] or quick_types(rel)[1] & op_ifaces):
            continue
        found = decls(rel)
        if any(op_ifaces & d[2] for d in found if d[0] != "interface") or ("PemsOperation" in nc(rel) and any(d[0] != "interface" for d in found)):
            places[rel] = "operation implementers"
        elif any(d[0] == "interface" and d[1] in op_ifaces for d in found):
            places[rel] = "operation interfaces"
    for rel, place in sorted(places.items()):
        c, n = size(nc(rel))
        s = sizes.setdefault(place, [0, 0])
        s[0] += c
        s[1] += n
    return {"operations": sorted(ops), "named": sorted(named), "named-classes": sorted(named_classes), "targets": sorted(targets),
            "files": sorted(home), "misplaced": sorted(misplaced), "size": dict(sorted(sizes.items())), "calls": dict(sorted(calls.items()))}


# ---- comparing ----

WHY = {
    "operations": "a new C# operation ([PemsOperation])",
    "named": "a new named function, query or import step",
    "named-classes": "a new class that implements a named interface",
    "targets": "a definition calls a new C# target",
    "files": "a new file of module code in the module home",
    "misplaced": "module code (namespace PEMS.Web.Functions.<M>) outside PEMS.Web/Functions/<M>/",
}


def compare(base: dict, head: dict, approval: str = "") -> tuple[list[str], list[str]]:
    """(problems, notes). approval is the owner's approval read from GitHub (LOCK_APPROVAL), never the pull request text."""
    problems, notes, growth = [], [], []
    for key, why in WHY.items():
        problems += [f"{why}: {item}" for item in sorted(set(head[key]) - set(base[key]))]
    grow_c = grow_n = 0
    for place, (c, n) in head["size"].items():
        bc, bn = base["size"].get(place, [0, 0])
        if c > bc or n > bn:
            grow_c += max(c - bc, 0)
            grow_n += max(n - bn, 0)
            growth.append(f"{place}: {c} code characters / {n} code lines, the base commit has {bc} / {bn}. Module code only goes down.")
    for kind, n in head["calls"].items():
        if n > base["calls"].get(kind, 0):
            problems.append(f"definitions call C# with '{kind}' {n} times, the base commit {base['calls'].get(kind, 0)} times. A definition calls no new C#.")
    m = MARK.search(approval or "")
    if m and m.group(1).lower() == "bug-fix" and growth:
        if grow_n <= FIX_LINES and grow_c <= FIX_CHARS:
            notes.append(f"owner approval {m.group(2)} (bug-fix): {grow_n} code lines / {grow_c} characters more, up to {FIX_LINES} / {FIX_CHARS} in total are allowed")
            growth = []
        else:
            growth.append(f"the repair adds {grow_n} code lines / {grow_c} characters in total; a bug-fix approval allows {FIX_LINES} / {FIX_CHARS}")
    problems += growth
    if m and m.group(1).lower() == "lock-exception" and problems:
        notes += [f"owner approval {m.group(2)} (lock-exception): {len(problems)} problem(s) allowed"] + ["allowed: " + p for p in problems]
        problems = []
    return problems, notes


# ---- the owner's approval, read from GitHub ----


def decide(reviews: list[dict], is_admin, head_sha: str) -> str:
    """The latest review of each user decides; an admin's APPROVED review of the head commit with the line in its body counts."""
    latest: dict[str, dict] = {}
    for r in sorted(reviews, key=lambda r: r.get("submitted_at") or ""):
        if r.get("state") in {"APPROVED", "CHANGES_REQUESTED", "DISMISSED"}:
            latest[r.get("login") or ""] = r
    found = ""
    for login, r in latest.items():
        m = MARK.search(r.get("body") or "")
        if not login or r["state"] != "APPROVED" or r.get("commit_id") != head_sha or not m or not is_admin(login):
            continue
        if m.group(1).lower() == "lock-exception":
            return f"lock-exception: {m.group(2).upper()}"
        found = f"bug-fix: {m.group(2).upper()}"
    return found


def approval_from_github() -> str:
    repo, pr, head = os.environ.get("GITHUB_REPOSITORY", ""), os.environ.get("PR_NUMBER", ""), os.environ.get("HEAD_SHA", "")
    if not (repo and pr.isdigit() and head):
        return ""

    def gh(*args: str) -> str:
        return subprocess.run(["gh", "api", *args], capture_output=True, text=True, check=True).stdout

    try:
        lines = gh("--paginate", f"repos/{repo}/pulls/{pr}/reviews",
                   "--jq", '.[] | {login: (.user.login // ""), state, body, commit_id, submitted_at}')
        reviews = [json.loads(line) for line in lines.splitlines() if line.strip()]
        admins: dict[str, bool] = {}

        def is_admin(login: str) -> bool:
            if login not in admins:
                admins[login] = gh(f"repos/{repo}/collaborators/{login}/permission", "--jq", ".permission").strip() == "admin"
            return admins[login]

        return decide(reviews, is_admin, head)
    except (subprocess.CalledProcessError, OSError, ValueError) as e:
        print(f"module code lock: the reviews could not be read ({type(e).__name__}), so there is no exception", file=sys.stderr)
        return ""


# ---- self-test, on temp trees ----


def self_test() -> int:
    op = '[PEMS.Application.Common.PemsOperation("Shop", "{a}")]'
    base_files = {
        "PEMS.Web/Functions/Shop/Orders.cs": "namespace PEMS.Web.Functions.Shop;\npublic class Orders\n{\n    " + op.format(a="Close")
        + "\n    public int Close() => 1;\n}\n",
        "PEMS.Web/Functions/Shop/Tags.cs": "namespace PEMS.Web.Functions.Shop;\npublic sealed class TagsQuery : INamedQuery\n{\n    public string Name => \"shop.tags\";\n}\n"
        "public sealed class Vote : NamedCommand\n{\n    public override string Name => \"shop.vote\";\n}\n",
        "PEMS.Web/Definitions/NamedCode.cs": "namespace PEMS.Web.Definitions;\npublic abstract class NamedCommand : INamedFunction { }\n",
        "PEMS.Web/Services/ShopService.cs": "namespace PEMS.Web.Services;\npublic class ShopService\n{\n    public int A() => 1;\n}\n",
        f"{DEFS}/action/core/shop-close.json": json.dumps({"payload": {"handler": "operation.invoke", "parameters": {"model": "Shop", "action": "Close"}}}),
        f"{DEFS}/flow/core/shop.order.json": json.dumps({"payload": {"transitions": [{"key": "a", "check": "shop.vote"}],
                                                                     "stages": [{"vote": {"participants": {"function": "shop.vote"}}}]}}),
        f"{DEFS}/form/core/shop-form.json": json.dumps({"payload": {"load": {"query": "shop.tags", "args": {"id": "param:id"}}}}),
        f"{DEFS}/pdf/core/shop-pdf.json": json.dumps({"payload": {"datasets": {"rows": {"query": "shop.tags"}}}}),
    }

    def run(changes: dict, approval: str = "", body: str = "") -> list[str]:
        old = os.environ.get("PR_BODY")
        os.environ["PR_BODY"] = body   # the pull request text changes nothing
        try:
            with tempfile.TemporaryDirectory() as b, tempfile.TemporaryDirectory() as h:
                for root, files in ((b, base_files), (h, {**base_files, **changes})):
                    for rel, text in files.items():
                        if text is not None:
                            Path(root, rel).parent.mkdir(parents=True, exist_ok=True)
                            Path(root, rel).write_text(text, encoding="utf-8")
                return compare(snapshot(read_tree(Path(b), None)), snapshot(read_tree(Path(h), None)), approval)[0]
        finally:
            if old is None:
                os.environ.pop("PR_BODY", None)
            else:
                os.environ["PR_BODY"] = old

    def edit(rel: str, old: str, new: str) -> dict:
        return {rel: base_files[rel].replace(old, new)}

    svc = "PEMS.Web/Services/ShopService.cs"
    new_file = {"PEMS.Web/Functions/Shop/New.cs": "namespace PEMS.Web.Functions.Shop;\nclass N { }\n"}
    longer = edit(svc, "=> 1;", "=> 1 + 2 + 3 + 4 + 5 + 6 + 7 + 8 + 9;")
    added = lambda n, rel=svc: {rel: "namespace PEMS.Web.Services;\npublic class S\n{\n" + "".join(f"    public int B{i}() => {i};\n" for i in range(n)) + "}\n"}
    reopen = edit("PEMS.Web/Functions/Shop/Orders.cs", '"Close"', '"Reopen"')
    has = lambda problems, text: any(text in p for p in problems)
    cases = [
        (run({}) == [], "the same tree passes, with no baseline file"),
        (run({svc: base_files[svc] + "\n\n// a comment\n/* more */\n"}) == [], "blank lines and comments are not code"),
        (has(run(new_file), "new file"), "a new Functions file is refused"),
        (has(run({"PEMS.Web/Services/Hidden.cs": "namespace PEMS.Web.Functions.Shop;\nclass H { }\n"}), "outside"), "a Functions namespace file outside its folder is refused"),
        (has(run({"PEMS.Web/Functions/Shop/obj/Gen.cs": "class G { int x = 1; }\n"}), "Functions/Shop: "), "a nested obj file is counted"),
        (has(run(longer), "PEMS.Web/Services: "), "a longer line is refused"),
        (has(run(reopen), "Shop.Reopen"), "a new PemsOperation name is refused"),
        (has(run(edit(f"{DEFS}/action/core/shop-close.json", '"Close"', '"Open"')), "operation Shop/Open"), "re-pointing operation.invoke to a new target is refused"),
        (has(run(edit(f"{DEFS}/flow/core/shop.order.json", '"check": "shop.vote"', '"check": "shop.other"')), "check shop.other"), "a new flow check is refused"),
        (has(run(edit(f"{DEFS}/flow/core/shop.order.json", '"function": "shop.vote"', '"function": "shop.other"')), "function shop.other"), "a new vote function is refused"),
        (has(run(edit(f"{DEFS}/pdf/core/shop-pdf.json", "shop.tags", "shop.other")), "query shop.other"), "a new pdf dataset is refused"),
        (has(run(edit(f"{DEFS}/form/core/shop-form.json", "shop.tags", "shop.load")), "query shop.load"), "a new form load is refused"),
        (has(run(edit("PEMS.Web/Functions/Shop/Tags.cs", '"shop.vote"', '"shop.vote2"')), "shop.vote2"), "a new named function (through a base class) is refused"),
        (run(longer, body="owner-exception: SCRUM-1\nlock-exception: SCRUM-1\nbug-fix: SCRUM-1") != [], "the pull request text is ignored"),
        (run({**new_file, **reopen}, approval="lock-exception: SCRUM-1") == [], "the owner's lock-exception approval passes"),
        (run(added(40), approval="bug-fix: SCRUM-1") == [], "a bug-fix approval allows 40 lines"),
        (run(added(60), approval="bug-fix: SCRUM-1") != [], "a bug-fix approval refuses 60 lines"),
        (run({**added(30), **added(30, "PEMS.Web/Controllers/X.cs")}, approval="bug-fix: SCRUM-1") != [], "the bug-fix 50 lines are for the whole pull request"),
        (run(reopen, approval="bug-fix: SCRUM-1") != [], "a bug-fix approval allows no new name"),
        (run({svc: None, **edit("PEMS.Web/Functions/Shop/Orders.cs", op.format(a="Close"), "")}) == [], "removing code and names passes"),
    ]
    admin = {"owner"}.__contains__

    def rv(login, state, body, sha="h", t="1"):
        return {"login": login, "state": state, "body": body, "commit_id": sha, "submitted_at": t}

    cases += [
        (decide([rv("owner", "APPROVED", "lock-exception: SCRUM-7")], admin, "h") == "lock-exception: SCRUM-7", "an admin's approval with lock-exception counts"),
        (decide([rv("dev", "APPROVED", "lock-exception: SCRUM-7")], admin, "h") == "", "the approval of a user who is not admin does not count"),
        (decide([rv("owner", "APPROVED", "lock-exception: SCRUM-7", sha="old")], admin, "h") == "", "an approval of an older commit does not count"),
        (decide([rv("owner", "APPROVED", "lock-exception: SCRUM-7"), rv("owner", "CHANGES_REQUESTED", "", t="2")], admin, "h") == "", "a later change request wins"),
        (decide([rv("owner", "APPROVED", "bug-fix: SCRUM-8"), rv("owner", "COMMENTED", "x", t="2")], admin, "h") == "bug-fix: SCRUM-8", "a later comment changes nothing"),
        (decide([rv("owner", "COMMENTED", "lock-exception: SCRUM-7")], admin, "h") == "", "a comment is not an approval"),
        (decide([rv("owner", "APPROVED", "looks good")], admin, "h") == "", "an approval without the line is no exception"),
    ]
    fails = [what for ok, what in cases if not ok]
    for f in fails:
        print("SELF-TEST FAIL:", f)
    print("self-test:", "ok" if not fails else f"{len(fails)} failure(s)", f"({len(cases)} cases)")
    return 1 if fails else 0


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--base", help="the base commit (sha or ref) to compare with")
    ap.add_argument("--head", help="the head commit; the working tree when not given")
    ap.add_argument("--repo", help="the repository folder; the current one when not given")
    ap.add_argument("--report", action="store_true", help="print only, never fail (push to main)")
    ap.add_argument("--snapshot", action="store_true")
    ap.add_argument("--approval", action="store_true")
    ap.add_argument("--self-test", action="store_true")
    ap.add_argument("--lock-version", action="store_true")
    a = ap.parse_args()
    if a.lock_version:
        print(LOCK_VERSION)
        return 0
    if a.self_test:
        return self_test()
    if a.approval:
        print(approval_from_github())
        return 0
    root = Path(a.repo or git(Path.cwd(), "rev-parse", "--show-toplevel").decode().strip())
    head = snapshot(read_tree(root, a.head))
    if a.snapshot:
        print(json.dumps(head, indent=1))
        return 0
    problems, notes = [], []
    if not a.base or set(a.base) == {"0"}:
        notes.append("no base commit, nothing to compare")
    else:
        try:
            base = snapshot(read_tree(root, a.base))
        except subprocess.CalledProcessError:
            print(f"MODULE-CODE: the base commit {a.base} cannot be read (fetch it first)")
            return 0 if a.report else 1
        problems, notes = compare(base, head, os.environ.get("LOCK_APPROVAL", ""))
    for n in notes:
        print("MODULE-CODE note:", n)
    for p in problems:
        print("MODULE-CODE:", p)
    c, n = sum(s[0] for s in head["size"].values()), sum(s[1] for s in head["size"].values())
    print(f"module code: {n} code lines ({c} characters) in {len(head['size'])} places; {len(head['operations'])} operations, "
          f"{len(head['named'])} named functions and queries, {len(head['targets'])} C# targets in definitions; {len(problems)} problem(s)"
          + (" (report only)" if a.report else ""))
    return 0 if a.report or not problems else 1


if __name__ == "__main__":
    sys.exit(main())
