#!/usr/bin/env python3
"""Module code lock (SCRUM-1250, SCRUM-1369; owner decisions 2026-12-16, 2026-12-17 and 2026-12-24, guideline 10 sections 0.2a, 0.2b and 4a).

The rule it holds for main (owner 2026-12-24): every code line is generic; everything specific is a definition. Working branches are free: the
workflow runs for pull requests to main, the merge queue and pushes to main only.

Good work is never refused: engines and components grow freely (new inputs, handlers, providers, kinds, gates, registrations; never a
module slug, table or entity type inside an engine, the owner rule of 2026-12-20: engine-names), and so do the platform folders, vendor libraries, project references and packages, tests, docs and tools.
Bad manners are refused, and every refusal teaches the pattern-based way instead (patterns.json, the same table as plan_check.py):

  names - a NEW name is refused, a removed one is fine:
          operations       [PemsOperation] pairs outside the tests (aliases, named and const arguments resolved); moving one is not
                           refused by name (a rename is harmless): the size of its module place decides
          module-named     the Name or Key of a named function, query, import step, row grant, handler, provider, kind or gate that serves
                           one module: '<module>.x', or a part that starts with a module key or MODULE_WORDS ('moc-raise', 'core.moc-risk'),
                           or its class lives in a MODULE place or in a file named for a module (an engine folder too: MocRisk.cs)
          named-classes    a new class that implements one of those interfaces in a MODULE place
          loose-named      a new such class outside the engines and the platform: move it to an engine folder (allowed)
          targets          a definition that calls a new module C# target: a {model, action} pair or 'operation' (a [PemsOperation]), or
                           a function, check, query, import hook, row grant, handler, provider or kind that is module-named; in the shipped
                           definitions, in any product JSON and in JSON written inside C#. A new engine key (not module-named) is fine.
          files            a new file in the module home PEMS.Web/Functions that grows it (a rename passes);  misplaced  namespace
                           PEMS.Web.Functions.<M> outside its folder
          loose-files      a new product code file that no row decides and that names a module (a slug, table or entity type), or any code in
                           ACCEPTED_DEFS (v7; generic code and a rename pass)
          page-named       a new engine or component file named for an accepted page (ACCEPTED_WORDS: LoginCard.cs)
          build-items      a new Compile item or default-item switch in a project file (it compiles files the lock does not read)
          escapes          a \\u escape in C# code outside strings (it can hide a name)
  size  - the code tokens and lines of each MODULE place only go down (a string literal is one token, comments are not code). Only
          ADDED code is growth (v5): a file is compared with its own content at the base, so a file that is counted under another
          place now (it lost its last [PemsOperation], or one of its operation models), or that was renamed or moved with the same
          code, brings its base size with it (never more than its size now): moved, not grown (a note names it). Only module code
          moves: an open file that the pull request renames or edits into a module place is new module code
  calls - the definition sites that call module C# (the targets above, counted) only go down, per operation model or module (so a
          definition cannot be re-pointed to another module's C#); the platform's own admin operations (PLATFORM_OPERATIONS) are free
  lock  - tools/module-guard, .github/workflows and .github/CODEOWNERS change only with a lock-exception approval

MODULE_PLACES and OPEN_PLACES below decide every file. An existing file that matches no row stays open and is listed as unsure by --places
and --explain; a NEW one passes when it names no module, else it is refused (loose-files): what is specific belongs in a definition.
Accepted pages (ACCEPTED_CODE: sign-in, recovery, break-glass, one-time secret) only shrink; their definitions are JSON in ACCEPTED_DEFS.
A growth refusal names the bug-fix approval path; a size growth whose words say little points to plan_check.py <module>.

The CI job runs the BASE commit's copy of this script on git objects (replace refs off), so a pull request cannot loosen the lock it is
checked by. Exceptions come from GitHub, never from the pull request text: an APPROVED review on the head commit by a repository admin
or by one of OWNERS (logins compared without case), with `lock-exception: SCRUM-n` (everything passes) or `bug-fix: SCRUM-n` (FIX_LINES code lines and FIX_TOKENS
tokens more in module places, never a new name); or, simpler, a never-edited comment of such a user on the pull request with the same
line followed by `@` and the head commit's sha (7 characters or more): `lock-exception: SCRUM-n @f2d75e3`; then re-run the job.

Standard library only. Usage:
  python tools/module-guard/plan_check.py <plan.md | plan.json | module-key>     before coding: the pattern for each need
  python tools/module-guard/module_code.py --explain [--base origin/main]        before pushing: the teaching messages, never fails
  python tools/module-guard/module_code.py --base origin/main [--head REV] [--report]   compare (head: the working tree by default)
  python tools/module-guard/module_code.py --places | --snapshot [--head REV]      the place of every file / the counts as JSON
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

LOCK_VERSION = 7   # 7: the rule for main (owner 2026-12-24, SCRUM-1369): the direction decides (see direction()) and nothing goes backward, a new loose file names no module, accepted pages only
                   #    shrink and their definitions stand in ACCEPTED_DEFS, no engine or component is named for an accepted page.
                   # 6: good work passes (owner 2026-12-23): code lines with an old module name moved between engine files, a class moved between
                   #    module files; the refusal of a name in an engine says which definition input to use.
                   # 5: growth is added code only (a re-attributed, renamed or moved file is not growth), OWNERS count next to the admins,
                   #    a type name read from the raw text needs the shape of a declaration (prose in a comment is no class).
                   # 4: MODULE_PLACES / OPEN_PLACES, engines uncapped, teaching messages, WORD_KEYS / MODULE_WORDS / PLATFORM_OPERATIONS,
                   #    per-model places and calls. 3: own job, git objects only, tokens.

HOME = "PEMS.Web/Functions"
DEFS = "PEMS.Persistence/Definitions/System"
TESTS = ("PEMS.Tests/", "PEMS.UI.Tests/")   # not shipped: no size, no names, no JSON targets
GENERATED = ("PEMS.Migrations/",)   # schema migrations: read only for definitions written inside C# (EMBED)
LOCKED_FILES = ("tools/module-guard/", ".github/workflows/", ".github/CODEOWNERS")   # the lock itself: a change needs a lock-exception approval
PATTERNS_FILE = "tools/module-guard/patterns.json"

# ---- places. The first row that matches decides. ----
# MODULE_PLACES: hard-coded module code. Its size only goes down, a new named class there is refused, a name declared there is module-named.
MODULE_PLACES = (
    ("home", "PEMS.Web/Functions/<M>/ and any file whose namespace is PEMS.Web.Functions.<M> (the module home, closed to new code)"),
    ("operation", "a class with [PemsOperation] members or that implements an interface with them, and that interface (module services "
                  "and contracts), anywhere outside the tests; one place per operation model ('operations of MOC'), so module code "
                  "cannot move from one module to another; the platform's own models (PLATFORM_OPERATIONS) are open"),
    ("module-named", "a product code file outside the engines whose folder (below its project and CONTAINERS) or file name starts with a "
                     "module key or one of its MODULE_WORDS: PEMS.Web/Services/OrganizationPageService.cs, PEMS.Persistence/Seed/"
                     "MOCWorkflowSeeder.cs, PEMS.Web/Controllers/MocController.cs, PEMS.Web/Views/Moc/, PEMS.Web/Helpers/VdrUi.cs; "
                     "WORD_KEYS match a new file only by a whole folder name"),
)
# Accepted pages (docs/design/ACCEPTED_HAND_WRITTEN_VIEWS.md): only their definition may stay in code. The hand-written views, their view models and
# their own css only go down; the engines and components they use are generic like all others.
ACCEPTED_DEFS = "PEMS.Web/AcceptedPages/"   # JSON definitions only: a code file here is refused (loose-files), a call to module C# as well (targets)
ACCEPTED_CODE = ("PEMS.Web/Views/Account/", "PEMS.Web/Views/AccountRecovery/", "PEMS.Web/Views/RecoveryCodes/", "PEMS.Web/Views/BreakGlass/",
                 "PEMS.Web/Views/FormHost/Secret.cshtml", "PEMS.Web/Models/Account/", "PEMS.Web/wwwroot/css/auth.css")
ACCEPTED_PLACE = "accepted pages"
ACCEPTED_WORDS = frozenset({"login", "signin", "breakglass", "accountrecovery", "recoverycode", "recoverycodes"})
# OPEN_PLACES: engines, components and the platform. They grow freely, but an engine or component names no module (owner 2026-12-20, SCRUM-1250):
# no module slug, module table name or module entity type in its code (the 'engine-names' check; existing names only go down).
OPEN_PLACES = (
    ("PEMS.Web/Functions/EngineRegistrations", "the engine scan of the module home"),
    ("PEMS.Web/Definitions/", "engines"), ("PEMS.Application/Definitions/", "engines"), ("PEMS.Persistence/Definitions/", "engines"),
    ("PEMS.UI/", "components"), ("PEMS.UI.Abstractions/", "components"),
    ("PEMS.Domain/", "platform: domain"), ("PEMS.Shared/", "platform"), ("PEMS.Licensing/", "platform: licensing"),
    ("PEMS.Infrastructure/", "platform: infrastructure"), ("PEMS.AI/", "platform: AI"),
    ("PEMS.Migrations/", "platform: migrations"), ("PEMS.Persistence/Context/", "platform: persistence context"),
    ("PEMS.Persistence/Configurations/", "platform: persistence configuration"), ("PEMS.Persistence/Identity/", "platform: identity"),
    ("PEMS.Application/Common/", "platform"), ("PEMS.Application/Expressions/", "engines"), ("PEMS.Application/Grids/", "engines"),
    ("PEMS.Application/Imports/", "engines: staged import"), ("PEMS.Application/Numbering/", "engines: numbering"),
    ("PEMS.Application/Uploads/", "engines: uploads"), ("PEMS.Application/Validation/", "engines: validation"),
    ("PEMS.Application/Migration/", "platform: migrator"), ("PEMS.Application/ActorResolution/", "engines: actors"),
    ("PEMS.Application/Exceptions/", "platform"), ("PEMS.Web/Program.cs", "platform: start"), ("PEMS.Web/Api/", "platform: API"),
    ("PEMS.Web/Hubs/", "platform: notifications hub"),
    ("PEMS.Web/wwwroot/lib/", "vendor library"), ("PEMS.Web/wwwroot/dist/", "vendor bundle"),
    ("PEMS.Application/Organization/IOrganizationSubordinateResolver.cs", "platform: actor resolution"),
    ("PEMS.Application/Organization/OrganizationResolverContracts.cs", "platform: actor resolution"),
    ("PEMS.Persistence/Servises/OrganizationResolver.cs", "platform: actor resolution"),
    ("PEMS.Persistence/Servises/OrganizationSubordinateResolver.cs", "platform: actor resolution"),
    ("PEMS.Persistence/Servises/OrganizationManagerChain.cs", "platform: actor resolution"),
    # '*/' rows: platform folders inside any project. A file there that is NAMED for a module (MocUi.cs, MocRiskDto.cs) is module code.
    ("*/Security/", "platform: security"), ("*/Navigation/", "platform: navigation"), ("*/Helpers/", "platform: helpers"),
    ("*/Configuration/", "platform: configuration"), ("*/Localization/", "platform: localization"), ("*/Diagnostics/", "platform: diagnostics"),
    ("*/Licensing/", "platform: licensing"), ("*/DTOs/", "platform: DTOs"), ("*/Dtos/", "platform: DTOs"),
    ("*/Initialization/", "platform: start"), ("*/Workflow/", "platform: workflow engine"),
)
# Module keys that are ordinary words (WorkCalendarService, AiProviderSettings, HelpTextCache, survey-renderer.js are platform names).
# For these a NEW file is module-named by a whole folder name (Views/Survey/) or when only MODULE_SUFFIX words follow the key
# (WarehouseController, QualitySeeder); an existing file keeps its place; a name needs '<key>.'.
WORD_KEYS = frozenset({"ai", "help", "work", "documents", "imports", "assets", "services", "survey", "workspace", "tasks", "quality",
                       "maintenance", "production", "productivity", "reliability", "indicators", "maturity", "permits", "supply",
                       "warehouse", "organization"})
MODULE_SUFFIX = frozenset({"controller", "service", "services", "seeder", "workflow", "page", "pages", "row", "rows", "dto", "dtos", "view",
                           "views", "model", "models", "repository", "job", "jobs", "ui", "helper", "helpers", "list", "details", "detail",
                           "form", "query", "queries", "options", "report", "reports", "export", "import", "handler", "provider", "rules",
                           "validator", "api", "hub", "component", "components", "data", "admin", "dashboard", "index", "home", "manager"})
# Other words that name one module, read like its key (for new files too): LetterComposeService is correspondence, TaskManager/ is tasks.
MODULE_WORDS = {
    "work": ("workorder", "workrequest"),
    "correspondence": ("letter", "letters"), "tasks": ("taskmanager",), "maintenance": ("cmms",),
    "quality": ("qc", "ncr", "itp", "inspection"), "reliability": ("rcm", "fmea"),
    "warehouse": ("inventory", "sparepart", "materialstock", "materialrequisition", "storerequisition", "stockrow", "irn", "replenishment",
                  "netdemand"),
    "documents": ("transmittal", "dcc", "mdr"), "permits": ("permit", "gastest", "simops"),
    "supply": ("purchaseorder", "procurement", "preprocurement"),
}
# [PemsOperation] models of the platform's own admin pages: their services may grow (a new operation is still refused).
PLATFORM_OPERATIONS = frozenset({"Authorization", "Licence", "DatabaseUpdate", "Designer", "Definition", "Migrator", "NavigationMenu",
                                 "NavigationVisibility", "Numbering", "Packager", "PermissionMatrix", "SavedFilter",
                                 "Users", "WorkflowManagement"})
# Folders that only group files of a kind: never read as a module name (PEMS.Web/Services is not the module 'services').
CONTAINERS = {"services", "servises", "controllers", "views", "areas", "api", "v1", "v2", "models", "repositories", "backgroundjobs", "seed",
              "workflow", "interfaces", "entities", "pages", "wwwroot", "js", "css", "shared", "components", "datamigrations",
              "initialization", "resources", "templates", "data", "properties", "images", "app", "common", "partials", "scripts", "styles"}
SIZE_EXT = {".cs", ".cshtml", ".razor", ".js", ".mjs", ".cjs", ".jsx", ".ts", ".tsx", ".mts", ".cts", ".vue", ".svelte",
            ".css", ".scss", ".sass", ".less", ".html", ".htm"}
BUILD_EXT = {".csproj", ".props", ".targets"}
JS_EXT = {".js", ".mjs", ".cjs", ".jsx", ".ts", ".tsx", ".mts", ".cts"}

# Classes found by a name at run time (GetServices<...>() and a Name or Key).
NAMED = {"INamedFunction", "INamedQuery", "INamedDownload", "IImportStep", "IRowGrantSource",
         "IActionHandler", "IGridDataProvider", "IDataSourceProvider", "IDefinitionPart", "IDefinitionOpenGate"}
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
CALL_SIBLINGS = {"handler", "provider", "function", "query", "operation", "check", "hook", "hooks", "model", "service", "action"}   # a data value 'kind' is no target
SKIP = {"args", "legacy"}   # argument values (field:x, param:x) and old-name maps are not targets
FIX_LINES = 50                  # a bug-fix approval: code lines more in module places, in total for the pull request
FIX_TOKENS = FIX_LINES * 12     # and the code tokens of those lines
MARK = re.compile(r"\b(lock-exception|bug-fix)\s*:\s*(SCRUM-\d+)", re.I)
# OWNER: the GitHub logins whose approval or comment counts like a repository admin's (compared without case). Changed only by the owner's
# own word: hamidm313 added on 2026-12-23 (SCRUM-1344, "yes, put hamidm313 in the owners list and fix the false reds").
OWNERS: frozenset[str] = frozenset({"hamidm313"})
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
_RAW_LEAD = re.compile(r"(?:^|[\n;{}\]]|\*/|\b(?:public|private|protected|internal|static|sealed|abstract|partial|readonly|file|unsafe|new|ref|record))\s*$")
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
BUILD_ITEM = re.compile(r"<\s*Compile\b[^>]*\b(?:Include|Link)\s*=[^>]*>"
                        r"|<\s*(?:EnableDefault\w*Items|DefaultItemExcludes\w*)\s*>[^<]*<", re.I)   # references and packages are free
ESCAPE = re.compile(r"\\[uU][0-9a-fA-F]{4}")

# ---- reading a tree: the working tree or a commit (git objects, replace refs off) ----


def is_product(rel: str) -> bool:
    return rel.split("/")[0].startswith("PEMS.") and not rel.startswith(TESTS + GENERATED)


def relevant(rel: str) -> bool:
    parts = rel.split("/")
    if (len(parts) > 1 and parts[1] in {"bin", "obj"}) or ("node_modules" in parts and not rel.lower().endswith(".cs")) or parts[0] == ".git":
        return False   # C# in a folder named node_modules is compiled outside the Web project, so it is read   # only the project-level bin/obj: a nested obj inside PEMS.Web/Functions is compiled, so it is counted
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


def service_of(node):
    """The service of an operation: its word, or the older one "model" when it names a class (branches from before SCRUM-1497)."""
    named = node.get("service") or node.get("model")
    return named if isinstance(named, str) and ("service" in node or named[:1].isupper()) else None


def targets_in(node, found: set, sites: Counter, parent: str = "") -> None:
    if isinstance(node, dict):
        if (service := service_of(node)) and isinstance(node.get("action"), str):
            t = f"operation {service}/{node['action']}"
            found.add(t)
            sites[t] += 1
        for k, v in node.items():
            if k in KEYS and isinstance(v, str) and KEYS[k][0] in (None, parent) and (k != "kind" or parent == "" or CALL_SIBLINGS & node.keys()):
                found.add(f"{k} {v}")
                sites[f"{k} {v}"] += 1
            if k not in SKIP:
                targets_in(v, found, sites, k)
    elif isinstance(node, list):
        for v in node:
            targets_in(v, found, sites, parent)


PLATFORM_KEYS = {"core", "admin", "definition-studio"}   # the platform's own keys: every engine names them; the studio is the platform


def module_names(files: dict[str, str]) -> set[str]:
    """The module keys (module/<appKey>/<key>.json), without the platform's own."""
    keys = set()
    for rel in files:
        parts = rel[len(DEFS) + 1:].split("/") if rel.startswith(DEFS + "/") and rel.endswith(".json") else []
        if len(parts) == 3 and parts[0] == "module" and parts[2][:-5] not in PLATFORM_KEYS:
            keys.add(parts[2][:-5])
    return keys


