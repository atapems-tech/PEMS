#!/usr/bin/env python3
"""Module code lock (SCRUM-1250, owner decision 2026-12-16, guideline 10 sections 0.2a and 4a): module C# and the calls to it only go down.

A pull request is compared with its BASE COMMIT, never with a file in the pull request. In CI the lock runs in its own job, before
any code of the pull request: the base commit's own copy of this script reads both trees from git objects (replace refs off), so a
pull request cannot loosen the lock it is checked by. Base and head are compared in four ways:

  names - a NEW name is refused, a removed one is fine:
          operations       [PemsOperation] pairs anywhere (aliases, named and const arguments resolved; raw text and code both read)
          operation-sites  where each pair is declared (file, type, member): a pair that moves to new code is refused
          named            the Name or Key of every class that implements a LOCKED interface, directly, through a base class or an alias;
                           a value that is not a literal or a resolvable const is kept as '?<class>:<expression>'
          named-classes    those classes;  aliases  every `using X = <locked type>`
          targets          every C# target a definition calls: each {model, action} pair, each KEY below, every handler, provider and
                           kind value; in the shipped definitions, in any product JSON and in JSON written inside C# (seeders, migrations)
          files            the files of the module home PEMS.Web/Functions (a new file there is refused)
          misplaced        a file whose (normalized, nested) namespace is PEMS.Web.Functions.<M> outside PEMS.Web/Functions/<M>/
          build-items      csproj/props/targets item and import lines (a new Compile/Content/Link item needs an approval)
          escapes          a \\u escape in C# code outside strings (it can hide a name)
  lock  - tools/module-guard and .github change only with a lock-exception approval
  size  - every product code place outside the ENGINES allowlist (by namespace for Functions/<M>): code tokens (a string literal is
          one token whatever its length, comments are not code) and code lines only go down; views, styles and html are counted
          raw; the ENGINES count their string literals that name a module, a model, a flow or a screen, and that count only goes down
  calls - per kind of call in the definitions (handler, provider, kind, each KEY, model/action pairs) and `new <named class>`: only down

Exceptions are read from GitHub, never from the pull request text: an APPROVED review on the head commit by a repository admin (or by
one of OWNERS when it is filled), with `lock-exception: SCRUM-n` (everything passes) or `bug-fix: SCRUM-n` (FIX_LINES code lines and
FIX_TOKENS tokens more in total, never a new name, never a module literal in an engine).

Standard library only. Usage:
  python tools/module-guard/module_code.py --base origin/main [--head REV] [--report]   compare (head: the working tree by default)
  python tools/module-guard/module_code.py --snapshot [--head REV]                      print the counts as JSON
  python tools/module-guard/module_code.py --base B --head H --ci   CI: reads the approval of the event's pull request, writes it to
                                                                    GITHUB_OUTPUT, fails on push too
  python tools/module-guard/module_code.py --self-test | --lock-version
"""
from __future__ import annotations

import argparse
import hashlib
import json
import os
import re
import subprocess
import sys
import tempfile
from collections import Counter
from pathlib import Path

LOCK_VERSION = 3   # 3: own job, git objects only, engine allowlist, tokens. The CI step pins the one bootstrap (the v1 blob of main).

HOME = "PEMS.Web/Functions"
DEFS = "PEMS.Persistence/Definitions/System"
TESTS = ("PEMS.Tests/", "PEMS.UI.Tests/", "PEMS.UI.Tests.ExtensionPack/")   # not shipped: no size, no named classes, no JSON targets
GENERATED = ("PEMS.Migrations/",)   # schema migrations: read only for definitions written inside C# (EMBED)
# The engines and the generic platform: not capped, but their module literals only go down. Every other product code place is capped.
ENGINES = ("PEMS.Web/Definitions/", "PEMS.Application/Definitions/", "PEMS.Persistence/Definitions/", "PEMS.Domain/Entities/Definitions/",
           "PEMS.UI/", "PEMS.UI.Abstractions/", "PEMS.Shared/", "PEMS.Licensing/", "PEMS.Web/Licensing/", "PEMS.Persistence/Licensing/",
           "PEMS.Persistence/Context/", "PEMS.Application/Common/", "PEMS.Web/Localization/", "PEMS.Web/Configuration/",
           "PEMS.Web/Diagnostics/", "PEMS.Web/Program.cs")
LOCKED_FILES = ("tools/module-guard/", ".github/workflows/", ".github/CODEOWNERS")   # the lock itself: a change needs a lock-exception approval
SIZE_EXT = {".cs", ".cshtml", ".razor", ".js", ".mjs", ".cjs", ".jsx", ".ts", ".tsx", ".mts", ".cts", ".vue", ".svelte",
            ".css", ".scss", ".sass", ".less", ".html", ".htm"}
BUILD_EXT = {".csproj", ".props", ".targets"}
JS_EXT = {".js", ".mjs", ".cjs", ".jsx", ".ts", ".tsx", ".mts", ".cts"}

# Classes found by a name at run time (GetServices<...>() and a Name or Key): the class and its name are locked.
NAMED = {"INamedFunction", "INamedQuery", "INamedDownload", "IImportStep", "IRowGrantSource",
         "IActionHandler", "IGridDataProvider", "IDataSourceProvider", "IDefinitionKind", "IDefinitionOpenGate"}
ATTRS = {"PemsOperation", "PemsOperationAttribute"}

# Where a definition names C# (string values; each {model, action} pair anywhere is a target as well).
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
    "grant": (None, "a page or model grant named in one string (RowGrantOpenGate root grant)"),
    "handler": (None, "an action handler (IActionHandler.Key)"),
    "provider": (None, "a grid or data source provider (IGridDataProvider / IDataSourceProvider .Key)"),
    "kind": (None, "a definition kind (the envelope) and the kind of an object that calls C# (it has a sibling in CALL_SIBLINGS)"),
}
CALL_SIBLINGS = {"handler", "provider", "function", "query", "operation", "check", "hook", "hooks", "model", "action"}   # a data value 'kind' is no target
SKIP = {"args", "legacy"}   # argument values (field:x, param:x) and old-name maps are not targets
CALLS = {   # counted per kind of call (only down)
    "handler": {"operation.invoke", "function.call"},
    "provider": {"operation", "operation-options", "operation-file", "computed", "computed-options"},
    "kind": {"call"},
}
FIX_LINES = 50                  # a bug-fix approval: code lines more, in total for the pull request
FIX_TOKENS = FIX_LINES * 12     # and the code tokens of those lines
MARK = re.compile(r"\b(lock-exception|bug-fix)\s*:\s*(SCRUM-\d+)", re.I)
OWNERS: frozenset[str] = frozenset()   # OWNER: the GitHub logins whose approval counts; empty = any repository admin
BOOTSTRAP_BLOB = "997bf83164e0b5109d8868d4099695b3293b61a3"   # main's v1 copy: only while main has it, CI runs the head copy (--bootstrap)

# ---- lexing: comments and string contents, by a real scanner (raw strings of N quotes, interpolation holes, JS regex and templates) ----
_CS_TOP = re.compile(r"[\"'/@$]")
_CS_HOLE = re.compile(r"[\"'/@${}]")
_CS_STR = re.compile(r'(\$*)(@?)(\$*)("+)')
_CHAR = re.compile(r"'(?:[^'\\\n]|\\.){1,10}'")
_CS_REG = re.compile(r'\\.|["\n]')
_CS_REG_I = re.compile(r'\\.|["\n{]')
_CS_VERB = re.compile(r'"')
_CS_VERB_I = re.compile(r'["{]')