_WORD = re.compile(r"[A-Z]+(?=[A-Z][a-z])|[A-Z]?[a-z]+|[A-Z]+|\d+")


def words_of(text: str) -> list[str]:
    """Lower-case words of a name: 'MOCWorkflowSeeder' -> moc workflow seeder, 'moc-list' -> moc list."""
    return [w.lower() for w in _WORD.findall(text)]


def open_row(rel: str) -> tuple[str, str] | None:
    """The OPEN_PLACES row (prefix, why) of a path, or None."""
    for prefix, why in OPEN_PLACES:
        if (prefix.startswith("*/") and "/" + prefix[2:] in "/" + rel) or (not prefix.startswith("*/") and rel.startswith(prefix)):
            return prefix, why
    return None


def open_place(rel: str) -> str | None:
    """Why a path is open (an OPEN_PLACES row), or None."""
    row = open_row(rel)
    return row[1] if row else None


def module_words(modules: set[str]) -> dict[str, str]:
    """{word: module key}: each key without '-', and its MODULE_WORDS."""
    norm = {m.replace("-", ""): m for m in modules}
    for m, extra in MODULE_WORDS.items():
        if m in modules:
            norm.update({w: m for w in extra if w not in norm})
    return norm


def named_module(rel: str, modules: set[str], known: bool = True) -> str | None:
    """The module a path is named for: a folder below the project (not a CONTAINER) or the file name starts with a module key or one of
    its MODULE_WORDS. known False (a new file): a WORD_KEYS key counts only as a whole folder name."""
    norm = module_words(modules)
    parts = rel.split("/")[1:]
    if not parts:
        return None
    parts[-1] = parts[-1].split(".")[0]
    for i, seg in enumerate(parts):
        if seg.lower() in CONTAINERS:
            continue
        is_file = i == len(parts) - 1
        for cand in ([seg, seg[1:]] if re.match(r"I[A-Z]", seg) else [seg]):
            w = words_of(cand)
            for k in range(1, min(len(w), 4) + 1):
                key = norm.get("".join(w[:k]))
                if not key:
                    continue
                if key in WORD_KEYS and "".join(w[:k]) == key.replace("-", "") and not known and k < len(w) \
                        and (not is_file or any(x not in MODULE_SUFFIX for x in w[k:])):
                    continue   # 'WorkCalendarService', 'survey-renderer': ordinary words in a new name
                return key
    return None


def place_of(rel: str, modules: set[str], op_models: set[str] | None = None, known: bool = True) -> tuple[str, str]:
    """('module', label) or ('open', why) or ('unsure', '') for a product code file (not the home, which is found by namespace too).
    op_models: the [PemsOperation] models of an operation file (None: not one)."""
    if op_models is not None:
        if op_models and op_models <= PLATFORM_OPERATIONS:
            return "open", "platform: an admin page's operations (PLATFORM_OPERATIONS)"
        return "module", f"operations of {'+'.join(sorted(op_models)) or '?'}"
    if rel.startswith(ACCEPTED_CODE):
        return "module", ACCEPTED_PLACE
    row = open_row(rel)
    m = named_module(rel, modules, known) if not row or row[0].startswith("*/") else None
    if row and not m:
        return "open", row[1]
    if m:
        parts = rel.split("/")
        where = "/".join(parts[:2]) if len(parts) > 2 else parts[0]
        return "module", f"{m} code in {where}"
    return "unsure", ""


def snapshot(files: dict[str, str], modules: set[str] | None = None, known: set[str] | None = None) -> dict:
    """known: the paths of the base commit (None: every file is known). A new file is matched to a WORD_KEYS module by its folder only."""
    sets = {k: set() for k in [*WHY, "operation-sites"]}
    ops, sites, named, named_classes, targets = sets["operations"], sets["operation-sites"], sets["module-named"], sets["named-classes"], sets["targets"]
    sizes: dict[str, list[int]] = {}
    file_sizes: dict[str, list] = {}
    target_sites: Counter = Counter()
    generic_named: set[str] = set()
    unsure: list[str] = []
    cs = {rel: text for rel, text in files.items() if rel.endswith(".cs")}
    product = [rel for rel in cs if is_product(rel)]
    modules = module_names(files) if modules is None else modules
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
        """(keyword, type name, names after ':') of the raw text: a fast first filter (str.find, no regex over 125 MB). The keyword
        must stand like a declaration (first on its line, or after ; { } ] or a modifier): 'the record engine: ...' in a comment is
        prose, not a record named engine (v5; it made every later comment with those two words a 'new class')."""
        if rel not in quick:
            text, found = cs[rel], []
            for kw in ("class", "record", "struct", "interface"):   # any white space may follow the keyword (a tab, a line break)
                i = text.find(kw)
                while i >= 0:
                    m = _HEADER.match(text, i + len(kw))
                    if m and (i == 0 or not (text[i - 1].isalnum() or text[i - 1] == "_")) and _RAW_LEAD.search(text[max(0, i - 40):i]):
                        found.append((kw, m.group(1), set(re.findall(r"[A-Za-z_]\w*", m.group(2) or ""))))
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

    # 1. what definitions call: the shipped definitions (counted per site), any product JSON, JSON written inside C#
    for rel, text in files.items():
        if rel.endswith(".json") and (rel.startswith(DEFS + "/") or is_product(rel)) and "/wwwroot/lib/" not in rel:
            try:
                targets_in(json.loads(text), targets, target_sites if rel.startswith(DEFS + "/") else Counter())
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
    # 3. operations outside the tests: the pair (raw text and code both read), and where it is declared
    attr_re = re.compile(r"(?<![\w.])(?:[\w]+\s*\.\s*)*(" + "|".join(sorted(map(re.escape, attrs))) + r")\s*\(")
    op_files: set[str] = set()
    op_models: dict[str, set[str]] = {}
    for rel, text in cs.items():
        if rel.startswith(TESTS) or not any(a in text for a in attrs):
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
                    if where and nc[:m.start()].rstrip()[-1:] in ("[", ",", ":"):   # used as an attribute, not its own constructor
                        op_files.add(rel)
                        op_models.setdefault(rel, set()).add(pair.split(".")[0])
                        inner = [d for d in found if d[3] <= m.start() <= d[4]]
                        owner = min(inner, key=lambda d: d[4] - d[3])[1] if inner else "?"
                        sites.add(f"{pair} @ {rel} :: {owner}.{member_after(nc, m.end())}")
    platform_only = {rel for rel, models in op_models.items() if models <= PLATFORM_OPERATIONS}
    for item in [i for i in ops if i.split(".")[0] in PLATFORM_OPERATIONS]:   # an operation of the platform's own admin pages is no module code (v7)
        if {x.split(" @ ")[1] for x in sites if x.startswith(item + " @ ") and " :: " not in x} <= platform_only:
            ops.discard(item)
    op_ifaces = {name: rel for rel in sorted(op_files) for kind, name, _, start, end in decls(rel)
                 if kind == "interface" and "PemsOperation" in lx(rel)[0][start:end]}
    if op_ifaces:
        for rel in product:
            if rel not in op_files and any(op_ifaces.keys() & b for kw, _, b in quick_types(rel) if kw != "interface"):
                impl = {i for d in decls(rel) if d[0] != "interface" for i in op_ifaces.keys() & d[2]}
                if impl:
                    op_files.add(rel)
                    op_models[rel] = {m for i in impl for m in op_models.get(op_ifaces[i], ())}
    # 4. the place of every product code file: the home (by namespace too), MODULE_PLACES, OPEN_PLACES, else unsure (open)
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
                if not open_place(rel):
                    places[rel] = f"Functions/{module}"
                inside = rel.startswith(f"{HOME}/{module}/") or (module == "(root)" and rel.startswith(HOME + "/") and rel.count("/") == 2)
                if not inside:
                    sets["misplaced"].add(rel)
        if rel.startswith(HOME + "/"):
            sets["files"].add(rel)
            if rel not in places and not open_place(rel):
                places[rel] = "Functions/" + (rel.split("/")[2] if rel.count("/") > 2 else "(root)")
        if rel in places or ext not in SIZE_EXT or not is_product(rel):
            continue
        kind, label = place_of(rel, modules, op_models.get(rel, set()) if rel in op_files else None, known is None or rel in known)
        if kind == "module":
            places[rel] = label
        elif kind == "unsure":
            unsure.append(rel)
    for rel, place in sorted(places.items()):
        c, n = size(files[rel], True) if "/wwwroot/lib/" in rel else size(lx(rel)[1])
        s = sizes.setdefault(place, [0, 0])
        s[0] += c
        s[1] += n
        file_sizes[rel] = [place, c, n]
    # 5. named classes and their names (Name / Key), from code and from the raw text; module-named when the class is in a module place,
    #    in a file named for a module (an engine folder too: MocRisk.cs) or the name is module-prefixed. A new named class outside the
    #    engines and the platform (an unsure place) is 'loose': an engine piece belongs in an engine folder.
    distinct = modules - WORD_KEYS
    unsure_set = set(unsure)
    candidates = sorted(r for r in product if r in seen or any(n in named_types for _, n, _ in quick_types(r)))
    for rel in candidates:
        text = cs[rel]
        nc = lx(rel)[0]
        found = decls(rel)
        by_code = {d[1] for d in found if d[1] in named_types and d[0] != "interface"}
        by_raw = {n for kw, n, b in quick_types(rel) if kw != "interface" and (n in named_types or b & named_types)}
        in_module = rel in places or bool(named_module(rel, distinct))
        if in_module:
            named_classes.update(f"{c} @ {rel}" for c in by_code | by_raw)
        elif rel in unsure_set:
            sets["loose-named"].update(f"{c} @ {rel}" for c in by_code | by_raw)
        confused = bool(by_raw - by_code)   # the scanner and the raw text disagree: every Name/Key of the file counts
        for src in (nc, text):
            for rx in (VALUE_PROP, VALUE_SET):
                for m in rx.finditer(src):
                    inner = [d for d in found if d[3] <= m.start() <= d[4]]
                    owner = min(inner, key=lambda d: d[4] - d[3])[1] if inner else "?"
                    if owner in named_types or confused:
                        for name in resolve(m.group(1), owner):
                            if in_module or module_prefixed(name, modules):
                                named.add(name)
                            elif not name.startswith("?"):
                                generic_named.add(name)
    # 6. engines and components name no module (owner 2026-12-20): a module slug or table name in a string, or a module entity type in code
    sets["engine-names"].update(engine_names(files, modules, lx))
    loose_names = engine_names(files, modules, lx, {rel for rel in unsure if rel.endswith(".cs")})   # what a file no row decides names
    out = {k: sorted(v) for k, v in sets.items()}
    out.update({"size": dict(sorted(sizes.items())), "file-sizes": file_sizes, "target-sites": dict(sorted(target_sites.items())),
                "generic-named": sorted(generic_named - named), "unsure": sorted(unsure), "loose-names": sorted(loose_names), "modules": sorted(modules)})
    return out


def is_engine(rel: str) -> bool:
    """An engine or component C# file: an OPEN_PLACES row whose reason is 'engines...' or 'components', outside the tests."""
    row = open_row(rel)
    return rel.endswith(".cs") and not rel.startswith(TESTS + GENERATED) and bool(row) and (row[1].startswith("engines") or row[1] == "components")


def shrunk_rename(rel: str, texts: dict[str, str], base_texts: dict[str, str]) -> bool:
    """A file that is an old one under a new name: every code line but its declarations stood in one file that is gone at the head."""
    ext = os.path.splitext(rel)[1]
    lines = lambda text: [" ".join(x.split()) for x in lex(text, ext)[0].splitlines() if x.strip()]
    mine = Counter(x for x in lines(texts[rel]) if not DECL.search(x))
    return bool(mine) and any(not mine - Counter(lines(t)) for r, t in base_texts.items() if r not in texts and r.endswith(ext) and is_product(r))


def page_named(rel: str) -> bool:
    """An engine or component file (code, css, script) whose name holds the name of an accepted page: LoginCard.cs, pems-sign-in.css."""
    row = open_row(rel)
    if not row or not (row[1].startswith("engines") or row[1] == "components") or os.path.splitext(rel)[1].lower() not in SIZE_EXT:
        return False
    w = words_of(rel.rsplit("/", 1)[-1].split(".")[0])
    return any("".join(w[i:j]) in ACCEPTED_WORDS for i in range(len(w)) for j in range(i + 1, min(len(w), i + 2) + 1))


def engine_names(files: dict[str, str], modules: set[str], lx, which=None) -> set[str]:
    """Items 'file :: kind token #n' for every module name an engine or component file holds (owner 2026-12-20: nothing in an engine or a
    component is module- or model-specific): slug = a string part that is a module key or starts with '<key>.' / '<key>-' (a WORD_KEYS key
    only with '<key>.' or a kebab name of 3 or more parts); table = a string equal to the table of a module entity (ToTable in the
    persistence configurations); entity = the class of a module entity used in code. A module word is read like named_module does. The
    numbering '#n' makes one more occurrence a new item and one less a removed item, so a count can only go down."""
    if not modules:
        return set()
    norm = module_words(modules)
    norm.update({w[:-1]: k for w, k in list(norm.items()) if w.endswith("s") and len(w) > 4 and w[:-1] not in norm})

    def module_of_name(name: str) -> str | None:
        w = words_of(name)
        for k in range(1, min(len(w), 4) + 1):
            if "".join(w[:k]) in norm:
                return norm["".join(w[:k])]
        return None

    tables, entities = set(), set()
    for rel, text in files.items():
        if rel.startswith("PEMS.Persistence/Configurations/") and rel.endswith(".cs"):
            tables.update(t for t in re.findall(r'ToTable\("([^"]+)"', text) if module_of_name(t))
        elif rel.startswith("PEMS.Domain/Entities/") and rel.endswith(".cs"):
            entities.update(n for n in re.findall(r"\b(?:class|record|enum)\s+([A-Z]\w*)", text) if module_of_name(n))
    chunk = re.compile(r"[A-Za-z0-9_.\-]+")
    ident = re.compile(r"\b[A-Z]\w*")
    found: Counter = Counter()
    for rel in sorted(files):
        if not (is_engine(rel) if which is None else rel in which):
            continue
        _, mk, spans, _ = lx(rel)
        text = files[rel]
        for a, b, kind in spans:
            if kind != 1:
                continue
            for ch in chunk.findall(text[a:b]):
                c = ch.lower()
                for key in modules:
                    word = key in WORD_KEYS
                    if (c.startswith(key + ".") or (not word and (c == key or c.startswith(key + "-")))
                            or (word and c.startswith(key + "-") and c.count("-") >= 2)):
                        found[(rel, "slug", ch)] += 1
                        break
                else:
                    if ch in tables:
                        found[(rel, "table", ch)] += 1
        for m in ident.finditer(mk):
            if m.group(0) in entities:
                found[(rel, "entity", m.group(0))] += 1
        if which is not None:   # a loose file: a type named after a module entity serves that module only (IMaintenanceStrategyCommandService)
            for m in DECL.finditer(mk):
                name = re.sub(r"^I(?=[A-Z])", "", m.group(2))
                if any(name.startswith(e) and not name[len(e):len(e) + 1].islower() for e in entities):
                    found[(rel, "type", m.group(2))] += 1
    return {f"{rel} :: {kind} {tok} #{i}" for (rel, kind, tok), n in found.items() for i in range(1, n + 1)}


def module_prefixed(name: str, modules: set[str]) -> bool:
    """A name that serves one module: '<module>.<slug>' (a platform key such as core is not a module), or any part of it that starts
    with a key that is not an ordinary word or with one of MODULE_WORDS: 'moc-raise', 'mocRaise', 'core.moc-risk', 'letter-folders'."""
    if "." in name and name.split(".", 1)[0] in modules:
        return True
    norm = {w: m for w, m in module_words(modules).items() if m not in WORD_KEYS or w != m.replace("-", "")}
    for seg in re.split(r"[.:/]", name):
        w = words_of(seg)
        if any("".join(w[:k]) in norm for k in range(1, min(len(w), 3) + 1)):
            return True
    return False


def module_of(target: str, modules: set[str]) -> str:
    """The group a definition call counts in: the operation model, else the module a name serves, else the name."""
    key, value = target.split(" ", 1)
    if key == "operation":
        return "operations of " + value.split("/", 1)[0]
    head = value.split(".", 1)[0]
    if "." in value and head in modules:
        return head
    norm = module_words(modules)
    for seg in re.split(r"[.:/]", value):
        w = words_of(seg)
        for k in range(1, min(len(w), 3) + 1):
            if "".join(w[:k]) in norm:
                return norm["".join(w[:k])]
    return value


def module_target(target: str, modules: set[str], module_named: set[str]) -> bool:
    """A definition target that is module C#: any operation (a [PemsOperation] pair), or a value that is module-named."""
    key, value = target.split(" ", 1)
    if key == "operation":
        return value.split("/", 1)[0] not in PLATFORM_OPERATIONS   # the admin pages of the platform call their own operations
    return value in module_named or module_prefixed(value, modules)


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


# ---- comparing, and teaching the pattern for every refusal ----

WHY = {   # key: (headline, why it is bad manners)
    "operations": ("a new C# operation ([PemsOperation])",
                   "a [PemsOperation] is module C# that a definition calls by name: the behaviour lives outside the model and its flow "
                   "(guideline 10 section 0.2a rule 2)"),
    "module-named": ("a new module-named function, query, import step, row grant, handler, provider, kind or gate",
                     "a named piece that serves one module is module C# behind a name; an engine piece is named for what it does, "
                     "never for a module (guideline 10 section 0.2a rule 2)"),
    "named-classes": ("a new class that the engines find by name, in a module place",
                      "new module C# in a module place (guideline 10 section 0.2a rule 2)"),
    "loose-named": ("a new class that the engines find by name, outside the engine folders",
                    "an engine piece lives with the engines, where it is read as engine code; elsewhere it is module C# behind a name"),
    "targets": ("a definition calls new module C#",
                "definitions call engines, not module code (owner 2026-12-16): the call keeps the module in C#"),
    "files": ("a new file of module code in the module home",
              "PEMS.Web/Functions is closed to new code; it is emptied module by module (guideline 10 section 4a)"),
    "misplaced": ("module code (namespace PEMS.Web.Functions.<M>) outside PEMS.Web/Functions/<M>/",
                  "module code outside its home hides from the lock"),
    "build-items": ("a new Compile item or default-item switch in a project file",
                    "it compiles files the lock does not read"),
    "escapes": ("a \\u escape in C# code", "an escape in code can hide a name from the lock"),
    "lock-files": ("the lock itself changes", "the lock binds every pull request, so only the owner changes it"),
    "engine-names": ("an engine or component names a module (a slug, a table or an entity type)",
                     "nothing in an engine or a component is module- or model-specific (owner 2026-12-20, guideline 10 section 0.2a): the name comes "
                     "from the definition as an input, the engine reads it generically"),
    "loose-files": ("a new code file outside the generic folders that names a module",
                    "in main every code line is generic and everything specific is a definition (owner 2026-12-24, guideline 10 section 0.2b)"),
    "page-named": ("an engine or component named for an accepted page",
                   "an accepted page keeps only its definition in code; the engines and components it uses are generic and reusable (owner 2026-12-24, "
                   "guideline 10 section 0.2b)"),
    "new-file": ("a new file of module code", "module code only shrinks; a new file in a module place adds module C# (guideline 10 section 0.2a rule 2)"),
}
FIXED = {   # problems that have one answer, not a pattern of the table
    "build-items": "write the code as an ordinary .cs file in an engine or platform folder; keep project files to references and packages",
    "escapes": "write the identifier plainly",
    "engine-names": "take the name as an input of the engine (a slug, a table, a column or a type is a value of the definition) and read it generically. "
                    "A table a model uses: write `storage.adopt.table` (name, key) and `columns` in the model; it needs no EntityCatalog row, no entity class "
                    "and no DbSet (guideline 14 section 11). A list of names in an engine: a list in the module or model definition that the engine reads; "
                    "a module's own permission or menu text belongs in its module definition. Existing names only go down (the item numbers of one file and "
                    "name count), so deleting one is always fine",
    "lock-files": "ask the owner for a comment `lock-exception: SCRUM-n @<first 7 characters of the last commit>` from an admin "
                  "account or of one of OWNERS in this script (or an approving review with `lock-exception: SCRUM-n` on the last commit), then re-run the job",
    "misplaced": "use the namespace of the folder the file is in; a generic engine piece belongs to an engine folder (PEMS.Web/Definitions)",
    "loose-files": "generic code: put it in an engine folder (PEMS.Web/Definitions, PEMS.Application/Definitions, PEMS.Persistence/Definitions), in "
                   "PEMS.UI or in a platform folder (--places lists them); allowed, no approval. Specific to a module: write it in the module, model, "
                   f"flow or screen definition. The definition of an accepted page: a JSON file in {ACCEPTED_DEFS}",
    "accepted-page": f"give the component or engine a generic input and move the page's own values to its JSON definition in {ACCEPTED_DEFS}; the "
                     "hand-written page only shrinks (docs/design/ACCEPTED_HAND_WRITTEN_VIEWS.md). A security fix that must grow it: a bug-fix approval",
    "page-named": f"name the piece for what it does and give the page's look or behaviour as an input; the page's own values stand in its JSON in {ACCEPTED_DEFS}",
    "loose-named": "a generic piece (named for what it does, not for a module): move the file into an engine folder (PEMS.Web/Definitions, "
                   "PEMS.Application/Definitions or PEMS.Persistence/Definitions); allowed, no approval. A piece for one module: use the "
                   "model's pattern instead (python tools/module-guard/plan_check.py <module>)",
}
BUG_FIX = (f"a real bug fix in this module code: ask an admin for an approving review with `bug-fix: SCRUM-n` on the last commit "
           f"(up to {FIX_LINES} code lines in the pull request, no new name). An old caller of code you deleted: put the engine call in place of the "
           f"old lines so the file gets no larger, or convert the caller as well")
NOISE = {"async", "service", "services", "functions", "function", "handler", "provider", "operation", "operations", "public", "private",
         "static", "string", "int", "bool", "task", "var", "return", "await", "new", "class", "record", "sealed", "page", "cs", "pems",
         "web", "null", "this", "context", "id", "x", "s", "a", "to", "of", "by", "for", "and", "the", "dto"}


def load_patterns(root: Path | None = None, rev: str | None = None) -> dict:
    """patterns.json next to the script, else from the commit (the CI copy runs from a temp folder), else a one-row fallback."""
    here = Path(__file__).with_name("patterns.json")
    try:
        if here.is_file():
            return json.loads(here.read_text(encoding="utf-8"))
        if root is not None and rev:
            return json.loads(git(root, "show", f"{rev}:{PATTERNS_FILE}").decode("utf-8"))
    except (OSError, ValueError, subprocess.CalledProcessError):
        pass
    return {"patterns": [], "fallback": {"id": "engine-extension", "title": "the engine cannot say it yet", "use": "a generic engine input",
                                         "engine": "PEMS.Web/Definitions", "solution": "extend the closest engine generically (allowed)",
                                         "guideline": "guideline 10 section 4", "example": "docs/guidelines/10-module-development-pattern.md"}}


def stems(w: str) -> set[str]:
    """A word and its plain forms: closing -> close, approved -> approve, attachments -> attachment, entries -> entry."""
    out = {w}
    if len(w) > 3 and w.endswith("s"):
        out.add(w[:-1])
    if len(w) > 4 and w.endswith("ies"):
        out.add(w[:-3] + "y")
    for end in ("ing", "ed", "es"):
        if len(w) > len(end) + 2 and w.endswith(end):
            out |= {w[:-len(end)], w[:-len(end)] + "e"}
    return out


STRONG_HINTS = {"key:grant", "key:source", "key:parse", "key:validate", "key:commit", "key:check", "key:query"}   # the key says what it is


def pick(patterns: dict, words: list[str], hint: str | None = None, scored: bool = False):
    """The pattern whose need words meet the words of the finding best. A strong hint (STRONG_HINTS, such as key:grant, or the plan's
    own category) adds 1.5, so it beats one stray word; a weak hint (provider:..., the kind of call) adds 1. On a tie the
    row with more matching words wins, then the first row. scored: (pattern, number of matching words)."""
    weight = 1.5 if hint and (hint in STRONG_HINTS or ":" not in hint) else 1.0
    hint = patterns.get("callKinds", {}).get(hint, hint) if hint else None
    groups = [stems(w) for w in dict.fromkeys(words) if w not in NOISE]
    best, score, hits = patterns.get("fallback") or {}, (0.0, 0), 0
    for p in patterns.get("patterns", []):
        needs = set(p.get("needs", ()))
        n = sum(1 for g in groups if g & needs)
        s = (n + (weight if hint and p.get("id") == hint else 0), n)
        if s[0] > 0 and s > score:
            best, score, hits = p, s, n
    return (best, hits) if scored else best


def teach(kind: str, words: list[str], patterns: dict, hint: str | None = None, module: str | None = None) -> str:
    """The lines that follow a refusal: why it is bad manners, and the pattern-based way instead."""
    lines = [f"    why: {WHY[kind][1] if kind in WHY else 'an accepted page keeps only its definition in code (guideline 10 section 0.2b)' if kind == 'accepted-page' else 'module code grew: a module place only shrinks (guideline 10 section 0.2a rule 2)'}"]
    if kind in FIXED:
        return "\n".join(lines + [f"    do instead: {FIXED[kind]}"])
    p, hits = pick(patterns, words, hint, scored=True)
    if kind in ("size", "new-file") and hits < 2:   # the words of grown code say little: the module's own plan says more
        mod = module or "<module>"
        lines.append(f"    do instead: put the new behaviour in the module's definitions over the engines; python tools/module-guard/plan_check.py "
                     f"{mod} names the pattern for each piece of this module (guideline 10 section 0.2a rule 1; guideline 14)")
        lines.append("    the engine cannot say it yet? extend the closest engine (PEMS.Web/Definitions) with a generic, optional input: allowed, "
                     "no approval (guideline 10 section 4)")
        lines.append(f"    {BUG_FIX}")
        return "\n".join(lines)
    lines.append(f"    do instead ({p.get('id')}: {p.get('title')}): {p.get('use')}. {p.get('solution')} ({p.get('guideline')}; example: {p.get('example')})")
    lines.append(f"    the engine cannot say it yet? extend {p.get('engine')} with a generic, optional input: allowed, no approval (guideline 10 section 4)")
    lines.append(f"    plan it first: python tools/module-guard/plan_check.py <plan.md>  (or the module key{': ' + module if module else ''})")
    if kind in ("size", "new-file"):
        lines.append(f"    {BUG_FIX}")
    return "\n".join(lines)