def _cs_code(t: str, i: int, spans: list, hole: bool) -> int:
    """Code from i; spans get (start, end, 0 comment | 1 string content). In a hole: returns the index of the closing brace."""
    n, depth, nxt = len(t), 0, _CS_HOLE if hole else _CS_TOP
    while True:
        m = nxt.search(t, i)
        if not m:
            return n
        i, c = m.start(), m.group()
        if c == "{":
            depth, i = depth + 1, i + 1
        elif c == "}":
            if depth == 0:
                return i
            depth, i = depth - 1, i + 1
        elif c == "/":
            nx = t[i + 1:i + 2]
            if nx == "/":
                j = t.find("\n", i)
                j = n if j < 0 else j
                spans.append((i, j, 0))
                i = j
            elif nx == "*":
                j = t.find("*/", i + 2)
                j = n if j < 0 else j + 2
                spans.append((i, j, 0))
                i = j
            else:
                i += 1
        elif c == "'":
            m2 = _CHAR.match(t, i)
            if m2:
                spans.append((i + 1, m2.end() - 1, 1))
                i = m2.end()
            else:
                i += 1
        else:
            m2 = _CS_STR.match(t, i)
            i = _cs_string(t, m2, spans) if m2 else i + 1


def _cs_string(t: str, m: re.Match, spans: list) -> int:
    n = len(t)
    dollars, verbatim, q = len(m.group(1)) + len(m.group(3)), bool(m.group(2)), len(m.group(4))
    if verbatim:   # @"..." with "" and, when interpolated, {{ and holes
        i = seg = m.start(4) + 1
        while True:
            mm = (_CS_VERB_I if dollars else _CS_VERB).search(t, i)
            if not mm:
                spans.append((seg, n, 1))
                return n
            j = mm.start()
            if t[j] == '"':
                if t[j + 1:j + 2] == '"':
                    i = j + 2
                    continue
                spans.append((seg, j, 1))
                return j + 1
            if t[j + 1:j + 2] == "{":
                i = j + 2
                continue
            spans.append((seg, j, 1))
            i = seg = _cs_code(t, j + 1, spans, True) + 1
    if q == 2:
        return m.end()   # ""
    if q >= 3:   # raw: ends at the first run of q quotes; with n dollars a run of n braces opens a hole
        close, i = '"' * q, m.end()
        seg = i
        while True:
            e = t.find(close, i)
            b = t.find("{" * dollars, i, e if e >= 0 else n) if dollars else -1
            if b < 0:
                spans.append((seg, n if e < 0 else e, 1))
                return n if e < 0 else e + q
            k = b
            while k < n and t[k] == "{":
                k += 1
            spans.append((seg, k, 1))
            j = _cs_code(t, k, spans, True)
            k = j
            while k < n and k < j + dollars and t[k] == "}":
                k += 1
            i = seg = k
    i = seg = m.end()   # "..." with escapes and, when interpolated, {{ and holes
    while True:
        mm = (_CS_REG_I if dollars else _CS_REG).search(t, i)
        if not mm:
            spans.append((seg, n, 1))
            return n
        s, j = mm.group(), mm.start()
        if s[0] == "\\":
            i = mm.end()
        elif s == '"':
            spans.append((seg, j, 1))
            return j + 1
        elif s == "\n":
            spans.append((seg, j, 1))
            return j
        elif t[j + 1:j + 2] == "{":
            i = j + 2
        else:
            spans.append((seg, j, 1))
            i = seg = _cs_code(t, j + 1, spans, True) + 1


_JS_NEXT = re.compile(r"[\"'`/(){}]")
_JS_STR = {'"': re.compile(r'"(?:[^"\\\n]|\\.)*"?'), "'": re.compile(r"'(?:[^'\\\n]|\\.)*'?")}
_JS_TPL = re.compile(r"\\.|`|\$\{")
_JS_RE = re.compile(r"/((?:[^/\\\[\n]|\\.|\[(?:[^\]\\\n]|\\.)*\])+)/[A-Za-z]*")
_JS_KW = {"return", "typeof", "instanceof", "in", "of", "new", "delete", "void", "throw", "case", "do", "else", "yield", "await"}
_JS_PAREN_KW = {"if", "while", "for", "with"}


def _js_code(t: str, i: int, spans: list, hole: bool, parens: list, closed: dict) -> int:
    n, depth = len(t), 0
    while True:
        m = _JS_NEXT.search(t, i)
        if not m:
            return n
        i, c = m.start(), m.group()
        if c == "(":
            w = re.search(r"(\w+)\s*$", t[max(0, i - 20):i])
            parens.append(w.group(1) if w else "")
            i += 1
        elif c == ")":
            closed[i] = parens.pop() if parens else ""
            i += 1
        elif c == "{":
            depth, i = depth + 1, i + 1
        elif c == "}":
            if hole and depth == 0:
                return i
            depth, i = max(depth - 1, 0), i + 1
        elif c in _JS_STR:
            m2 = _JS_STR[c].match(t, i)
            spans.append((i + 1, max(i + 1, m2.end() - 1), 1))
            i = m2.end()
        elif c == "`":
            i = seg = i + 1
            while True:
                mm = _JS_TPL.search(t, i)
                if not mm:
                    spans.append((seg, n, 1))
                    return n
                if mm.group() == "`":
                    spans.append((seg, mm.start(), 1))
                    i = mm.end()
                    break
                if mm.group() == "${":
                    spans.append((seg, mm.start(), 1))
                    i = seg = _js_code(t, mm.end(), spans, True, parens, closed) + 1
                else:
                    i = mm.end()
        else:   # "/"
            nx = t[i + 1:i + 2]
            if nx in ("/", "*"):
                j = (t.find("\n", i) if nx == "/" else t.find("*/", i + 2))
                j = n if j < 0 else (j if nx == "/" else j + 2)
                spans.append((i, j, 0))
                i = j
                continue
            p = i - 1
            while p >= 0:
                if t[p].isspace():
                    p -= 1
                elif spans and spans[-1][2] == 0 and spans[-1][0] <= p < spans[-1][1]:
                    p = spans[-1][0] - 1
                else:
                    break
            prev = t[p] if p >= 0 else ""
            if prev.isalnum() or prev in "_$":
                w = re.search(r"[\w$]+$", t[max(0, p - 20):p + 1]).group()
                regex = w in _JS_KW
            elif prev == ")":
                regex = closed.get(p) in _JS_PAREN_KW
            else:
                regex = prev != "]"
            m2 = _JS_RE.match(t, i) if regex else None
            if m2:
                spans.append((m2.start(1), m2.end(1), 1))
                i = m2.end()
            else:
                i += 1


def lex(text: str, ext: str) -> tuple[str, str, list]:
    """(without comments, without comments and string contents, spans); both texts keep every position. Views, styles and html: raw."""
    spans: list = []
    if ext == ".cs":
        _cs_code(text, 0, spans, False)
    elif ext in JS_EXT:
        _js_code(text, 0, spans, False, [], {})
    else:
        return text, text, spans
    nc, mk, last = [], [], 0
    for a, b, kind in sorted(spans):
        if a < last:
            continue
        nc.append(text[last:a])
        mk.append(text[last:a])
        part = text[a:b]
        blank = re.sub(r"[^\n]", " ", part)
        nc.append(blank if kind == 0 else part)
        mk.append(blank)
        last = b
    nc.append(text[last:])
    mk.append(text[last:])
    return "".join(nc), "".join(mk), spans


_TOKEN = re.compile(r"\w+|[^\w\s]")


def size(masked: str, vendor: bool = False) -> tuple[int, int]:
    """(code tokens, code lines) of a text without comments and string contents. A vendor file: characters without whitespace."""
    lines = sum(1 for line in masked.splitlines() if line.strip())
    return (len(re.sub(r"\s+", "", masked)) if vendor else len(_TOKEN.findall(masked))), lines


DECL = re.compile(r"\b(class|interface|struct|record(?:\s+(?:class|struct))?)\s+([A-Za-z_]\w*)")
_LEAD = re.compile(r"(?:^|[;{}\]]|\b(?:public|private|protected|internal|static|sealed|abstract|partial|readonly|file|unsafe|new|ref))\s*$")
NSDECL = re.compile(r"\bnamespace\s+(@?[A-Za-z_][\w.@\s]*?)\s*([;{])")


def braces(masked: str) -> dict[int, int]:
    close, stack = {}, []
    for b in re.finditer(r"[{}]", masked):
        if b.group(0) == "{":
            stack.append(b.start())
        elif stack:
            close[stack.pop()] = b.start()
    return close


def types_in(masked: str, close: dict[int, int]) -> list[tuple[str, str, set[str], int, int]]:
    """(kind, name, base names, body start, body end) of every type declared in C# without comments and string contents."""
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


def namespaces(masked: str, close: dict[int, int]) -> list[str]:
    """Every namespace of a C# file, whitespace and '@' removed, nested blocks folded (namespace A { namespace B.C {} } -> A.B.C)."""
    file_ns, blocks, out = "", [], []
    for m in NSDECL.finditer(masked):
        name = re.sub(r"[\s@]", "", m.group(1))
        if m.group(2) == ";":
            file_ns = name
            out.append(name)
        else:
            blocks.append((m.end() - 1, close.get(m.end() - 1, len(masked)), name))
    for s, e, name in blocks:
        parents = [b[2] for b in sorted(blocks) if b[0] < s and b[1] >= e]
        out.append(".".join(x for x in [file_ns, *parents, name] if x))
    return out


_HEADER = re.compile(r"\s+([A-Za-z_]\w*)(?:\s*(?:<[^{;:]*>)?\s*(?:\([^{;]*?\))?\s*:([^{;]*))?")
ALIAS = re.compile(r"\busing\s+(\w+)\s*=\s*(?:global::)?([\w.]+)")
VALUE_PROP = re.compile(r"\b(?:Name|Key)\s*(?:=>|\{\s*get\s*;\s*(?:init\s*;\s*|set\s*;\s*)?\}\s*=|\{\s*get\s*\{\s*return|\{\s*get\s*=>)\s*([^;{}\n]+?)\s*[;}]")
VALUE_SET = re.compile(r"[;{}]\s*(?:this\s*\.\s*)?(?:Name|Key)\s*=(?![=>])\s*([^;{}\n]+?)\s*;")
CONST = re.compile(r'\b(?:const|static\s+readonly)\s+string\s+(\w+)\s*=\s*("(?:[^"\\\n]|\\.)*")')
NEW = re.compile(r"\bnew\s+([A-Z]\w*)\s*[({]")
EMBED_KEYS = "|".join(sorted(k for k in KEYS if k != "kind"))
EMBED = re.compile(r'(?:\\"|""|")(' + EMBED_KEYS + r')(?:\\"|""|")\s*:\s*(?:\\"|""|")([^"\\\n]{1,200})(?=\\"|")'
                   r'|\[\s*"(' + EMBED_KEYS + r')"\s*\]\s*=\s*"([^"\\\n]{1,200})"')
BUILD_ITEM = re.compile(r"<\s*(?:Import|Compile|Content|EmbeddedResource|None|AdditionalFiles|Analyzer|Reference|ProjectReference|Using|Page|Resource)\b[^>]*>"
                        r"|<\s*(?:Enable\w+|DefaultItemExcludes|\w*Compile\w*|RootNamespace|AssemblyName)\s*>[^<]*<", re.I)   # not packages or folders
ESCAPE = re.compile(r"\\[uU][0-9a-fA-F]{4}")

# ---- reading a tree: the working tree or a commit (git objects, replace refs off) ----


def is_product(rel: str) -> bool:
    return rel.split("/")[0].startswith("PEMS.") and not rel.startswith(TESTS + GENERATED)


def relevant(rel: str) -> bool:
    parts = rel.split("/")
    if (len(parts) > 1 and parts[1] in {"bin", "obj"}) or "node_modules" in parts or parts[0] == ".git":
        return False   # only the project-level bin/obj: a nested obj inside PEMS.Web/Functions is compiled, so it is counted
    if rel.startswith(LOCKED_FILES):
        return True
    ext = os.path.splitext(rel)[1].lower()
    if ext in {".cs"} | BUILD_EXT:
        return True
    return parts[0].startswith("PEMS.") and (ext in SIZE_EXT or ext == ".json")


GIT_ENV = {**os.environ, "GIT_NO_REPLACE_OBJECTS": "1"}


def git(root: Path, *args: str, data: bytes | None = None) -> bytes:
    return subprocess.run(["git", "-C", str(root), *args], input=data, capture_output=True, check=True, env=GIT_ENV).stdout


def read_tree(root: Path, rev: str | None) -> dict[str, str]:
    """{path: text} of the relevant files: of the working tree (rev None, local use) or of a commit (git cat-file, nothing checked out)."""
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
            if k in KEYS and isinstance(v, str) and KEYS[k][0] in (None, parent) and (k != "kind" or parent == "" or CALL_SIBLINGS & node.keys()):
                found.add(f"{k} {v}")
                calls[f"key:{k}"] += 1
            if k not in SKIP:
                targets_in(v, found, calls, k)
    elif isinstance(node, list):
        for v in node:
            targets_in(v, found, calls, parent)


PLATFORM_KEYS = {"core", "admin"}   # the platform's own app keys: every engine names them


def module_names(files: dict[str, str]) -> tuple[set[str], set[str]]:
    """(names, module keys). An engine literal that equals a name, or starts with '<module key>.', special-cases a module. Names: the
    module keys (not the platform's), the keys of models, flows and screens (module.slug) and their slugs with a '-' (a one-word slug
    such as 'value' or 'row' is an ordinary word in an engine)."""
    names, modules = set(), set()
    for rel in files:
        parts = rel[len(DEFS) + 1:].split("/") if rel.startswith(DEFS + "/") and rel.endswith(".json") else []
        if len(parts) == 3 and parts[0] in {"module", "model", "flow", "screen"}:
            key = parts[2][:-5]
            if parts[0] == "module":
                modules.add(key)
                if key not in PLATFORM_KEYS:
                    names.add(key)
            elif "." in key:
                names.add(key)
                slug = key.split(".", 1)[1]
                if "-" in slug:
                    names.add(slug)
    return names, modules


def place_of(rel: str) -> str:
    parts = rel.split("/")
    if len(parts) > 3 and parts[1] == "wwwroot":
        return "/".join(parts[:3])
    return "/".join(parts[:2]) if len(parts) > 2 else parts[0] + "/(root)"