def place_module(place: str, modules: set[str]) -> str | None:
    """The module key a module place belongs to: 'moc code in X', 'Functions/Moc', 'operations of MOC'."""
    m = re.match(r"(.+?) code in ", place)
    if m:
        return m.group(1)
    name = place.split("/", 1)[1] if place.startswith("Functions/") else place[len("operations of "):] if place.startswith("operations of ") else ""
    norm = module_words(modules)
    for part in name.split("+"):
        w = words_of(part)
        for k in range(min(len(w), 4), 0, -1):
            if "".join(w[:k]) in norm:
                return norm["".join(w[:k])]
    return None


def item_words(kind: str, item: str, texts: dict[str, str] | None) -> tuple[list[str], str | None]:
    """The words a finding is about (names, or the members of a file), and a hint pattern from the kind of call."""
    if kind in ("files", "misplaced", "named-classes", "loose-named"):
        rel = item.split(" @ ")[-1]
        text = (texts or {}).get(rel, "")
        members = re.findall(r"\b(?:public|internal|private|protected)\b[^;{=()\n]*?\s(\w+)\s*(?:<[^>()]*>)?\s*\(", text)
        return words_of(Path(rel).stem) + [w for m in members for w in words_of(m)] + (words_of(item.split(" @ ")[0]) if " @ " in item else []), None
    if kind == "targets":
        key, value = item.split(" ", 1)
        return words_of(value.split("/", 1)[-1]), (None if key == "operation" else f"key:{key}")
    pair = item.split(" @ ")[0]
    return words_of(pair.split(".", 1)[-1] if kind.startswith("operation") else pair), None


def added_words(rel: str, texts: dict[str, str] | None, base_texts: dict[str, str] | None) -> list[str]:
    """The identifiers of the lines a file gained."""
    if not texts or rel not in texts:
        return words_of(Path(rel).stem)
    old = set((base_texts or {}).get(rel, "").splitlines())
    new = [line for line in texts[rel].splitlines() if line not in old]
    return words_of(Path(rel).stem) + [w for line in new for ident in re.findall(r"[A-Za-z_]\w+", line) for w in words_of(ident)]


def code_key(text: str) -> str:
    """The code of a file as one key: its lines without edge spaces, blank lines, and the namespace and using lines (a moved file changes those)."""
    lines = [s for s in (line.strip() for line in text.splitlines()) if s and not s.startswith(("namespace ", "using "))]
    return hashlib.sha1("\n".join(lines).encode()).hexdigest() if lines else ""


def measure(rel: str, text: str) -> tuple[int, int]:
    """(code tokens, code lines) of one file, as the snapshot counts it."""
    return size(text, True) if "/wwwroot/lib/" in rel else size(lex(text, os.path.splitext(rel)[1].lower())[1])


def base_credit(base: dict, head: dict, texts: dict[str, str] | None, base_texts: dict[str, str] | None) -> tuple[dict, dict]:
    """(credit, origin). Growth is ADDED code, so each file is compared with its own content at the base (owner 2026-12-23, SCRUM-1344).
    origin: {head file: (base file, its base place or '', tokens, lines)} for a module file that the base commit counted elsewhere:
      - the same path under another module place: the file lost its last [PemsOperation] or one of its operation models, so the whole
        file is counted under 'operations of <the models left>' or under the module its name says;
      - the same path under no module place, with the same text (something else re-counted it; a file the pull request itself
        edits into a module place is new module code);
      - another path of a MODULE place that is gone at the head and has the same code (a rename or a move; namespace and using lines
        apart). A file that comes from an open place (an engine file renamed into a module place) is new module code, not a move.
    credit: {place: [tokens, lines]} = the place at the base, less the files that left it this way (their base size), plus the files
    that arrived this way with the SMALLER of their base and head size: what a file brings is its own, so an arrived file that
    shrinks leaves no room for other code in its new place. A place is red only when its head is above its credit, so code that was
    already there is never growth, and any line or token really added still is. Without the texts only the first kind is seen (the
    others count as new: stricter)."""
    B, H = base["file-sizes"], head["file-sizes"]
    origin: dict[str, tuple[str, str, int, int]] = {}
    gone: dict[str, list[str]] = {}
    if texts is not None and base_texts is not None:
        for rel in sorted(base_texts):
            if rel not in texts and os.path.splitext(rel)[1].lower() in SIZE_EXT:
                gone.setdefault(code_key(base_texts[rel]), []).append(rel)
        gone.pop("", None)
    for rel, (place, c, k) in sorted(H.items()):
        if rel in B:
            if B[rel][0] != place:
                origin[rel] = (rel, B[rel][0], B[rel][1], B[rel][2])
        elif base_texts is not None and rel in base_texts:
            if texts is not None and texts.get(rel) == base_texts[rel]:
                origin[rel] = (rel, "", c, k)
        elif texts is not None and rel in texts:
            olds = gone.get(code_key(texts[rel]), [])
            old = next((o for o in olds if o in B), None)   # only module code moves; a file from an open place is new here
            if old is not None:
                olds.remove(old)
                if B[old][0] != place:   # the same place: its total already holds the old file
                    origin[rel] = (old, B[old][0], B[old][1], B[old][2])
    credit = {place: list(s) for place, s in base["size"].items()}
    for rel, (old, old_place, c, k) in origin.items():
        to = credit.setdefault(H[rel][0], [0, 0])
        to[0] += min(c, H[rel][1])
        to[1] += min(k, H[rel][2])
        if old_place:
            credit[old_place][0] -= c
            credit[old_place][1] -= k
    return credit, origin


REPLACED = ("operations", "module-named", "named-classes", "targets")


def direction(base: dict, head: dict, credit: dict, problems: list[str], growth: dict[str, str], modules: set[str]) -> tuple[list[str], dict[str, str], list[str]]:
    """The direction decides, not the amount of old code; and nothing goes backward (owner 2026-12-24, SCRUM-1369). For each module:
      - growth of one of its places passes when the code of the module as a whole does not grow (code that moved inside the module);
      - a new operation, named piece, named class or call that REPLACES old ones passes when the module loses at least as many of that kind
        and its code goes down.
    One module never pays for another, an accepted page never grows, and a new bad pattern that replaces nothing is refused."""
    def of_place(place: str) -> str:
        return place_module(place, modules) or place

    def of_item(kind: str, item: str) -> str | None:
        if kind == "operations":
            return of_place("operations of " + item.split(".")[0])
        if kind == "targets":
            return module_of(item, modules)
        if kind == "named-classes":
            rel = item.split(" @ ")[1]
            row = head["file-sizes"].get(rel) or base["file-sizes"].get(rel)
            return of_place(row[0]) if row else None
        return module_of("function " + item, modules)

    net: dict[str, list[int]] = {}   # module: [tokens, lines] more than the base (a file that only changed its place is no change)
    for sign, sizes in ((1, head["size"]), (-1, credit)):
        for place, (t, n) in sizes.items():
            m = net.setdefault(of_place(place), [0, 0])
            m[0] += sign * t
            m[1] += sign * n
    notes, still, kept = [], {}, []
    for place, text in growth.items():
        m = of_place(place)
        if place != ACCEPTED_PLACE and max(net[m]) <= 0:
            notes.append(f"moved inside its module, passes: {text.split(chr(10), 1)[0]} ({m} as a whole: {net[m][1]} code lines)")
        else:
            still[place] = text
    for p in problems:
        first = p.split("\n", 1)[0]
        kind = next((k for k in REPLACED if first.startswith(WHY[k][0] + ": ")), None)
        m = of_item(kind, first[len(WHY[kind][0]) + 2:]) if kind else None
        if m and net.get(m, [0, 0])[1] < 0 and net[m][0] < 0:
            more = [x for x in set(head[kind]) - set(base[kind]) if of_item(kind, x) == m]
            less = [x for x in set(base[kind]) - set(head[kind]) if of_item(kind, x) == m]
            if len(less) >= len(more):
                notes.append(f"better than before, passes: {first} ({m} loses {len(less)} of this kind, gains {len(more)}, {-net[m][1]} code lines down)")
                continue
        kept.append(p)
    return kept, still, notes


def compare(base: dict, head: dict, approval: str = "", bootstrap: bool = False, patterns: dict | None = None,
            texts: dict[str, str] | None = None, base_texts: dict[str, str] | None = None) -> tuple[list[str], list[str]]:
    """(problems, notes). approval is the owner's approval read from GitHub (LOCK_APPROVAL), never the pull request text.
    Every problem is its headline line, then the lines of teach()."""
    patterns = load_patterns() if patterns is None else patterns
    modules = set(base.get("modules", [])) | set(head.get("modules", []))
    module_named = set(base["module-named"]) | set(head["module-named"])
    problems, notes, growth = [], [], {}
    refused_files: set[str] = set()
    credit, origin = base_credit(base, head, texts, base_texts)
    def moved_lines(rel: str, name: str, where, only=None) -> bool:
        """Every line of rel at the head that holds name and is new in rel stood as it is in a base file that `where` accepts (only: just
        the lines this pattern finds, a class's own declaration)."""
        if texts is None or base_texts is None:
            return False
        lines = lambda t: {x.strip() for x in t.splitlines() if name in x and (only is None or only.search(x))}
        new = lines(texts.get(rel, "")) - lines(base_texts.get(rel, ""))
        return new <= {x for other, t in base_texts.items() if name in t and where(other) for x in lines(t)}

    # a module name inside the engines is counted over all engine files: splitting or tidying an engine file moves names, it adds none
    named_total = lambda snap: Counter(x.split(" :: ", 1)[1].rsplit(" #", 1)[0] for x in snap["engine-names"])
    names_b, names_h = named_total(base), named_total(head)
    # classes the engines find by name that left their module file: as many of the same name may stand in another module file (a split)
    left = Counter(x.split(" @ ")[0] for x in set(base["named-classes"]) - set(head["named-classes"]))
    for key, (headline, _) in WHY.items():
        if key == "lock-files":
            if not bootstrap:
                changed = sorted({x.rsplit(" ", 1)[0] for x in set(head[key]) ^ set(base[key])})
                problems += [f"{headline}: {p}\n" + teach(key, [], patterns) for p in changed]
            continue
        for item in sorted(set(head[key]) - set(base[key])):
            if key == "targets" and not module_target(item, modules, module_named):
                continue   # a new engine key: good
            if key == "engine-names":
                name = item.split(" :: ", 1)[1].rsplit(" #", 1)[0]
                if names_h[name] <= names_b[name] and moved_lines(item.split(" :: ", 1)[0], name.split(" ", 1)[1], is_engine):
                    continue   # the same code lines from another engine file: the engines name it no more often than before
            if key == "named-classes" and left[item.split(" @ ")[0]] > 0 \
                    and moved_lines(item.split(" @ ")[1], item.split(" @ ")[0], lambda rel: rel in base["file-sizes"], DECL):
                left[item.split(" @ ")[0]] -= 1
                continue   # the same class in another module file (a rename or a split): not new, and its size is counted
            if key == "files":
                place = head["file-sizes"].get(item, [None])[0]
                if place and all(h <= b for h, b in zip(head["size"].get(place, [0, 0]), credit.get(place, [0, 0]))):
                    continue   # a rename or a split: the module home did not grow
            if key == "operations":
                refused_files.update(s.split(" @ ", 1)[1] for s in head.get("operation-sites", []) if s.startswith(item + " @ ") and " :: " not in s)
            else:
                refused_files.add(item.split(" @ ")[-1])
            words, hint = item_words(key, item, texts)
            mod = place_module("operations of " + item.split(".")[0], modules) if key == "operations" else None
            problems.append(f"{headline}: {item}\n" + teach(key, words, patterns, hint, module=mod))
    grow_t = grow_n = 0
    was = lambda rel: origin[rel][2:] if rel in origin else tuple(base["file-sizes"].get(rel, ["", 0, 0])[1:])   # a file's own base size
    for place, (t, n) in head["size"].items():
        bt, bn = credit.get(place, [0, 0])
        arrived = sorted(rel for rel in origin if head["file-sizes"][rel][0] == place)
        if t > bt or n > bn:
            grow_t += max(t - bt, 0)
            grow_n += max(n - bn, 0)
            grown = [rel for rel, (pl, c, k) in head["file-sizes"].items() if pl == place and (c > was(rel)[0] or k > was(rel)[1])]
            head_line = (f"{place}: {t} code tokens / {n} code lines, the base commit has {bt} / {bn}"
                         + (f" (with the base size of {len(arrived)} file(s) that are counted here now)" if arrived else "")
                         + f". Module code only goes down. Grown: {', '.join(grown[:5]) or '?'}")
            if grown and set(grown) <= refused_files:   # one finding, one teaching
                growth[place] = head_line + "\n    do instead: see the refusal above for the same file"
                continue
            words = [w for rel in grown[:5] for w in added_words(rel, texts, base_texts)]
            growth[place] = head_line + "\n" + (teach("accepted-page", [], patterns) if place == ACCEPTED_PLACE
                                                else teach("size", words, patterns, module=place_module(place, modules)))
        elif arrived and (t > base["size"].get(place, [0, 0])[0] or n > base["size"].get(place, [0, 0])[1]):
            ob = base["size"].get(place, [0, 0])
            notes.append(f"moved, not grown: {place} has {t} code tokens / {n} code lines, the base commit {ob[0]} / {ob[1]} there, and no code was "
                         f"added: " + "; ".join(f"{rel} ({origin[rel][3]} code lines at the base) was "
                                                + (f"'{origin[rel][1]}'" if origin[rel][1] else "outside the module places")
                                                + (f" as {origin[rel][0]}" if origin[rel][0] != rel else "") for rel in arrived[:5])
                         + (f"; and {len(arrived) - 5} more" if len(arrived) > 5 else ""))
    base_calls, head_calls = Counter(), Counter()
    for snap, calls in ((base, base_calls), (head, head_calls)):
        for tg, n in snap["target-sites"].items():
            if module_target(tg, modules, module_named):
                calls[module_of(tg, modules)] += n
    for group in sorted(g for g in head_calls if head_calls[g] > base_calls.get(g, 0)):
        more = sorted(tg for tg, n in head["target-sites"].items() if module_target(tg, modules, module_named) and module_of(tg, modules) == group
                      and n > base["target-sites"].get(tg, 0))
        words = [w for tg in more[:5] for w in words_of(tg.split(" ", 1)[1].split("/", 1)[-1])]
        problems.append(f"definitions call module C# of {group} {head_calls[group]} times, the base commit {base_calls.get(group, 0)} times "
                        f"(more: {', '.join(more[:5])}). Calls to module C# only go down, for each module.\n"
                        + teach("targets", words, patterns, f"key:{more[0].split(' ', 1)[0]}" if more else None))
    # the rule for main (v7): a new file no row decides is judged by its code: it passes when it names no module; a renamed one is not new
    in_base = set(base_texts) if base_texts is not None else set(base.get("unsure", []))
    renamed = {code_key(base_texts[r]) for r in base.get("unsure", []) if r not in texts} if texts is not None and base_texts is not None else set()
    names_of: dict[str, list[str]] = {}
    for item in head.get("loose-names", []):
        rel, name = item.split(" :: ", 1)
        names_of.setdefault(rel, []).append(name.rsplit(" #", 1)[0])
    for rel in sorted(set(head.get("unsure", [])) - in_base):
        if rel in refused_files or (texts is not None and code_key(texts.get(rel, "")) in renamed):
            continue
        if not rel.startswith(ACCEPTED_DEFS) and names_of.get(rel) and texts is not None and base_texts is not None and shrunk_rename(rel, texts, base_texts):
            notes.append(f"better than before, passes: {rel} is an old file under a new name with no new code")
        elif rel.startswith(ACCEPTED_DEFS) or names_of.get(rel):
            found = f" (names {', '.join(sorted(set(names_of[rel]))[:4])})" if names_of.get(rel) else ""
            problems.append(f"{WHY['loose-files'][0]}: {rel}{found}\n" + teach("loose-files", [], patterns))
        else:
            notes.append(f"new generic file outside the engine folders: {rel}. It names no module, so it passes; an engine piece belongs in an engine folder")
    for rel in sorted(set(texts or {}) - set(base_texts or {})) if base_texts is not None else []:
        if page_named(rel):
            problems.append(f"{WHY['page-named'][0]}: {rel}\n" + teach("page-named", [], patterns))
    problems, growth, better = direction(base, head, credit, problems, growth, modules)
    notes += better
    m = MARK.search(approval or "")
    if m and m.group(1).lower() == "bug-fix" and growth:
        if grow_n <= FIX_LINES and grow_t <= FIX_TOKENS:
            notes.append(f"owner approval {m.group(2)} (bug-fix): {grow_n} code lines / {grow_t} tokens more, up to {FIX_LINES} / {FIX_TOKENS} in total are allowed")
            growth = {}
        else:
            growth["the repair"] = (f"the repair adds {grow_n} code lines / {grow_t} tokens in total; a bug-fix approval allows {FIX_LINES} / {FIX_TOKENS}")
    problems += growth.values()
    if m and m.group(1).lower() == "lock-exception" and problems:
        notes += [f"owner approval {m.group(2)} (lock-exception): {len(problems)} problem(s) allowed"] + ["allowed: " + p.split("\n", 1)[0] for p in problems]
        problems = []
    return problems, notes