def snapshot(files: dict[str, str], names: tuple[set[str], set[str]] | None = None) -> dict:
    sets = {k: set() for k in WHY}
    ops, sites, named, named_classes, targets = sets["operations"], sets["operation-sites"], sets["named"], sets["named-classes"], sets["targets"]
    sizes: dict[str, list[int]] = {}
    literals: Counter = Counter()
    calls: Counter = Counter()
    cs = {rel: text for rel, text in files.items() if rel.endswith(".cs")}
    product = [rel for rel in cs if is_product(rel)]
    names, modules = module_names(files) if names is None else names
    lexed: dict[str, tuple] = {}

    def lx(rel: str) -> tuple:   # (nc, mk, spans, brace map), each file once and only when it may matter (125 MB of C#)
        if rel not in lexed:
            nc, mk, spans = lex(files[rel], os.path.splitext(rel)[1].lower())
            lexed[rel] = (nc, mk, spans, braces(mk) if rel.endswith(".cs") else {})
        return lexed[rel]

    typed: dict[str, list] = {}

    def decls(rel: str) -> list:
        if rel not in typed:
            _, mk, _, close = lx(rel)
            typed[rel] = types_in(mk, close)
        return typed[rel]

    quick: dict[str, list[tuple[str, str, set[str]]]] = {}

    def quick_types(rel: str) -> list[tuple[str, str, set[str]]]:
        """(keyword, type name, names after ':') of the raw text: a fast first filter (str.find, no regex over 125 MB)."""
        if rel not in quick:
            text, found = cs[rel], []
            for kw in ("class ", "record ", "struct ", "interface "):
                i = text.find(kw)
                while i >= 0:
                    m = _HEADER.match(text, i + len(kw) - 1)
                    if m and (i == 0 or not (text[i - 1].isalnum() or text[i - 1] == "_")):
                        found.append((kw.strip(), m.group(1), set(re.findall(r"[A-Za-z_]\w*", m.group(2) or ""))))
                    i = text.find(kw, i + 1)
            quick[rel] = found
        return quick[rel]

    consts: dict[str, set[str]] = {}

    def resolve(expr: str, owner: str) -> list[str]:
        e = expr.strip()
        if re.fullmatch(r'"(?:[^"\\]|\\.)*"', e):
            return [e[1:-1]]
        m = re.fullmatch(r"nameof\s*\(\s*([\w.]+)\s*\)", e)
        if m:
            return [m.group(1).split(".")[-1]]
        if re.fullmatch(r"[\w.]+", e):
            if not consts:
                for rel in product:
                    if "string" in cs[rel]:
                        for k, v in CONST.findall(cs[rel]):
                            consts.setdefault(k, set()).add(v[1:-1])
                consts.setdefault("", set())
            if consts.get(e.split(".")[-1]):
                return sorted(consts[e.split(".")[-1]])
        return ["?" + owner + ":" + re.sub(r"\s+", "", e)]

    # 1. what definitions call: the shipped definitions, any product JSON, JSON written inside C#
    for rel, text in files.items():
        if rel.endswith(".json") and (rel.startswith(DEFS + "/") or is_product(rel)) and "/wwwroot/lib/" not in rel:
            try:
                targets_in(json.loads(text), targets, calls if rel.startswith(DEFS + "/") else Counter())
            except ValueError:
                pass   # guard.py refuses a broken definition
    for rel, text in cs.items():
        if not rel.startswith(TESTS) and any(f'{k}' in text for k in ('"handler', '"function', '"query', '"operation', '"check', '"provider',
                                                                       '"hook', '"grant', '"source', '"parse', '"validate', '"commit')):
            for m in EMBED.finditer(text):
                k, v = (m.group(1), m.group(2)) if m.group(1) else (m.group(3), m.group(4))
                targets.add(f"{k} {v}")
    # 2. aliases and the named types (directly, through a base class, through an alias)
    named_types, attrs = set(NAMED), set(ATTRS)
    alias_rows = []
    for rel, text in cs.items():
        if not rel.startswith(GENERATED) and "using" in text:
            alias_rows += [(rel, a, t.split(".")[-1]) for a, t in ALIAS.findall(text)]
    seen, bases = set(), {}
    while True:
        for rel, a, t in alias_rows:
            if t in named_types | attrs and a not in named_types | attrs:
                (attrs if t in attrs else named_types).add(a)
                if t in attrs and a.endswith("Attribute"):
                    attrs.add(a[:-9])
                sets["aliases"].add(f"{rel}: using {a} = {t}")
        for rel in product:
            if rel not in seen and any(b & named_types for _, _, b in quick_types(rel)):
                seen.add(rel)
                for _, name, b, _, _ in decls(rel):
                    bases.setdefault(name, set()).update(b)
                for _, name, b in quick_types(rel):
                    bases.setdefault(name, set()).update(b)
        more = {n for n, b in bases.items() if b & named_types} - named_types
        if not more:
            break
        named_types |= more
    # 3. operations: the pair (raw text and code both read), and where it is declared
    attr_re = re.compile(r"(?<![\w.])(?:[\w]+\s*\.\s*)*(" + "|".join(sorted(map(re.escape, attrs))) + r")\s*\(")
    for rel, text in cs.items():
        if not any(a in text for a in attrs):
            continue
        nc, mk, _, close = lx(rel)
        found = decls(rel)
        for src, where in ((text, False), (nc, True)):
            for m in attr_re.finditer(src):
                if re.search(r"\b(class|record|struct|interface)\s+$", src[max(0, m.start() - 20):m.start()]):
                    continue
                for pair in operation_pairs(src, m.end(), lambda e: resolve(e, "PemsOperation")):
                    ops.add(pair)
                    sites.add(f"{pair} @ {rel}")
                    if where:
                        inner = [d for d in found if d[3] <= m.start() <= d[4]]
                        owner = min(inner, key=lambda d: d[4] - d[3])[1] if inner else "?"
                        sites.add(f"{pair} @ {rel} :: {owner}.{member_after(nc, m.end())}")
    # 4. named classes and their names (Name / Key), from code and from the raw text
    candidates = sorted(r for r in product if r in seen or any(n in named_types for _, n, _ in quick_types(r)))
    for rel in candidates:
        text = cs[rel]
        nc = lx(rel)[0]
        found = decls(rel)
        by_code = {d[1] for d in found if d[1] in named_types and d[0] != "interface"}
        by_raw = {n for kw, n, b in quick_types(rel) if kw != "interface" and (n in named_types or b & named_types)}
        named_classes.update(by_code | by_raw)
        confused = bool(by_raw - by_code)   # the scanner and the raw text disagree: every Name/Key of the file counts
        for src in (nc, text):
            for rx in (VALUE_PROP, VALUE_SET):
                for m in rx.finditer(src):
                    inner = [d for d in found if d[3] <= m.start() <= d[4]]
                    owner = min(inner, key=lambda d: d[4] - d[3])[1] if inner else "?"
                    if owner in named_types or confused:
                        named.update(resolve(m.group(1), owner))
    instances = Counter()
    for rel in product:
        if "new " in cs[rel]:
            instances.update(n for n in NEW.findall(cs[rel]) if n in named_classes)
    for n, c in instances.items():
        calls[f"new {n}"] += c
    # 5. places: Functions by namespace wherever the file is, every product code place outside the ENGINES, the engines' literals
    op_ifaces = {name for rel in product if "PemsOperation" in cs[rel] and "interface" in cs[rel]
                 for kind, name, _, start, end in decls(rel) if kind == "interface" and "PemsOperation" in lx(rel)[0][start:end]}
    places: dict[str, str] = {}
    for rel in files:
        if rel.startswith(LOCKED_FILES):
            sets["lock-files"].add(f"{rel} {hashlib.sha1(files[rel].replace(chr(13), '').encode()).hexdigest()[:12]}")
            continue
        ext = os.path.splitext(rel)[1].lower()
        if ext in BUILD_EXT:
            sets["build-items"].update(rel + ": " + re.sub(r"\s+", " ", m.group(0)) for m in BUILD_ITEM.finditer(files[rel]))
            continue
        if ext == ".cs" and not rel.startswith(TESTS + GENERATED) and ESCAPE.search(files[rel]) and ESCAPE.search(lx(rel)[1]):
            sets["escapes"].add(rel)
        if ext == ".cs" and not rel.startswith(TESTS + GENERATED) and ("Functions" in files[rel] or "\\u" in files[rel]):
            _, mk, _, close = lx(rel)
            full = namespaces(mk, close) + [re.sub(r"[\s@]", "", m.group(1)) for m in NSDECL.finditer(files[rel])]
            home = [ns for ns in full if ns == "PEMS.Web.Functions" or ns.startswith("PEMS.Web.Functions.")]
            if home:
                module = (home[0].split(".")[3:] or ["(root)"])[0]
                places[rel] = f"Functions/{module}"
                inside = rel.startswith(f"{HOME}/{module}/") or (module == "(root)" and rel.startswith(HOME + "/") and rel.count("/") == 2)
                if not inside:
                    sets["misplaced"].add(rel)
        if rel not in places and rel.startswith(HOME + "/"):
            places[rel] = "Functions/" + (rel.split("/")[2] if rel.count("/") > 2 else "(root)")
        if rel.startswith(HOME + "/"):
            sets["files"].add(rel)
        if rel in places or ext not in SIZE_EXT or not is_product(rel):
            continue
        if rel.startswith(ENGINES):
            if names:
                engine = next(e for e in ENGINES if rel.startswith(e)).rstrip("/")
                text, spans = files[rel], lx(rel)[2]
                values = ([text[a:b] for a, b, k in spans if k == 1] if spans or ext in JS_EXT | {".cs"}
                          else re.findall(r'"([^"\n]{1,80})"|\'([^\'\n]{1,80})\'', text))
                for v in values:
                    v = v if isinstance(v, str) else (v[0] or v[1])
                    if v in names or (v.split(".", 1)[0] in modules and "." in v):
                        literals[engine] += 1
            if ext == ".cs" and ("PemsOperation" in cs[rel] or any(op_ifaces & b for _, _, b in quick_types(rel))):
                found = decls(rel)
                if any(op_ifaces & d[2] for d in found if d[0] != "interface") or ("PemsOperation" in lx(rel)[0] and any(d[0] != "interface" for d in found)):
                    places[rel] = "operation implementers"
                elif any(d[0] == "interface" and d[1] in op_ifaces for d in found):
                    places[rel] = "operation interfaces"
            continue
        places[rel] = place_of(rel)
    for rel, place in sorted(places.items()):
        c, n = size(files[rel], True) if "/wwwroot/lib/" in rel else size(lx(rel)[1])
        s = sizes.setdefault(place, [0, 0])
        s[0] += c
        s[1] += n
    out = {k: sorted(v) for k, v in sets.items()}
    out.update({"size": dict(sorted(sizes.items())), "literals": dict(sorted(literals.items())), "calls": dict(sorted(calls.items()))})
    return out


def operation_pairs(src: str, start: int, resolve) -> list[str]:
    """The Model.Action pairs of one attribute: positional or named arguments (model:, action:, Model =), literals or consts."""
    depth, i, n, quote = 1, start, min(len(src), start + 600), ""
    while i < n and depth:
        c = src[i]
        if quote:
            if c == "\\":
                i += 1
            elif c == quote:
                quote = ""
        elif c in "\"'":
            quote = c
        elif c == "(":
            depth += 1
        elif c == ")":
            depth -= 1
        i += 1
    args, cur, depth, quote = [], "", 0, ""
    for c in src[start:i - 1]:
        if quote:
            quote = "" if c == quote and not cur.endswith("\\") else quote
        elif c in "\"'":
            quote = c
        elif c in "([":
            depth += 1
        elif c in ")]":
            depth -= 1
        elif c == "," and depth == 0:
            args.append(cur)
            cur = ""
            continue
        cur += c
    args.append(cur)
    positional, named = [], {}
    for a in args:
        m = re.match(r"\s*(\w+)\s*(?::|=(?!=))\s*(.*)$", a, re.S)
        if m and not a.strip().startswith('"'):
            named[m.group(1).lower()] = m.group(2)
        elif a.strip():
            positional.append(a)
    model = named.get("model", positional[0] if positional else "")
    action = named.get("action", positional[1] if len(positional) > 1 else "")
    return [f"{mo}.{ac}" for mo in resolve(model) for ac in resolve(action)]


def member_after(nc: str, i: int) -> str:
    """The member an attribute stands on: the first name before '(' after the attribute list (other attributes skipped)."""
    j = nc.find("]", i)
    while j >= 0:
        k = j + 1
        while k < len(nc) and nc[k].isspace():
            k += 1
        if k < len(nc) and nc[k] == "[":
            j = nc.find("]", k)
            continue
        m = re.search(r"\b(\w+)\s*(?:<[^()]*>)?\s*\(", nc[k:k + 400])
        return m.group(1) if m else "?"
    return "?"


# ---- comparing ----

WHY = {
    "operations": "a new C# operation ([PemsOperation])",
    "operation-sites": "an operation declared in a new place (a moved [PemsOperation] answers an old call with new code)",
    "named": "a new name of a named function, query, import step, handler, provider, kind or gate",
    "named-classes": "a new class that implements a locked interface",
    "aliases": "a new alias of a locked type",
    "targets": "a definition calls a new C# target",
    "files": "a new file of module code in the module home",
    "misplaced": "module code (namespace PEMS.Web.Functions.<M>) outside PEMS.Web/Functions/<M>/",
    "build-items": "a new item in a project file (it can compile or ship files the lock does not read)",
    "escapes": "a \\u escape in C# code (it can hide a name)",
    "lock-files": "the lock itself changes",
}


def compare(base: dict, head: dict, approval: str = "", bootstrap: bool = False) -> tuple[list[str], list[str]]:
    """(problems, notes). approval is the owner's approval read from GitHub (LOCK_APPROVAL), never the pull request text."""
    problems, notes, growth = [], [], []
    for key, why in WHY.items():
        if key == "lock-files":
            if not bootstrap:
                changed = sorted({x.rsplit(" ", 1)[0] for x in set(head[key]) ^ set(base[key])})
                problems += [f"{why}: {p}" for p in changed]
            continue
        problems += [f"{why}: {item}" for item in sorted(set(head[key]) - set(base[key]))]
    grow_t = grow_n = 0
    for place, (t, n) in head["size"].items():
        bt, bn = base["size"].get(place, [0, 0])
        if t > bt or n > bn:
            grow_t += max(t - bt, 0)
            grow_n += max(n - bn, 0)
            growth.append(f"{place}: {t} code tokens / {n} code lines, the base commit has {bt} / {bn}. Module code only goes down.")
    for place, n in head["literals"].items():
        if n > base["literals"].get(place, 0):
            problems.append(f"{place}: {n} string literals name a module, model, flow or screen, the base commit {base['literals'].get(place, 0)}. "
                            "An engine stays generic.")
    for kind, n in head["calls"].items():
        if n > base["calls"].get(kind, 0):
            problems.append(f"definitions or code call C# with '{kind}' {n} times, the base commit {base['calls'].get(kind, 0)} times. Nothing calls new C#.")
    m = MARK.search(approval or "")
    if m and m.group(1).lower() == "bug-fix" and growth:
        if grow_n <= FIX_LINES and grow_t <= FIX_TOKENS:
            notes.append(f"owner approval {m.group(2)} (bug-fix): {grow_n} code lines / {grow_t} tokens more, up to {FIX_LINES} / {FIX_TOKENS} in total are allowed")
            growth = []
        else:
            growth.append(f"the repair adds {grow_n} code lines / {grow_t} tokens in total; a bug-fix approval allows {FIX_LINES} / {FIX_TOKENS}")
    problems += growth
    if m and m.group(1).lower() == "lock-exception" and problems:
        notes += [f"owner approval {m.group(2)} (lock-exception): {len(problems)} problem(s) allowed"] + ["allowed: " + p for p in problems]
        problems = []
    return problems, notes


# ---- the owner's approval, read from GitHub ----


def decide(reviews: list[dict], is_admin, head_sha: str, owners: frozenset[str] = OWNERS) -> str:
    """The latest review of each user decides; an APPROVED review of the head commit with the line in its body counts when its
    author is one of owners (or, while owners is empty, a repository admin)."""
    latest: dict[str, dict] = {}
    for r in sorted(reviews, key=lambda r: r.get("submitted_at") or ""):
        if r.get("state") in {"APPROVED", "CHANGES_REQUESTED", "DISMISSED"}:
            latest[r.get("login") or ""] = r
    found = ""
    for login, r in latest.items():
        m = MARK.search(r.get("body") or "")
        if not login or r["state"] != "APPROVED" or r.get("commit_id") != head_sha or not m:
            continue
        if (login not in owners) if owners else not is_admin(login):
            continue
        if m.group(1).lower() == "lock-exception":
            return f"lock-exception: {m.group(2).upper()}"
        found = f"bug-fix: {m.group(2).upper()}"
    return found