# ---- the owner's approval, read from GitHub ----


def may_except(login: str, is_admin, owners: frozenset[str]) -> bool:
    """Who may give an exception: a login in owners (compared without case; no question to GitHub) or a repository admin."""
    return bool(login) and (login.lower() in {o.lower() for o in owners} or bool(is_admin(login)))


def decide(reviews: list[dict], is_admin, head_sha: str, owners: frozenset[str] = OWNERS) -> str:
    """The latest review of each user decides; an APPROVED review of the head commit with the line in its body counts when its
    author is one of owners or a repository admin."""
    latest: dict[str, dict] = {}
    for r in sorted(reviews, key=lambda r: r.get("submitted_at") or ""):
        if r.get("state") in {"APPROVED", "CHANGES_REQUESTED", "DISMISSED"}:
            latest[r.get("login") or ""] = r
    found = ""
    for login, r in latest.items():
        m = MARK.search(r.get("body") or "")
        if not login or r["state"] != "APPROVED" or r.get("commit_id") != head_sha or not m:
            continue
        if not may_except(login, is_admin, owners):
            continue
        if m.group(1).lower() == "lock-exception":
            return f"lock-exception: {m.group(2).upper()}"
        found = f"bug-fix: {m.group(2).upper()}"
    return found


COMMENT_MARK = re.compile(r"\b(lock-exception|bug-fix)\s*:\s*(SCRUM-\d+)\s*@\s*([0-9a-f]{7,40})\b", re.I)


def decide_comments(comments: list[dict], is_admin, head_sha: str, owners: frozenset[str] = OWNERS) -> str:
    """A comment of an admin or of one of owners on the pull request counts like an approval when it names the head commit: `lock-exception:
    SCRUM-n @<sha, 7+ characters>`. A comment edited after it was written never counts (users with write access can edit others'
    comments); a sha of an older commit never matches, so a later push needs a new comment."""
    found = ""
    head = (head_sha or "").lower()
    for c in comments:
        login = c.get("login") or ""
        if not login or not head or (c.get("updated_at") or "") != (c.get("created_at") or ""):
            continue
        if not may_except(login, is_admin, owners):
            continue
        for m in COMMENT_MARK.finditer(c.get("body") or ""):
            if not head.startswith(m.group(3).lower()):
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

        found = decide(reviews, is_admin, pr_head)
        if found.startswith("lock-exception"):
            return found
        lines = api(f"issues/{pr}/comments", "--paginate", "--jq", '.[] | {login: (.user.login // ""), body, created_at, updated_at}')
        comments = [json.loads(line) for line in lines.splitlines() if line.strip()]
        return decide_comments(comments, is_admin, pr_head) or found
    except (subprocess.CalledProcessError, OSError, ValueError, KeyError, TypeError) as e:
        print(f"module code lock: the reviews could not be read ({type(e).__name__}), so there is no exception", file=sys.stderr)
        return ""


# ---- self-test, on temp trees ----