def event_pull(event: str, head: str, env: dict, api) -> tuple[str, str]:
    """(pull request number, its head sha) the approval is read from. pull_request*: the event's; merge_group: the queued pull request
    (gh-readonly-queue/<branch>/pr-<n>-<sha>); push: the merged pull request whose merge commit is the pushed commit."""
    if event.startswith("pull_request"):
        return env.get("PR_NUMBER", ""), env.get("PR_HEAD_SHA", "")
    if event == "merge_group":
        m = re.search(r"/pr-(\d+)-", env.get("MQ_HEAD_REF", ""))
        return (m.group(1), json.loads(api(f"pulls/{m.group(1)}"))["head"]["sha"]) if m else ("", "")
    if event == "push":
        for p in json.loads(api(f"commits/{head}/pulls")):
            if p.get("merge_commit_sha") == head and p.get("merged_at"):
                return str(p["number"]), p["head"]["sha"]
    return "", ""


def approval_from_github(event: str, head: str) -> str:
    repo = os.environ.get("GITHUB_REPOSITORY", "")

    def api(path: str, *extra: str) -> str:
        return subprocess.run(["gh", "api", f"repos/{repo}/{path}", *extra], capture_output=True, text=True, check=True).stdout

    try:
        pr, pr_head = event_pull(event, head, dict(os.environ), api)
        if not (repo and pr.isdigit() and pr_head):
            return ""
        lines = api(f"pulls/{pr}/reviews", "--paginate", "--jq", '.[] | {login: (.user.login // ""), state, body, commit_id, submitted_at}')
        reviews = [json.loads(line) for line in lines.splitlines() if line.strip()]
        admins: dict[str, bool] = {}

        def is_admin(login: str) -> bool:
            if login not in admins:
                admins[login] = api(f"collaborators/{login}/permission", "--jq", ".permission").strip() == "admin"
            return admins[login]

        return decide(reviews, is_admin, pr_head)
    except (subprocess.CalledProcessError, OSError, ValueError, KeyError, TypeError) as e:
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
        "PEMS.Web/Definitions/ModelViews.cs": "namespace PEMS.Web.Definitions;\npublic sealed class ListHandler : IActionHandler\n{\n    public string Key => \"list\";\n"
        "    public string Title(string m) => m == \"x\" ? \"a\" : \"b\";\n}\n",
        "PEMS.Web/Services/ShopService.cs": "namespace PEMS.Web.Services;\npublic class ShopService\n{\n    public string A() => \"Please select a valid record first\";\n"
        "    public int B() =>\n        1 +\n        2;\n}\n",
        "PEMS.Web/wwwroot/js/shop.js": "var a = 1;\n",
        "PEMS.Web/Views/Shop/Index.cshtml": "<div>@Model.Name</div>\n",
        "PEMS.Web/PEMS.Web.csproj": "<Project>\n  <ItemGroup>\n    <Content Include=\"wwwroot/**\" />\n  </ItemGroup>\n</Project>\n",
        "tools/module-guard/guard.py": "print(1)\n",
        f"{DEFS}/module/core/shop.json": json.dumps({"payload": {}}),
        f"{DEFS}/model/core/shop.order.json": json.dumps({"payload": {"actions": [{"handler": "operation.invoke", "parameters": {"model": "Shop", "action": "Close"}}]}}),
        f"{DEFS}/flow/core/shop.order.json": json.dumps({"payload": {"transitions": [{"key": "a", "check": "shop.vote"}],
                                                                     "stages": [{"vote": {"participants": {"function": "shop.vote"}}}]}}),
        f"{DEFS}/screen/core/shop.form.json": json.dumps({"payload": {"load": {"query": "shop.tags", "args": {"id": "param:id"}}}}),
        f"{DEFS}/screen/core/shop.pdf.json": json.dumps({"payload": {"datasets": {"rows": {"query": "shop.tags"}}}}),
    }

    def trees(changes: dict) -> tuple[dict, dict]:
        head = {**base_files, **changes}
        return base_files, {k: v for k, v in head.items() if v is not None}

    def run(changes: dict, approval: str = "", body: str = "", bootstrap: bool = False) -> list[str]:
        old = os.environ.get("PR_BODY")
        os.environ["PR_BODY"] = body   # the pull request text changes nothing
        try:
            with tempfile.TemporaryDirectory() as b, tempfile.TemporaryDirectory() as h:
                for root, files in zip((b, h), trees(changes)):
                    for rel, text in files.items():
                        Path(root, rel).parent.mkdir(parents=True, exist_ok=True)
                        Path(root, rel).write_text(text, encoding="utf-8")
                base = read_tree(Path(b), None)
                return compare(snapshot(base), snapshot(read_tree(Path(h), None), module_names(base)), approval, bootstrap)[0]
        finally:
            if old is None:
                os.environ.pop("PR_BODY", None)
            else:
                os.environ["PR_BODY"] = old

    def edit(rel: str, old: str, new: str) -> dict:
        assert old in base_files[rel], (rel, old)
        return {rel: base_files[rel].replace(old, new)}

    def append(rel: str, text: str) -> dict:
        return {rel: base_files.get(rel, "") + text}

    svc = "PEMS.Web/Services/ShopService.cs"
    eng = "PEMS.Web/Definitions/ModelViews.cs"
    orders = "PEMS.Web/Functions/Shop/Orders.cs"
    new_file = {"PEMS.Web/Functions/Shop/New.cs": "namespace PEMS.Web.Functions.Shop;\nclass N { }\n"}
    longer = edit(svc, "=> \"Please", "=> 1 + 2 + 3 + 4 + 5 + \"Please")
    logic = "".join(f"    public int B{i}(int x) => x * {i} + {i};\n" for i in range(12))
    added = lambda n, rel=svc: {rel: "namespace PEMS.Web.Services;\npublic class S\n{\n" + "".join(f"    public int B{i}() => {i};\n" for i in range(n)) + "}\n"}
    reopen = edit(orders, '"Close"', '"Reopen"')
    has = lambda problems, text: any(text in p for p in problems)
    act = f"{DEFS}/model/core/shop.order.json"
    cases = [
        (run({}) == [], "the same tree passes, with no baseline file"),
        (run({svc: base_files[svc] + "\n\n// a comment\n/* more */\n"}) == [], "blank lines and comments are not code"),
        (has(run(new_file), "new file"), "a new Functions file is refused"),
        (has(run({"PEMS.Web/Services/Hidden.cs": "namespace PEMS.Web.Functions.Shop;\nclass H { }\n"}), "outside"), "a Functions namespace file outside its folder is refused"),
        (has(run({"PEMS.Web/Functions/Shop/obj/Gen.cs": "class G { int x = 1; }\n"}), "Functions/Shop: "), "a nested obj file is counted"),
        (has(run(longer), "PEMS.Web/Services: "), "a longer line is refused"),
        (has(run(reopen), "Shop.Reopen"), "a new PemsOperation name is refused"),
        (has(run(edit(act, '"Close"', '"Open"')), "operation Shop/Open"), "re-pointing operation.invoke to a new target is refused"),
        (has(run(edit(f"{DEFS}/flow/core/shop.order.json", '"check": "shop.vote"', '"check": "shop.other"')), "check shop.other"), "a new flow check is refused"),
        (has(run(edit(f"{DEFS}/flow/core/shop.order.json", '"function": "shop.vote"', '"function": "shop.other"')), "function shop.other"), "a new vote function is refused"),
        (has(run(edit(f"{DEFS}/screen/core/shop.pdf.json", "shop.tags", "shop.other")), "query shop.other"), "a new pdf dataset is refused"),
        (has(run(edit(f"{DEFS}/screen/core/shop.form.json", "shop.tags", "shop.load")), "query shop.load"), "a new form load is refused"),
        (has(run(edit("PEMS.Web/Functions/Shop/Tags.cs", '"shop.vote"', '"shop.vote2"')), "shop.vote2"), "a new named function (through a base class) is refused"),
        (run(longer, body="owner-exception: SCRUM-1\nlock-exception: SCRUM-1\nbug-fix: SCRUM-1") != [], "the pull request text is ignored"),
        (run({**new_file, **reopen}, approval="lock-exception: SCRUM-1") == [], "the owner's lock-exception approval passes"),
        (run(added(40), approval="bug-fix: SCRUM-1") == [], "a bug-fix approval allows 40 lines"),
        (run(added(60), approval="bug-fix: SCRUM-1") != [], "a bug-fix approval refuses 60 lines"),
        (run({**added(30), **added(30, "PEMS.Web/Controllers/X.cs")}, approval="bug-fix: SCRUM-1") != [], "the bug-fix 50 lines are for the whole pull request"),
        (run(reopen, approval="bug-fix: SCRUM-1") != [], "a bug-fix approval allows no new name"),
        (run({svc: None, **edit(orders, op.format(a="Close"), "")}) == [], "removing code and names passes"),
        # A1/A2: a new handler or provider key in an engine file, and a definition that names it
        (has(run({**append(eng, "public sealed class Discount : IActionHandler\n{\n    public string Key => \"shop.discount\";\n" + logic + "}\n"),
                  **edit(act, '"operation.invoke"', '"shop.discount"')}), "shop.discount"), "A1: a new action handler key is refused"),
        (has(run(append(eng, "public sealed class P : IGridDataProvider { public string Key { get; } = \"shop.grid\"; }\n")), "shop.grid"), "A2: a new grid provider key is refused"),
        (has(run(edit(act, '"handler": "operation.invoke"', '"handler": "list"')), "handler list"), "A1: a definition naming another existing handler is a new target"),
        # A7: a page grant
        (has(run({f"{DEFS}/screen/core/shop.grant.json": json.dumps({"payload": {"grant": "shop.secret"}})}), "grant shop.secret"), "A7: a page grant name is a target"),
        # A3c/A5c/A16/A17: aliases, constructor names, named and const arguments, a pair that moves
        (has(run(append(eng, "\nclass X : NF\n{\n    public string Name => \"shop.alias-fn\";\n}\n") | {"PEMS.Web/G.cs": "using NF = PEMS.Application.Interfaces.INamedFunction;\n"}),
             "shop.alias-fn"), "A3c: a named function behind a using alias is refused"),
        (has(run({"PEMS.Web/G.cs": "global using Op = PEMS.Application.Common.PemsOperationAttribute;\n",
                  **append(eng, "public class Y\n{\n    [Op(\"Shop\", \"Discount\")]\n    public int D() => 1;\n}\n")}), "Shop.Discount"), "A5c: an aliased PemsOperation is refused"),
        (has(run(append(eng, "public sealed class Z : INamedFunction\n{\n    public Z() { Name = \"shop.ctor\"; }\n    public string Name { get; }\n}\n")), "shop.ctor"),
         "A16: a Name set in the constructor is refused"),
        (has(run(append(eng, "static class ShopNames { public const string M = \"Shop\"; }\npublic class W\n{\n    [PemsOperation(action: \"Hidden\", model: ShopNames.M)]\n"
                         "    public int H() => 1;\n}\n")), "Shop.Hidden"), "A16: named and const PemsOperation arguments are resolved"),
        (has(run({**edit(orders, op.format(a="Close"), ""), "PEMS.Application/Shop/IMore.cs": "namespace PEMS.Application.Shop;\npublic interface IMore\n{\n    "
                  + op.format(a="Close") + "\n    int Close2();\n}\n"}), "moved [PemsOperation]"), "A17: a pair that moves to new code is refused"),
        (has(run(append(eng, "public sealed class R(string n) : INamedFunction { public string Name { get; } = n; }\nclass U { object o = new R(\"shop.r\"); }\n")), "new R"),
         "A16: a new instance of a named class is refused"),
        # A23b/A20b/A22: the scanner is not fooled; names are read on the raw text too
        (has(run(append(orders, 'class T { const string Open = """" x """ /* """";\n[PemsOperation("Shop", "Hidden2")] int H() => 1;\nconst string Close = "*/"; }\n')),
             "Shop.Hidden2"), "A23b: a 4-quote raw string does not open a comment"),
        (has(run(append(orders, 'class T2 { string s = $"{"/*"}"; int a = 1 + 2 + 3 + 4 + 5 + 6 + 7 + 8; string e = "*/"; }\n')), "Functions/Shop: "),
         "A23b: an interpolation hole does not open a comment"),
        (has(run({"PEMS.Web/wwwroot/js/shop.js": "var a = 1;\nvar r = /[/*]/;\n" + "var b = a * 2 + a * 3 + a * 4;\n" * 5 + "var q = /[*/]/;\n"}),
             "PEMS.Web/wwwroot/js: "), "A20b: a JS regex class does not open a comment"),
        (has(run({"PEMS.Web/Views/Shop/Index.cshtml": "<div>@Model.Name</div>\n<script>var t = `/*`; var x = 1 + 2 + 3; var u = `*/`;</script>\n"}),
             "PEMS.Web/Views: "), "A22: a view is counted raw"),
        # A10b: shorter messages and joined lines pay for nothing
        (has(run(edit(svc, "\"Please select a valid record first\";\n    public int B() =>\n        1 +\n        2;",
                       "\"P\";\n    public int B() => 1 + 2;\n    public int C(int x) => x * 2 + 1;")), "PEMS.Web/Services: "),
         "A10b: shortening a message and joining lines frees no room for new code"),
        # A13b/A11/A12: engine files keep no module literal; every product place outside the engines is capped
        (has(run(edit(eng, 'm == "x"', 'm == "shop"')), "name a module"), "A13b: a module literal in an engine is refused"),
        (has(run(edit(eng, 'm == "x"', 'm == "shop.order"')), "name a module"), "A13b: a model key in an engine is refused"),
        (has(run({"PEMS.Web/Api/ShopApi.cs": "namespace PEMS.Web.Api;\nclass A { int X() => 1; }\n"}), "PEMS.Web/Api: "), "A11: a new file in PEMS.Web/Api is counted"),
        (has(run({"PEMS.Web/wwwroot/app/shop.cjs": "module.exports = 1;\n"}), "PEMS.Web/wwwroot/app: "), "A11: a .cjs file anywhere under wwwroot is counted"),
        (has(run({"PEMS.Infrastructure/Shop/S.cs": "class S { int X() => 1; }\n"}), "PEMS.Infrastructure/Shop: "), "A11: PEMS.Infrastructure is counted"),
        (has(run({"PEMS.Persistence/Services/S.cs": "class S { int X() => 1; }\n"}), "PEMS.Persistence/Services: "), "A12: PEMS.Persistence/Services is counted"),
        (run(append(eng, "public static class Gen { public static int Twice(int x) => x * 2; }\n")) == [], "an engine grows freely when it names no module"),
        # A4/A8/A9/A14: namespaces are normalized wherever the file is
        (has(run({"PEMS.Web/Definitions/Tags2.cs": "namespace PEMS.Web { namespace Functions.Shop { class T { } } }\n"}), "outside"), "A4: a nested namespace is folded"),
        (has(run({"PEMS.Web/Definitions/Tags3.cs": "namespace PEMS.Web. Functions .Shop;\nclass T { }\n"}), "outside"), "A8: a spaced namespace is normalized"),
        (has(run({"PEMS.Application/Shop/T.cs": "namespace PEMS.Web.Functions.Shop;\nclass T { }\n"}), "outside"), "A9: another project is read too"),
        (has(run({"PEMS.Web/Definitions/Orders.Part.cs": "namespace PEMS.Web { namespace Functions.Shop { public partial class Orders { int More() => 2; } } }\n"}), "outside"),
         "A14: a partial of a Functions class outside the home is refused"),
        (has(run({"PEMS.Web/Definitions/U.cs": "namespace PEMS.Web.\\u0046unctions.Shop;\nclass U { }\n"}), "escape"), "a \\u escape in code is refused"),
        # A6: project files and JSON outside the shipped folder
        (has(run(edit("PEMS.Web/PEMS.Web.csproj", "</ItemGroup>", "  <Compile Include=\"Shop/logic.txt\" />\n  </ItemGroup>")), "project file"), "A6: a new Compile item is refused"),
        (has(run({"PEMS.Web/DATA/extra.json": json.dumps({"handler": "operation.invoke", "parameters": {"model": "Shop", "action": "Linked"}})}), "operation Shop/Linked"),
         "A6: a definition JSON outside the shipped folder is read"),
        (has(run({"PEMS.Persistence/Seed/ShopSeed.cs": 'class S { string j = "{\\"function\\": \\"shop.seeded\\"}"; }\n'}), "function shop.seeded"),
         "A6: a definition written inside C# is read"),
        # Y1/Y4: the lock itself
        (has(run(edit("tools/module-guard/guard.py", "1", "2")), "the lock itself"), "a change to the lock needs an approval"),
        (run(edit("tools/module-guard/guard.py", "1", "2"), approval="lock-exception: SCRUM-1") == [], "a lock-exception approval may change the lock"),
        (run(edit("tools/module-guard/guard.py", "1", "2"), bootstrap=True) == [], "the bootstrap run of the pull request that adds this version"),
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
        (decide([rv("admin2", "APPROVED", "lock-exception: SCRUM-7")], lambda u: True, "h", frozenset({"owner"})) == "", "Y6: with OWNERS filled another admin does not count"),
        (decide([rv("owner", "APPROVED", "lock-exception: SCRUM-7")], lambda u: False, "h", frozenset({"owner"})) == "lock-exception: SCRUM-7", "Y6: an owner in OWNERS counts"),
    ]
    api = {"pulls/12": json.dumps({"head": {"sha": "h12"}}),
           "commits/m1/pulls": json.dumps([{"number": 9, "merge_commit_sha": "other", "merged_at": "x", "head": {"sha": "h9"}},
                                           {"number": 12, "merge_commit_sha": "m1", "merged_at": "x", "head": {"sha": "h12"}}])}.__getitem__
    cases += [
        (event_pull("merge_group", "g", {"MQ_HEAD_REF": "refs/heads/gh-readonly-queue/main/pr-12-abc"}, api) == ("12", "h12"), "Y6: a merge queue run reads the queued pull request"),
        (event_pull("push", "m1", {}, api) == ("12", "h12"), "Y6: a push reads the pull request it merged"),
        (event_pull("pull_request_review", "x", {"PR_NUMBER": "5", "PR_HEAD_SHA": "h5"}, api) == ("5", "h5"), "a review run reads its pull request"),
    ]
    cases += git_cases(base_files)
    fails = [what for ok, what in cases if not ok]
    for f in fails:
        print("SELF-TEST FAIL:", f)
    print("self-test:", "ok" if not fails else f"{len(fails)} failure(s)", f"({len(cases)} cases)")
    return 1 if fails else 0


def git_cases(base_files: dict) -> list[tuple[bool, str]]:
    """Y1: head is read from git objects (not the working tree), and a replace ref cannot swap the base."""
    out = []
    with tempfile.TemporaryDirectory() as d:
        root = Path(d)

        def g(*args: str) -> str:
            return subprocess.run(["git", "-C", d, "-c", "user.email=t@t", "-c", "user.name=t", "-c", "commit.gpgsign=false", *args],
                                  capture_output=True, text=True, check=True).stdout.strip()

        try:
            g("init", "-q")
            for rel, text in base_files.items():
                Path(d, rel).parent.mkdir(parents=True, exist_ok=True)
                Path(d, rel).write_text(text, encoding="utf-8")
            g("add", "-A")
            g("commit", "-q", "-m", "base")
            base = g("rev-parse", "HEAD")
            Path(d, "PEMS.Web/Functions/Shop/Orders.cs").write_text(base_files["PEMS.Web/Functions/Shop/Orders.cs"].replace('"Close"', '"Bad"'), encoding="utf-8")
            g("commit", "-q", "-am", "head")
            head = g("rev-parse", "HEAD")
            Path(d, "PEMS.Web/Functions/Shop/Orders.cs").write_text(base_files["PEMS.Web/Functions/Shop/Orders.cs"], encoding="utf-8")
            problems = compare(snapshot(read_tree(root, base)), snapshot(read_tree(root, head)))[0]
            out.append((any("Shop.Bad" in p for p in problems), "Y1: head is read from the commit, a working tree change hides nothing"))
            g("replace", base, head)
            problems = compare(snapshot(read_tree(root, base)), snapshot(read_tree(root, head)))[0]
            out.append((any("Shop.Bad" in p for p in problems), "Y1: a replace ref does not swap the base commit"))
        except (subprocess.CalledProcessError, OSError) as e:
            out.append((False, f"Y1: git is needed for the git cases ({type(e).__name__})"))
    return out


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--base", help="the base commit (sha or ref) to compare with")
    ap.add_argument("--head", help="the head commit; the working tree when not given")
    ap.add_argument("--repo", help="the repository folder; the current one when not given")
    ap.add_argument("--report", action="store_true", help="print only, never fail")
    ap.add_argument("--ci", action="store_true", help="read the approval of the event's pull request from GitHub (GITHUB_EVENT_NAME)")
    ap.add_argument("--bootstrap", action="store_true", help="the one pull request that adds this version: the lock's own files may change")
    ap.add_argument("--snapshot", action="store_true")
    ap.add_argument("--self-test", action="store_true")
    ap.add_argument("--lock-version", action="store_true")
    a = ap.parse_args()
    if a.lock_version:
        print(LOCK_VERSION)
        return 0
    if a.self_test:
        return self_test()
    root = Path(a.repo or git(Path.cwd(), "rev-parse", "--show-toplevel").decode().strip())
    head_files = read_tree(root, a.head)
    problems, notes = [], []
    if a.snapshot:
        print(json.dumps(snapshot(head_files), indent=1))
        return 0
    if not a.base or set(a.base) == {"0"}:
        notes.append("no base commit, nothing to compare")
        head = snapshot(head_files)
    else:
        try:
            base_files = read_tree(root, a.base)
        except subprocess.CalledProcessError:
            print(f"MODULE-CODE: the base commit {a.base} cannot be read (fetch it first)")
            return 0 if a.report else 1
        approval = os.environ.get("LOCK_APPROVAL", "") if not a.ci else approval_from_github(os.environ.get("GITHUB_EVENT_NAME", ""),
                                                                                              git(root, "rev-parse", a.head or "HEAD").decode().strip())
        if a.ci and os.environ.get("GITHUB_OUTPUT"):
            with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as f:
                f.write(f"approval={approval}\n")
        if approval:
            notes.append(f"approval read from GitHub: {approval}")
        head = snapshot(head_files, module_names(base_files))
        problems, notes2 = compare(snapshot(base_files), head, approval, a.bootstrap)
        notes += notes2
    for n in notes:
        print("MODULE-CODE note:", n)
    for p in problems:
        print("MODULE-CODE:", p)
    t, n = sum(s[0] for s in head["size"].values()), sum(s[1] for s in head["size"].values())
    print(f"module code: {n} code lines ({t} tokens) in {len(head['size'])} places; {len(head['operations'])} operations, "
          f"{len(head['named'])} locked names, {len(head['targets'])} C# targets in definitions, "
          f"{sum(head['literals'].values())} module literals in engines; {len(problems)} problem(s)" + (" (report only)" if a.report else ""))
    return 0 if a.report or not problems else 1


if __name__ == "__main__":
    sys.exit(main())