def self_test() -> int:
    op = '[PEMS.Application.Common.PemsOperation("Shop", "{a}")]'
    patterns = load_patterns(Path.cwd(), "HEAD")   # CI runs a copy from a temp folder: the table is read from the checkout then
    rows = bool(patterns.get("patterns"))
    base_files = {
        "PEMS.Web/Functions/Shop/Orders.cs": "namespace PEMS.Web.Functions.Shop;\npublic class Orders\n{\n    " + op.format(a="Close")
        + "\n    public int Close() => 1;\n}\n",
        "PEMS.Web/Functions/Shop/Tags.cs": "namespace PEMS.Web.Functions.Shop;\npublic sealed class TagsQuery : INamedQuery\n{\n    public string Name => \"shop.tags\";\n}\n"
        "public sealed class Vote : NamedCommand\n{\n    public override string Name => \"shop.vote\";\n}\n",
        "PEMS.Web/Functions/EngineRegistrations.Functions.cs": "namespace PEMS.Web.Functions;\npublic static class Scan\n{\n    public static int N() => 1;\n}\n",
        "PEMS.Web/Definitions/NamedCode.cs": "namespace PEMS.Web.Definitions;\npublic abstract class NamedCommand : INamedFunction { }\n",
        "PEMS.Web/Definitions/ModelViews.cs": "namespace PEMS.Web.Definitions;\npublic sealed class ListHandler : IActionHandler\n{\n    public string Key => \"list\";\n"
        "    public string Title(string m) => m == \"x\" ? \"a\" : \"b\";\n}\n",
        "PEMS.Web/Services/ShopService.cs": "namespace PEMS.Web.Services;\npublic class ShopService\n{\n    public string A() => \"Please select a valid record first\";\n"
        "    public int B() =>\n        1 +\n        2;\n}\n",
        "PEMS.Application/Interfaces/IOrderDesk.cs": "namespace PEMS.Application.Interfaces;\npublic interface IOrderDesk\n{\n    "
        + op.format(a="Ship") + "\n    int Ship(int id);\n}\n",
        "PEMS.Persistence/Servises/OrderDesk.cs": "namespace PEMS.Persistence.Services;\npublic class OrderDesk : IOrderDesk\n{\n    public int Ship(int id) => id;\n}\n",
        "PEMS.Web/wwwroot/js/shop.js": "var a = 1;\n",
        "PEMS.Web/Definitions/Slugs.cs": "namespace PEMS.Web.Definitions;\npublic static class Slugs\n{\n    public const string Old = \"shop.order\";\n}\n",
        "PEMS.Web/Services/ShopFatService.cs": "namespace PEMS.Web.Services;\npublic class ShopFatService\n{\n"
        + "".join(f"    public int F{i}(int x) => x * {i} + {i};\n" for i in range(60)) + "}\n",
        "PEMS.Web/wwwroot/lib/chart/chart.js": "var c=1;\n",
        "PEMS.Web/Views/Shop/Index.cshtml": "<div>@Model.Name</div>\n",
        **{f"{DEFS}/module/core/{k}.json": "{}" for k in ("moc", "correspondence", "tasks", "quality", "work", "ai", "help", "survey",
                                                         "workspace", "documents", "warehouse", "supply")},
        "PEMS.Application/Interfaces/IPurchaseOrderApprovalService.cs": "public interface IPurchaseOrderApprovalService\n{\n"
        "    [PemsOperation(\"PurchaseOrder\", \"Approve\")]\n    int Approve(int id);\n    [PemsOperation(\"PoAuthority\", \"Limits\")]\n    int Limits(int id);\n"
        "    int Lines(int id);\n    int Total(int id);\n}\n",
        "PEMS.Web/Definitions/RecordRows.cs": "namespace PEMS.Web.Definitions;\n/// The rows of the record engine: what an IGridDataProvider reads.\n"
        "public sealed class RecordRows\n{\n    public int Count() => 0;\n}\n",
        "PEMS.Web/Functions/Moc/Moc.cs": "namespace PEMS.Web.Functions.Moc;\npublic class MocPage\n{\n    [PemsOperation(\"MocPage\", \"List\")]\n"
        "    public int List(int a) => a;\n    [PemsOperation(\"MocPage\", \"Counts\")]\n    public int Counts(int a) => a + 1;\n}\n",
        f"{DEFS}/screen/core/core.mocs.json": json.dumps({"payload": {"s": {"provider": "operation", "parameters": {"service": "MocPage", "action": "Counts"}},
                                                                  "l": {"provider": "operation", "parameters": {"service": "MocPage", "action": "List"}}}}),
        "PEMS.Persistence/Servises/LetterComposeService.cs": "namespace PEMS.Persistence.Services;\npublic class LetterComposeService\n{\n    public int A() => 1;\n}\n",
        "PEMS.Persistence/Servises/TaskManager/TaskAccess.cs": "namespace PEMS.Persistence.Services;\npublic class TaskAccess\n{\n    public int A() => 1;\n}\n",
        "PEMS.Persistence/Seed/WorkOrderSeeder.cs": "namespace PEMS.Persistence.Seed;\npublic class WorkOrderSeeder\n{\n    public int A() => 1;\n}\n",
        "PEMS.Application/Interfaces/IDefinitionDesigner.cs": "public interface IDefinitionDesigner\n{\n    [PemsOperation(\"Designer\", \"Save\")]\n    int Save();\n}\n",
        "PEMS.Persistence/Servises/DefinitionDesigner.cs": "public class DefinitionDesigner : IDefinitionDesigner\n{\n    public int Save() => 1;\n}\n",
        "PEMS.Application/Interfaces/IWorkRequestService.cs": "public interface IWorkRequestService\n{\n    [PemsOperation(\"WorkRequest\", \"Raise\")]\n    int Raise();\n}\n",
        "PEMS.Persistence/Servises/WorkRequestService.cs": "public class WorkRequestService : IWorkRequestService\n{\n    public int Raise() => 1;\n"
        + "".join(f"    public int R{i}(int x) => x * {i};\n" for i in range(10)) + "}\n",
        "PEMS.Application/Interfaces/IMaterialStockService.cs": "public interface IMaterialStockService\n{\n    [PemsOperation(\"MaterialStock\", \"Move\")]\n    int Move();\n}\n",
        "PEMS.Persistence/Servises/MaterialStockService.cs": "public class MaterialStockService : IMaterialStockService\n{\n    public int Move() => 1;\n}\n",
        "PEMS.Web/PEMS.Web.csproj": "<Project>\n  <ItemGroup>\n    <Content Include=\"wwwroot/**\" />\n  </ItemGroup>\n</Project>\n",
        "tools/module-guard/guard.py": "print(1)\n",
        "PEMS.Web/Things/Gadget.cs": "namespace PEMS.Web.Things;\nclass Gadget\n{\n    int X() => 1;\n    int Y() => 2;\n}\n",
        "PEMS.Web/Views/Account/Login.cshtml": "<div>\n  <pems-field name=\"user\" />\n</div>\n",
        f"{DEFS}/module/core/shop.json": json.dumps({"payload": {}}),
        f"{DEFS}/model/core/shop.order.json": json.dumps({"payload": {"actions": [{"handler": "operation.invoke", "parameters": {"service": "Shop", "action": "Close"}}]}}),
        f"{DEFS}/flow/core/shop.order.json": json.dumps({"payload": {"transitions": [{"key": "a", "check": "shop.vote"}],
                                                                     "stages": [{"vote": {"participants": {"function": "shop.vote"}}}]}}),
        f"{DEFS}/screen/core/shop.form.json": json.dumps({"payload": {"load": {"query": "shop.tags", "args": {"id": "param:id"}}}}),
        f"{DEFS}/screen/core/shop.pdf.json": json.dumps({"payload": {"datasets": {"rows": {"query": "shop.tags"}}}}),
    }

    def trees(changes: dict) -> tuple[dict, dict]:
        head = {**base_files, **changes}
        return base_files, {k: v for k, v in head.items() if v is not None}

    base_snap: dict = {}

    def run(changes: dict, approval: str = "", body: str = "", bootstrap: bool = False) -> list[str]:
        old = os.environ.get("PR_BODY")
        os.environ["PR_BODY"] = body   # the pull request text changes nothing
        try:
            base, head = ({rel: text for rel, text in files.items() if relevant(rel)} for files in trees(changes))   # in memory: fast
            if not base_snap:
                base_snap.update(snapshot(base))   # the same base for every case
            return compare(base_snap, snapshot(head, module_names(base), set(base)), approval, bootstrap, patterns, head, base)[0]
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
    desk = "PEMS.Persistence/Servises/OrderDesk.cs"
    loose, login = "PEMS.Web/Things/Gadget.cs", "PEMS.Web/Views/Account/Login.cshtml"
    act = f"{DEFS}/model/core/shop.order.json"
    flow = f"{DEFS}/flow/core/shop.order.json"
    new_file = {"PEMS.Web/Functions/Shop/New.cs": "namespace PEMS.Web.Functions.Shop;\nclass N\n{\n    public int ApproveOrder() => 1;\n}\n"}
    longer = edit(svc, "=> \"Please", "=> 1 + 2 + 3 + 4 + 5 + \"Please")
    logic = "".join(f"    public int B{i}(int x) => x * {i} + {i};\n" for i in range(12))
    added = lambda n, rel=svc: {rel: "namespace PEMS.Web.Services;\npublic class S\n{\n" + "".join(f"    public int B{i}() => {i};\n" for i in range(n)) + "}\n"}
    reopen = edit(orders, '"Close"', '"Reopen"')
    has = lambda problems, text: any(text in p for p in problems)
    taught = lambda problems, pid: bool(problems) and all("do instead" in p for p in problems) and (pid is None or any(f"do instead ({pid}:" in p for p in problems))
    model_def = lambda payload: {f"{DEFS}/model/core/shop.invoice.json": json.dumps({"kind": "model", "key": "shop.invoice", "payload": payload})}
    good = [   # GOOD: never refused, no approval
        ({}, "the same tree passes, with no baseline file"),
        ({svc: base_files[svc] + "\n\n// a comment\n/* more */\n"}, "blank lines and comments are not code"),
        (append(eng, "public static class Gen\n{\n" + logic + "}\n"), "an engine file grows freely"),
        ({**append(eng, "public sealed class ProgressHandler : IActionHandler\n{\n    public string Key => \"progress-bar\";\n" + logic + "}\n"),
          **model_def({"actions": [{"handler": "progress-bar"}]})}, "a new engine handler and a definition that uses it"),
        (edit(act, '"handler": "operation.invoke", "parameters": {"service": "Shop", "action": "Close"}', '"handler": "list"'), "a definition re-pointed to an engine handler"),
        (model_def({"fields": [{"slug": "no", "numbering": "INV-{seq:4}"}], "actions": [{"handler": "record.save"}]}), "a new model definition over the engines"),
        ({"PEMS.Infrastructure/Sms/SmsSender.cs": "namespace PEMS.Infrastructure.Sms;\npublic class SmsSender\n{\n" + logic + "}\n",
          "PEMS.Web/Security/Policy.cs": "class P { int X() => 1; }\n", "PEMS.Domain/Entities/Invoice.cs": "class Invoice { int Id { get; set; } }\n"},
         "new platform folder files"),
        ({"PEMS.Web/wwwroot/lib/chart/chart.js": "var c=1;\n" + "function f(a){return a*2+1;}\n" * 50,
          "PEMS.Web/wwwroot/dist/app.min.js": "!function(){}();\n" * 20}, "vendor library and bundle growth"),
        ({"PEMS.Tests/Ops/FakeOps.cs": "class FakeOps\n{\n    [PemsOperation(\"Fake\", \"Run\")]\n    public int Run() => 1;\n}\n"}, "a new test-only operation"),
        (edit(eng, 'm == "x"', 'm == "an input"'), "an engine condition that names no module"),
        ({"PEMS.Web/Functions/Shop/Tags.cs": None, **model_def({"list": {"columns": ["no"]}})}, "deleting a Functions file (its behaviour moved into a definition)"),
        ({svc: None, **edit(orders, op.format(a="Close"), "")}, "removing code and names"),
        (edit("PEMS.Web/PEMS.Web.csproj", "</ItemGroup>", "  <ProjectReference Include=\"..\\PEMS.Charts\\PEMS.Charts.csproj\" />\n"
              "    <PackageReference Include=\"Some.Lib\" Version=\"1.0.0\" />\n  </ItemGroup>"), "a new ProjectReference and package"),
        ({"PEMS.Web/Controllers/ChartHostController.cs": "namespace PEMS.Web.Controllers;\npublic class ChartHostController\n{\n" + logic + "}\n"},
         "a new engine host controller"),
        ({"PEMS.Application/Interfaces/IDefinitionDesigner.cs": base_files["PEMS.Application/Interfaces/IDefinitionDesigner.cs"].replace(
            "int Save();", "int Save();\n    [PemsOperation(\"Designer\", \"SetPhaseGuard\")]\n    int SetPhaseGuard();")}, "v7: a new operation of a platform admin page"),
        (append(loose, "public class W2\n{\n" + logic + "}\n"), "an existing file no row decides is open"),
        ({loose: None, "PEMS.Web/Things/Gadgets/Gadget.cs": base_files[loose]}, "v7: a file no row decides is moved"),
        ({loose: None, "PEMS.Web/Definitions/Gadget.cs": base_files[loose]}, "v7: such a file moves into an engine folder"),
        ({f"{ACCEPTED_DEFS}sign-in.json": json.dumps({"kind": "screen", "key": "account.sign-in", "payload": {"sections": [{"component": "field"}]}})},
         "v7: the definition of an accepted page stands in code"),
        ({loose: None, "PEMS.Domain/Entities/QualityFinding.cs": "public class QualityFinding { public int Id { get; set; } }\n",
          "PEMS.Application/Interfaces/IQualityFindingCommandService.cs": "public interface IQualityFindingCommandService\n{\n    int X() => 1;\n}\n",
          }, "v7: an old file under a new name, smaller"),
        ({login: "<pems-page />\n"}, "v7: an accepted page shrinks"),
        ({"PEMS.UI/Components/DesignInput.cs": "public class DesignInput { int X() => 1; }\n"}, "v7: 'sign' and 'in' inside other words are no page name"),
        (append("PEMS.Web/Functions/EngineRegistrations.Functions.cs", "public static class More { public static int M() => 2; }\n"), "the engine scan of the home grows"),
        (append(eng, "public sealed class Recalc : INamedFunction { public string Name => \"core.recalc\"; }\n")
         | {f"{DEFS}/flow/core/shop.order.json": base_files[flow].replace('"check": "shop.vote"', '"check": "core.recalc"')}, "a generic engine function a flow names"),
    ]
    moc = "PEMS.Web/Functions/Moc/Moc.cs"
    mocs = f"{DEFS}/screen/core/core.mocs.json"
    named_fn = lambda cls, name: f"namespace X;\npublic sealed class {cls} : INamedFunction\n{{\n    public string Name => \"{name}\";\n    public int Run(int x) => x * 2;\n}}\n"
    good += [   # the checker's wrongly blocked cases (2026-12-17)
        ({"PEMS.Application/Interfaces/IAiEmbeddingClient.cs": "public interface IAiEmbeddingClient\n{\n    int Embed(string s);\n}\n",
          "PEMS.Persistence/Servises/WorkCalendarService.cs": "public class WorkCalendarService\n{\n" + logic + "}\n",
          "PEMS.Web/Services/HelpTextCache.cs": "public class HelpTextCache\n{\n" + logic + "}\n",
          "PEMS.Web/wwwroot/js/survey-renderer.js": "var a = 1;\nvar b = a * 2;\n",
          "PEMS.Web/wwwroot/css/workspace-shell.css": ".a { color: red; }\n",
          "PEMS.Web/Views/Shared/_WorkspaceLayout.cshtml": "<div>@RenderBody()</div>\n"}, "G15: new platform files named with ordinary-word module keys"),
        ({"PEMS.Web/Services/DocumentsPreviewCache.cs": "public class DocumentsPreviewCache\n{\n" + logic + "}\n"}, "G21: a generic documents helper"),
        (append("PEMS.Persistence/Servises/DefinitionDesigner.cs", "public class DesignerMore\n{\n" + logic + "}\n"),
         "C1: the definition studio's service (a platform operation model) grows"),
        ({moc: None, "PEMS.Web/Functions/Moc/MocPage.cs": base_files[moc]}, "C5: a pure rename inside the module home"),
        (edit(mocs, '"Counts"', '"List"'), "B10: a definition re-pointed to another operation of the same model (no more calls)"),
        ({"PEMS.Web/Helpers/GridText.cs": "public static class GridText\n{\n" + logic + "}\n"}, "a new platform helper"),
        ({**append(eng, "public sealed class HelpArticle : IDataSourceProvider { public string Key => \"help-article\"; }\n"),
          **model_def({"sources": {"a": {"provider": "help-article"}}})}, "an engine provider named with an ordinary word, used by a definition"),
    ]
    # the false reds of 2026-12-23 (SCRUM-1344): code that was not added is never growth
    imat = "PEMS.Application/Interfaces/IMaterialStockService.cs"
    mat = "PEMS.Persistence/Servises/MaterialStockService.cs"
    ipo = "PEMS.Application/Interfaces/IPurchaseOrderApprovalService.cs"
    letter = "PEMS.Persistence/Servises/LetterComposeService.cs"
    no_stock_op = edit(imat, "    [PemsOperation(\"MaterialStock\", \"Move\")]\n", "")
    no_authority = edit(ipo, "    [PemsOperation(\"PoAuthority\", \"Limits\")]\n    int Limits(int id);\n", "")
    moved_letter = {letter: None, "PEMS.Web/Services/LetterComposeService.cs": base_files[letter].replace("PEMS.Persistence.Services", "PEMS.Web.Services")}
    iwr = "PEMS.Application/Interfaces/IWorkRequestService.cs"
    wrs = "PEMS.Persistence/Servises/WorkRequestService.cs"
    rows = "PEMS.Web/Definitions/RecordRows.cs"
    tags = "PEMS.Web/Functions/Shop/Tags.cs"
    slugs = "PEMS.Web/Definitions/Slugs.cs"
    fat = "PEMS.Web/Services/ShopFatService.cs"
    fat_gone = {fat: None}
    split_a, split_b = base_files[tags].split("public sealed class Vote")
    vote = "public sealed class Vote" + split_b
    one_more = base_files[orders].replace("=> 1;", "=> Engine.Run(1, 2);\n    private int Row() => Engine.Row(3);")
    no_request_op = edit(iwr, "    [PemsOperation(\"WorkRequest\", \"Raise\")]\n", "")
    gutted = {wrs: "public class WorkRequestService : IWorkRequestService\n{\n    public int Raise() => 1;\n}\n"}
    good += [
        ({tags: None, "PEMS.Web/Functions/Shop/TagQueries.cs": base_files[tags]}, "R9: a renamed module file keeps its named classes (not new)"),
        ({eng: None, "PEMS.Web/Definitions/ModelLists.cs": base_files[eng]}, "G1: an engine file is renamed"),
        ({slugs: base_files[slugs].replace(" \"shop.order\";", " \"\";"), "PEMS.Web/Definitions/SlugParts.cs": "namespace PEMS.Web.Definitions;\npublic static class "
          "SlugParts\n{\n    public const string Old = \"shop.order\";\n}\n"}, "G1: an old module name moves to another engine file when the engine is split: no more names"),
        ({tags: split_a, orders: base_files[orders] + vote}, "G2: a named class moves to another module file with its code"),
        ({**no_request_op, **gutted}, "R0: a re-counted service that also shrinks is moved, not grown"),
        (no_stock_op, "F1 (PR 1347): an interface loses its last [PemsOperation]; it and its unchanged service are counted under the module "
                      "their name says, and nothing grew"),
        (no_authority, "F2 (the purchase branch): an interface loses the operations of one of its two models; the whole file is counted under "
                       "the model left, and nothing grew"),
        (moved_letter, "F3: a module file moved to another folder with the same code is moved, not grown"),
        (append(orders, "// the row is made by the record engine on the model\n"), "F4 (PR 1340, PR 1342): 'the record engine' in a comment is "
                                                                                 "prose, not a new class named engine"),
    ]
    cases = [(run(changes) == [], "GOOD: " + what) for changes, what in good]
    with tempfile.TemporaryDirectory() as d:   # the working tree reader: a BOM and Windows line ends are no change
        for rel, text in base_files.items():
            Path(d, rel).parent.mkdir(parents=True, exist_ok=True)
            Path(d, rel).write_bytes(b"\xef\xbb\xbf" + text.replace("\n", "\r\n").encode("utf-8"))
        disk = read_tree(Path(d), None)
        cases.append((len(disk) > 20 and compare(base_snap, snapshot(disk, module_names(base_files), set(base_files)), "", False, patterns, disk, base_files)[0] == [],
                      "GOOD: the same tree read from disk with a BOM and CRLF"))
    bad = [   # BAD: refused, and the message teaches (text it must contain, pattern id or None)
        (new_file, "new file", "flow", "a new Functions file"),
        (append(orders, "public class More\n{\n" + logic + "}\n"), "Functions/Shop: ", None, "a grown Functions file"),
        ({"PEMS.Web/Things/Widget.cs": "class W { string X() => \"shop.order\"; }\n"}, "outside the generic folders", None,
         "v7: a new file no row decides that names a module"),
        ({loose: None, "PEMS.Web/Things/Gadget2.cs": base_files[loose] + "class More\n{\n    string S() => \"shop.order\";\n" + logic + "}\n"},
         "outside the generic folders", None, "v7: a rename of such a file that adds module code"),
        ({f"{ACCEPTED_DEFS}SignIn.cs": "class SignIn { int X() => 1; }\n"}, "outside the generic folders", None,
         "v7: code in the folder of the accepted definitions"),
        ({f"{ACCEPTED_DEFS}sign-in.json": json.dumps({"payload": {"load": {"query": "shop.other"}}})}, "query shop.other", None,
         "v7: an accepted definition calls new module C#"),
        ({"PEMS.Domain/Entities/QualityFinding.cs": "public class QualityFinding { public int Id { get; set; } }\n",
          "PEMS.Application/Interfaces/IQualityFindingCommandService.cs": "public interface IQualityFindingCommandService { int X(); }\n"}, "outside the generic folders",
         None, "v7: a new interface named after a module entity"),
        (append(login, "<div class=\"extra\">@Model.Title</div>\n"), "accepted pages: ", None, "v7: an accepted page grows by hand"),
        (append(orders, "public class Extra\n{\n    " + op.format(a="Split").replace('"Shop"', '"Designer"') + "\n    public int S() => 1;\n}\n"), "Designer.Split", None,
         "v7: a platform model's name on an operation in a module file"),
        ({"PEMS.UI/Components/LoginCard.cs": "public class LoginCard { int X() => 1; }\n"}, "named for an accepted page", None,
         "v7: a component named for an accepted page"),
        ({"PEMS.UI/wwwroot/pems-sign-in.css": ".a { color: red }\n"}, "named for an accepted page", None, "v7: a component style named for an accepted page"),
        ({"PEMS.Web/Services/Hidden.cs": "namespace PEMS.Web.Functions.Shop;\nclass H { }\n"}, "outside", None, "a Functions namespace outside its folder"),
        ({"PEMS.Web/Definitions/Tags2.cs": "namespace PEMS.Web { namespace Functions.Shop { class T { } } }\n"}, "outside", None, "A4: a nested namespace in an engine folder"),
        ({"PEMS.Web/Definitions/Tags3.cs": "namespace PEMS.Web. Functions .Shop;\nclass T { }\n"}, "outside", None, "A8: a spaced namespace"),
        (reopen, "Shop.Reopen", "flow", "a new PemsOperation"),
        (append(desk, "public class Extra : IOrderDesk\n{\n    public int Ship(int id) => id * 2;\n    public int Total(int a, int b) => a + b + 1;\n}\n"),
         "operations of Shop", None, "a new module service method"),
        (edit(act, '"Close"', '"Open"'), "operation Shop/Open", None, "a re-pointed definition target"),
        (edit(flow, '"check": "shop.vote"', '"check": "shop.other"'), "check shop.other", "flow", "a new flow check target"),
        (edit(flow, '"function": "shop.vote"', '"function": "shop.other"'), "function shop.other", None, "a new vote function"),
        (edit(f"{DEFS}/screen/core/shop.pdf.json", "shop.tags", "shop.other"), "query shop.other", None, "a new pdf dataset"),
        ({f"{DEFS}/screen/core/shop.grant.json": json.dumps({"payload": {"grant": "shop.secret"}})}, "grant shop.secret", "access", "A7: a module page grant"),
        (longer, "shop code in PEMS.Web/Services", None, "long-line growth in a module place"),
        (append(eng, "public sealed class Discount : IActionHandler\n{\n    public string Key => \"shop.discount\";\n}\n"), "shop.discount", None,
         "a module-named handler in an engine"),
        (edit("PEMS.Web/Functions/Shop/Tags.cs", '"shop.vote"', '"shop.vote2"'), "shop.vote2", None, "a new named function through a base class"),
        ({"PEMS.Web/Controllers/ShopController.cs": "namespace PEMS.Web.Controllers;\npublic class ShopController\n{\n    public int List() => 1;\n}\n"},
         "shop code in PEMS.Web/Controllers", None, "a new module controller"),
        ({"PEMS.Web/wwwroot/js/views/shop-list.js": "var a = 1;\n"}, "shop code in PEMS.Web/wwwroot", None, "a new module script"),
        ({f"{DEFS}/screen/core/shop.board.json": json.dumps({"payload": {"a": {"handler": "operation.invoke", "parameters": {"service": "Shop", "action": "Close"}}}})},
         "call module C#", None, "a new definition call to an existing module operation"),
        (edit("PEMS.Web/PEMS.Web.csproj", "</ItemGroup>", "  <Compile Include=\"Shop/logic.txt\" />\n  </ItemGroup>"), "Compile item", None, "A6: a new Compile item"),
        (edit(eng, 'm == "x"', 'm == "shop.order"'), "names a module", None, "engine-names: a slug condition inside an engine (owner 2026-12-20)"),
        (append("PEMS.UI/Components/Sample.cs", "public sealed class Sample\n{\n    public string A => \"shop-orders\";\n}\n"), "names a module", None, "engine-names: a module slug in a component"),
        ({"PEMS.Web/Definitions/U.cs": "namespace PEMS.Web.\\u0046unctions.Shop;\nclass U { }\n"}, "escape", None, "a \\u escape in code"),
        ({**edit(orders, op.format(a="Close"), ""), "PEMS.Application/Shop/IMore.cs": "namespace PEMS.Application.Shop;\npublic interface IMore\n{\n    "
          + op.format(a="Close") + "\n    int Close2();\n}\n"}, "operations of Shop", None, "A17: a pair that moves to new code"),
        ({"PEMS.Web/G.cs": "global using Op = PEMS.Application.Common.PemsOperationAttribute;\n",
          **append(eng, "public class Y\n{\n    [Op(\"Shop\", \"Discount\")]\n    public int D() => 1;\n}\n")}, "Shop.Discount", None, "A5c: an aliased PemsOperation"),
        (append(eng, "static class ShopNames { public const string M = \"Shop\"; }\npublic class W\n{\n    [PemsOperation(action: \"Hidden\", model: ShopNames.M)]\n"
                     "    public int H() => 1;\n}\n"), "Shop.Hidden", None, "A16: named and const PemsOperation arguments"),
        (append(orders, 'class T { const string Open = """" x """ /* """";\n[PemsOperation("Shop", "Hidden2")] int H() => 1;\nconst string Close = "*/"; }\n'),
         "Shop.Hidden2", None, "A23b: a 4-quote raw string does not open a comment"),
        ({"PEMS.Web/wwwroot/js/shop.js": "var a = 1;\nvar r = /[/*]/;\n" + "var b = a * 2 + a * 3 + a * 4;\n" * 5 + "var q = /[*/]/;\n"},
         "shop code in PEMS.Web/wwwroot", None, "A20b: a JS regex class does not open a comment"),
        ({"PEMS.Web/Views/Shop/Index.cshtml": "<div>@Model.Name</div>\n<script>var t = `/*`; var x = 1 + 2 + 3; var u = `*/`;</script>\n"},
         "shop code in PEMS.Web/Views", None, "A22: a module view is counted raw"),
        (edit("tools/module-guard/guard.py", "1", "2"), "the lock itself", None, "a change to the lock"),
        (append("PEMS.Persistence/Servises/LetterComposeService.cs", "public class More\n{\n" + logic + "}\n"), "correspondence code in PEMS.Persistence",
         None, "B1/B16: an existing letter service grows (MODULE_WORDS)"),
        (append("PEMS.Persistence/Servises/TaskManager/TaskAccess.cs", "public class More\n{\n" + logic + "}\n"), "tasks code in PEMS.Persistence",
         None, "B17: the task manager's code grows"),
        ({"PEMS.Persistence/Servises/InspectionPlanService.cs": "public class InspectionPlanService\n{\n" + logic + "}\n"}, "quality code in PEMS.Persistence",
         None, "B2: a new inspection service"),
        (append("PEMS.Persistence/Seed/WorkOrderSeeder.cs", "public class More\n{\n" + logic + "}\n"), "work code in PEMS.Persistence", None,
         "an existing work-order seeder grows (an ordinary-word key keeps its existing files)"),
        ({**append(eng, "public sealed class MocRaise : IActionHandler\n{\n    public string Key => \"moc-raise\";\n}\n"),
          **model_def({"actions": [{"handler": "moc-raise"}]})}, "moc-raise", None, "B5: a module-named handler without a dot"),
        (append(eng, "public sealed class MocRisk2 : INamedFunction\n{\n    public string Name => \"core.moc-risk\";\n}\n"), "core.moc-risk", None,
         "B7: a module word after the platform prefix"),
        ({"PEMS.Web/Definitions/MocRisk.cs": named_fn("RiskRecalc", "risk-recalc"),
          flow: base_files[flow].replace('"check": "shop.vote"', '"check": "risk-recalc"')}, "risk-recalc", None, "B6: a module-named engine file"),
        ({"PEMS.Persistence/Servises/RiskRecalc.cs": named_fn("RiskRecalc", "risk-recalc"),
          flow: base_files[flow].replace('"check": "shop.vote"', '"check": "risk-recalc"')}, "outside the engine folders", None,
         "B9: a named function outside the engine folders"),
        ({"PEMS.Web/Services/OpenChangesQuery.cs": "public sealed class OpenChangesQuery : INamedQuery { public string Name => \"open-changes\"; }\n"},
         "outside the engine folders", None, "C9: a named query outside the engine folders"),
        (edit(mocs, '"service": "MocPage", "action": "Counts"', '"service": "Shop", "action": "Close"'), "of operations of Shop", None,
         "B11: a definition re-pointed to another module's operation"),
        ({"PEMS.Persistence/Servises/WorkRequestService.cs": base_files["PEMS.Persistence/Servises/WorkRequestService.cs"].replace(
            "".join(f"    public int R{i}(int x) => x * {i};\n" for i in range(10)), ""),
          **append("PEMS.Persistence/Servises/MaterialStockService.cs", "public class More\n{\n" + logic + "}\n")}, "operations of MaterialStock",
         None, "C3: module code cannot move from one module's service to another's"),
        ({"PEMS.Web/Controllers/QualityController.cs": "public class QualityController\n{\n" + logic + "}\n"}, "quality code in PEMS.Web", None,
         "a new controller named for an ordinary-word module key and a kind word"),
        ({"PEMS.Web/Helpers/MocUi.cs": "public static class MocUi\n{\n" + logic + "}\n"}, "moc code in PEMS.Web/Helpers", None, "B15: a module helper"),
        ({"PEMS.Application/DTOs/MocRiskDto.cs": "public class MocRiskDto\n{\n" + logic + "}\n"}, "moc code in PEMS.Application", None,
         "B21: module logic in a DTO"),
        (edit(moc, "a + 1", "a + 1 + (a > 0 ? 1 : 0)"), "bug-fix: SCRUM-n", None, "C4: a one-line fix names the bug-fix approval path"),
        # real growth stays red next to each false red of SCRUM-1344 (the same change, with code really added)
        ({**no_stock_op, **append(mat, "public class More\n{\n" + logic + "}\n")}, "warehouse code in PEMS.Persistence/Servises", None,
         "F1: the re-counted service really grows"),
        ({**no_stock_op, imat: no_stock_op[imat].replace("int Move();", "int Move();\n    int Count(int a);\n    int Sum(int a, int b);")},
         "warehouse code in PEMS.Application/Interfaces", None, "F1: the re-counted interface gains members"),
        (edit(ipo, "    [PemsOperation(\"PoAuthority\", \"Limits\")]\n    int Limits(int id);\n",
              "    int Limits(int id);\n    int Budget(int id, int year);\n    int Ceiling(int id, int grade);\n"), "operations of PurchaseOrder", None,
         "F2: the re-counted interface really grows"),
        ({letter: None, "PEMS.Web/Services/LetterComposeService.cs": base_files[letter] + "public class More\n{\n" + logic + "}\n"},
         "correspondence code in PEMS.Web/Services", None, "F3: a moved file with added code grows"),
        ({"PEMS.Web/Services/LetterDraftService.cs": "public class LetterDraftService\n{\n" + logic + "}\n"}, "correspondence code in PEMS.Web/Services",
         None, "F3: a new module file is growth"),
        (append(orders, "/*\npublic sealed class Hidden : INamedQuery { }\n*/\n"), "Hidden @", None,
         "F4: a declaration the scanner does not see as code still counts (the raw text is read)"),
        (append(orders, "public static class T\n{\n    public const string S = \"*/ class Hidden2 : INamedQuery { }\";\n}\n"), "Hidden2 @", None,
         "F4: a declaration right after a block comment end is read from the raw text"),
        ({desk: base_files[desk].replace("public class OrderDesk", "public\u00a0class OrderDesk").replace("}\n", logic + "}\n")}, "operations of Shop", None,
         "R7: a declaration with another white space after its modifier is still read (the service of an operation grows)"),
        ({desk: base_files[desk].replace("public class OrderDesk", "public class\tOrderDesk").replace("}\n", logic + "}\n")}, "operations of Shop", None,
         "R7: a tab after the keyword class"),
        ({"PEMS.Persistence/Servises/DeskExtra.cs": "public sealed record class DeskExtra : IOrderDesk\n{\n" + logic + "}\n"}, "operations of Shop", None,
         "R7: a new 'record class' that implements an operation interface"),
        ({"PEMS.Persistence/Servises/node_modules/LetterDraftService.cs": "public class LetterDraftService\n{\n    " + op.format(a="Reopen")
          + "\n    public int Reopen() => 1;\n" + logic + "}\n"}, "Shop.Reopen", None, "R8: C# in a folder named node_modules is read"),
        ({tags: None, "PEMS.Web/Functions/Shop/TagQueries.cs": base_files[tags] + "public sealed class More : INamedQuery\n{\n    public string Name => \"shop.more\";\n}\n"},
         "More @", None, "R9: a renamed file with one more named class"),
        # good work passes (v6), and the same change with something bad in it stays red
        ({slugs: base_files[slugs], "PEMS.Web/Definitions/SlugParts.cs": "namespace PEMS.Web.Definitions;\npublic static class SlugParts\n{\n    public const string "
          "New = \"shop.order\";\n}\n"}, "names a module", None, "G1: one more use of an old module name in another engine file"),
        ({tags: split_a, orders: base_files[orders] + vote + "public sealed class Vote2 : NamedCommand\n{\n    public override string Name => \"shop.vote2\";\n}\n"},
         "Vote2 @", None, "G2: a split file with one more named class"),
        ({tags: split_a, orders: base_files[orders] + vote, svc: base_files[svc] + vote}, "Vote @", None, "G2: a moved class that stands twice"),
        ({orders: one_more}, "Functions/Shop", None, "G3: an old caller grows and nothing is deleted"),
        ({**fat_gone, letter: base_files[letter] + "public class More\n{\n" + logic + "}\n"}, "correspondence code in PEMS.Persistence", None,
         "v7: one module that gets smaller does not pay for another"),
        ({**fat_gone, login: base_files[login] + "<p>@Model.Title</p>\n"}, "accepted pages: ", None, "v7: deleted module code does not pay for an accepted page"),
        ({**fat_gone, **new_file}, "a new file of module code", None, "v7: a new module file is refused, whatever else is deleted"),
        ({**fat_gone, **append(eng, "public static class Pick\n{\n    public static bool M(string m) => m == \"shop.order\";\n}\n")}, "names a module", None,
         "v7: deleted module code does not pay for a module name in an engine"),
        ({**fat_gone, **reopen, **{desk: base_files[desk]}, "PEMS.Web/Functions/Shop/Tags.cs": base_files["PEMS.Web/Functions/Shop/Tags.cs"].replace(
            "shop.vote", "shop.vote9") + "public sealed class V2 : NamedCommand\n{\n    public override string Name => \"shop.more9\";\n}\n"}, "shop.more9", None,
         "v7: more new names than old ones gone"),
        ({**fat_gone, **append(orders, "public class Extra\n{\n    " + op.format(a="Split") + "\n    public int S() => 1;\n}\n")}, "Shop.Split", None,
         "G3: a deletion does not pay for a new operation that replaces nothing"),
        ({slugs: base_files[slugs].replace(" \"shop.order\";", " \"\";"), **edit(eng, 'm == "x"', 'm == "shop.order"')}, "names a module", None,
         "G1: a removed name does not pay for a slug condition in another engine file"),
        ({tags: split_a, orders: base_files[orders] + vote.replace("NamedCommand", "IActionHandler")}, "Vote @", None, "G2: a class of the same name that is another kind of piece"),
        # the review of SCRUM-1344: what a moved file brings is its own, and only module code moves
        ({**no_request_op, **gutted, "PEMS.Persistence/Servises/WorkService.cs": "public class WorkService\n{\n"
          + "".join(f"    public int B{i}(int x) => x * {i};\n" for i in range(6)) + "}\n"}, "work code in PEMS.Persistence/Servises", None,
         "R1: a re-counted file that shrinks leaves no room for new code in its new place"),
        ({letter: None, "PEMS.Web/Services/LetterComposeService.cs": base_files[letter].replace(
            "    public int A() => 1;\n", "    public int A() => 1;\n    using var a = Hidden.Do(1, 2, 3); Hidden.More(a, 4, 5);\n")},
         "correspondence code in PEMS.Web/Services", None, "R2: growth hidden as a rename (the added lines start with 'using')"),
        ({rows: None, "PEMS.Web/Services/ShopRows.cs": base_files[rows].replace("PEMS.Web.Definitions", "PEMS.Web.Services")},
         "shop code in PEMS.Web/Services", None, "R3: an engine file renamed into a module place is new module code"),
        ({**edit(eng, "    public string Title(string m) => m == \"x\" ? \"a\" : \"b\";\n", ""),
          svc: base_files[svc].replace("    public int B() =>", "    public string Title(string m) => m == \"x\" ? \"a\" : \"b\";\n    public int B() =>")},
         "shop code in PEMS.Web/Services", None, "R4: code moved from an engine file into a module file is growth"),
        ({**moved_letter, "PEMS.Application/DTOs/LetterDto.cs": "public class LetterDto\n{\n" + logic + "}\n"}, "correspondence code in PEMS.Application",
         None, "R5: a move to one place does not cover new code in another"),
        ({letter: None, "PEMS.Web/Services/LetterDraftService.cs": base_files[letter].replace("LetterComposeService", "LetterDraftService").replace(
            "=> 1;", "=> 1;\n" + logic)}, "correspondence code in PEMS.Web/Services", None, "R5: deleted in one place and added bigger in another"),
        (edit(rows, "    public int Count() => 0;", "    [PemsOperation(\"MaterialStock\", \"Move\")]\n    public int Count() => 0;"),
         "operations of MaterialStock", None, "R6: an engine file the pull request itself tags with an operation is new module code"),
    ]
    for changes, text, pid, what in bad:
        problems = run(changes)
        cases.append((has(problems, text), "BAD refused: " + what))
        cases.append((all("do instead" in p for p in problems) and (pid is None or not rows or taught(problems, pid)), f"BAD teaches{' ' + pid if pid else ''}: " + what))
    cases += [
        (run(longer, body="owner-exception: SCRUM-1\nlock-exception: SCRUM-1\nbug-fix: SCRUM-1") != [], "the pull request text is ignored"),
        (run({**fat_gone, orders: one_more}) == [], "GOOD: v7: code moves inside a module that gets smaller"),
        (run({**fat_gone, **reopen}) == [], "GOOD: v7: an operation that replaces an old one while its module gets smaller"),
        (run({**new_file, **reopen}, approval="lock-exception: SCRUM-1") == [], "the owner's lock-exception approval passes"),
        (run(added(40), approval="bug-fix: SCRUM-1") == [], "a bug-fix approval allows 40 lines"),
        (run(added(60), approval="bug-fix: SCRUM-1") != [], "a bug-fix approval refuses 60 lines"),
        (run({**added(30), **added(30, "PEMS.Web/Controllers/ShopController.cs")}, approval="bug-fix: SCRUM-1") != [], "the bug-fix 50 lines are for the whole pull request"),
        (run(reopen, approval="bug-fix: SCRUM-1") != [], "a bug-fix approval allows no new name"),
        (run(edit("tools/module-guard/guard.py", "1", "2"), approval="lock-exception: SCRUM-1") == [], "a lock-exception approval may change the lock"),
        (run(edit("tools/module-guard/guard.py", "1", "2"), bootstrap=True) == [], "the bootstrap run of the pull request that adds this version"),
        (not rows or (pick(patterns, ["approve"])["id"] == "flow" and pick(patterns, ["zzz"])["id"] == "engine-extension"), "patterns: approve -> flow, unknown -> engine extension"),
        (not rows or pick(patterns, words_of("moc.read"), "key:grant")["id"] == "access", "C8: the call kind wins a tie (grant -> access)"),
        (not rows or pick(patterns, words_of("block closing an NCR"))["id"] == "flow", "stems: closing -> close"),
        (len(run(append(orders, "public class P2\n{\n    " + op.format(a="Extra") + "\n    public int Extra(int a, int b) => a * b + 2;\n}\n"))) == 2
         and sum("do instead (" in p or "do instead:" in p for p in run(append(orders, "public class P2\n{\n    " + op.format(a="Extra")
                                                                             + "\n    public int Extra(int a, int b) => a * b + 2;\n}\n"))) == 2
         and any("see the refusal above" in p for p in run(append(orders, "public class P2\n{\n    " + op.format(a="Extra")
                                                                  + "\n    public int Extra(int a, int b) => a * b + 2;\n}\n"))),
         "a new operation: one refusal that teaches, its growth points to it"),
        (len(run({moc: None, "PEMS.Web/Functions/Moc/MocPage.cs": base_files[moc].replace("a + 1", "a + 2")})) == 0, "C5: a rename with a small edit"),
        (named_module("PEMS.Persistence/Seed/MOCWorkflowSeeder.cs", {"moc"}) == "moc" and named_module("PEMS.Web/Services/X.cs", {"services"}) is None
         and named_module("PEMS.Application/Interfaces/IMOCService.cs", {"moc"}) == "moc" and named_module("PEMS.Web/Helpers/WorkflowX.cs", {"work"}) is None,
         "module-named places: words, containers, interface prefix"),
    ]
    admin = {"owner"}.__contains__

    def rv(login, state, body, sha="h", t="1"):
        return {"login": login, "state": state, "body": body, "commit_id": sha, "submitted_at": t}

    def cm(login, body, edited=False):
        return {"login": login, "body": body, "created_at": "1", "updated_at": "2" if edited else "1"}

    sha = "f2d75e3cd389dd38a5759510213960684f5857ec"
    cases += [
        (decide_comments([cm("owner", "lock-exception: SCRUM-7 @f2d75e3")], admin, sha) == "lock-exception: SCRUM-7", "an admin's comment naming the head commit counts"),
        (decide_comments([cm("dev", "lock-exception: SCRUM-7 @f2d75e3")], admin, sha) == "", "a comment of a user who is not admin does not count"),
        (decide_comments([cm("owner", "lock-exception: SCRUM-7 @abcdef1")], admin, sha) == "", "a comment naming an older commit does not count"),
        (decide_comments([cm("owner", "lock-exception: SCRUM-7")], admin, sha) == "", "a comment without the commit does not count"),
        (decide_comments([cm("owner", "lock-exception: SCRUM-7 @f2d75e3", edited=True)], admin, sha) == "", "an edited comment does not count"),
        (decide_comments([cm("owner", "lock-exception: SCRUM-7 @f2d75")], admin, sha) == "", "a sha shorter than 7 characters does not count"),
        (decide_comments([cm("owner", "bug-fix: SCRUM-8 @F2D75E3CD")], admin, sha) == "bug-fix: SCRUM-8", "a bug-fix comment counts, any case"),
        (decide_comments([cm("owner", "lock-exception: SCRUM-7 @f2d75e3")], admin, "") == "", "no head commit, no exception"),
        (decide([rv("owner", "APPROVED", "lock-exception: SCRUM-7")], admin, "h") == "lock-exception: SCRUM-7", "an admin's approval with lock-exception counts"),
        (decide([rv("dev", "APPROVED", "lock-exception: SCRUM-7")], admin, "h") == "", "the approval of a user who is not admin does not count"),
        (decide([rv("owner", "APPROVED", "lock-exception: SCRUM-7", sha="old")], admin, "h") == "", "an approval of an older commit does not count"),
        (decide([rv("owner", "APPROVED", "lock-exception: SCRUM-7"), rv("owner", "CHANGES_REQUESTED", "", t="2")], admin, "h") == "", "a later change request wins"),
        (decide([rv("owner", "APPROVED", "bug-fix: SCRUM-8"), rv("owner", "COMMENTED", "x", t="2")], admin, "h") == "bug-fix: SCRUM-8", "a later comment changes nothing"),
        (decide([rv("owner", "COMMENTED", "lock-exception: SCRUM-7")], admin, "h") == "", "a comment is not an approval"),
        (decide([rv("owner", "APPROVED", "looks good")], admin, "h") == "", "an approval without the line is no exception"),
        (decide([rv("admin2", "APPROVED", "lock-exception: SCRUM-7")], lambda u: True, "h", frozenset({"owner"})) == "lock-exception: SCRUM-7",
         "Y6 (v5): with OWNERS filled a repository admin still counts"),
        (decide([rv("dev", "APPROVED", "lock-exception: SCRUM-7")], lambda u: False, "h", frozenset({"owner"})) == "", "Y6: a user who is neither owner nor admin does not count"),
        (decide([rv("owner", "APPROVED", "lock-exception: SCRUM-7")], lambda u: False, "h", frozenset({"owner"})) == "lock-exception: SCRUM-7", "Y6: an owner in OWNERS counts"),
    ]
    nobody = lambda u: False   # hamidm313 has write access, not admin (2026-12-23): only OWNERS makes the comment count
    hamid = "lock-exception: SCRUM-1344 @f2d75e3"
    lock_edit = edit("tools/module-guard/guard.py", "1", "2")
    cases += [   # SCRUM-1344: the owner's login is in OWNERS (the default of decide and decide_comments, the path approval_from_github takes)
        ("hamidm313" in OWNERS, "OWNERS holds hamidm313"),
        (decide_comments([cm("hamidm313", hamid)], nobody, sha) == "lock-exception: SCRUM-1344", "an owner's comment naming the head commit counts like an admin's"),
        (decide_comments([cm("HamidM313", hamid)], nobody, sha) == "lock-exception: SCRUM-1344", "the owner's login is compared without case"),
        (decide_comments([cm("hamidm313", "lock-exception: SCRUM-1344 @abcdef1")], nobody, sha) == "", "an owner's comment naming another commit does not count"),
        (decide_comments([cm("hamidm313", "lock-exception: SCRUM-1344")], nobody, sha) == "", "an owner's comment without the commit does not count"),
        (decide_comments([cm("hamidm313", hamid, edited=True)], nobody, sha) == "", "an owner's edited comment does not count"),
        (decide_comments([cm("hamidm3130", hamid), cm("xhamidm313", hamid), cm("", hamid)], nobody, sha) == "", "a login that only looks like the owner's does not count"),
        (decide_comments([cm("owner", hamid)], admin, sha) == "lock-exception: SCRUM-1344", "with OWNERS filled an admin's comment still counts"),
        (decide([rv("hamidm313", "APPROVED", "lock-exception: SCRUM-1344")], nobody, "h") == "lock-exception: SCRUM-1344", "an owner's approving review counts"),
        (decide([rv("hamidm313", "APPROVED", "lock-exception: SCRUM-1344", sha="old")], nobody, "h") == "", "an owner's approval of an older commit does not count"),
        (has(run(lock_edit), "the lock itself"), "a lock file edit without an exception is refused"),
        (has(run(lock_edit, approval=decide_comments([cm("dev", hamid)], nobody, sha)), "the lock itself"), "a lock file edit with a comment of another user is refused"),
        (run(lock_edit, approval=decide_comments([cm("hamidm313", hamid)], nobody, sha)) == [], "a lock file edit with the owner's comment on the head commit passes"),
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


def places_report(head: dict) -> None:
    """--places: the two tables, the size of every module place, and the product code files no row decides (open, unsure)."""
    print("MODULE_PLACES (refused to grow):")
    for key, why in MODULE_PLACES:
        print(f"  {key}: {why}")
    print("OPEN_PLACES (grow freely):")
    for prefix, why in OPEN_PLACES:
        print(f"  {prefix}  ({why})")
    print("module places now (code tokens / lines):")
    for place, (t, n) in head["size"].items():
        print(f"  {place}: {t} / {n}")
    folders = Counter("/".join(rel.split("/")[:2]) for rel in head["unsure"])
    print(f"unsure, treated as open ({len(head['unsure'])} files):")
    for folder, n in sorted(folders.items()):
        print(f"  {folder}: {n}")


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--base", help="the base commit (sha or ref) to compare with")
    ap.add_argument("--head", help="the head commit; the working tree when not given")
    ap.add_argument("--repo", help="the repository folder; the current one when not given")
    ap.add_argument("--report", action="store_true", help="print only, never fail")
    ap.add_argument("--explain", action="store_true", help="local, before push: the teaching messages of the working tree against "
                                                            "--base (origin/main by default) and the changed files no row decides; never fails")
    ap.add_argument("--ci", action="store_true", help="read the approval of the event's pull request from GitHub (GITHUB_EVENT_NAME)")
    ap.add_argument("--bootstrap", action="store_true", help="the one pull request that adds this version: the lock's own files may change")
    ap.add_argument("--snapshot", action="store_true")
    ap.add_argument("--places", action="store_true", help="print MODULE_PLACES, OPEN_PLACES, the module places and the unsure folders")
    ap.add_argument("--self-test", action="store_true")
    ap.add_argument("--lock-version", action="store_true")
    a = ap.parse_args()
    if a.lock_version:
        print(LOCK_VERSION)
        return 0
    if a.self_test:
        return self_test()
    if a.explain:
        a.report = True
        a.base = a.base or "origin/main"
    root = Path(a.repo or git(Path.cwd(), "rev-parse", "--show-toplevel").decode().strip())
    head_files = read_tree(root, a.head)
    problems, notes = [], []
    if a.snapshot or a.places:
        head = snapshot(head_files)
        if a.places:
            places_report(head)
        else:
            print(json.dumps(head, indent=1))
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
        base = snapshot(base_files)
        head = snapshot(head_files, module_names(base_files), set(base_files))
        problems, notes2 = compare(base, head, approval, a.bootstrap, load_patterns(root, a.base), head_files, base_files)
        notes += notes2
        if a.explain:
            changed = sorted(rel for rel in set(head["unsure"]) if rel in base_files and head_files.get(rel) != base_files.get(rel))
            notes += [f"open (no row decides it, so it may grow): {rel}" for rel in changed]
    for n in notes:
        print("MODULE-CODE note:", n)
    for p in problems:
        print("MODULE-CODE:", p)
    accepted = head["size"].pop(ACCEPTED_PLACE, [0, 0])
    t, n = sum(s[0] for s in head["size"].values()), sum(s[1] for s in head["size"].values())
    print(f"module code: {n} code lines ({t} tokens) in {len(head['size'])} module places; {len(head['operations'])} operations, "
          f"{len(head['module-named'])} module-named names, {len(head['targets'])} C# targets in definitions; {accepted[1]} hand-written lines in accepted pages, "
          f"{len(head['engine-names'])} module names in engines, {len(head['unsure'])} files no row decides; {len(problems)} problem(s)"
          + (" (report only)" if a.report else ""))
    if problems and not a.ci:
        print("Before coding a module task: python tools/module-guard/plan_check.py <plan>. Engines and components may grow; module C# may not.")
    return 0 if a.report or not problems else 1


if __name__ == "__main__":
    sys.exit(main())
