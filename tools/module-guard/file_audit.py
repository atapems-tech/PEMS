"""File audit (SCRUM-1371, owner 2026-12-24, guideline 10 section 0.2c): the problems of every product file, stored, so no file is audited twice.

The rule it serves: no non-generic, non-reusable line except in definitions; definitions come from the database, except those of the accepted pages.

  before an edit   file_audit.py PATH|FOLDER ...            the stored result (instant); a changed file says which diff to read
  after the edit   file_audit.py --changed                  every edited file, before and after: better, same, worse
  a file read ok   file_audit.py --ok PATH ... --key SCRUM-n       refused while the script finds a problem in it
  a problem found  file_audit.py --problem PATH "what" --key SCRUM-n
  the whole list   file_audit.py --update                   also the answer to a merge conflict in docs/audits/files
  numbers          file_audit.py --summary
  CI               file_audit.py --check --base SHA --head SHA

States: ok    = read by an agent or a person and found generic; it is not audited again until it changes, then only its change is read
        clean = the script finds nothing, nobody has read it yet: read it once at its first edit, then mark it ok or write the problem
        fix   = it has a problem: the numbers of the script, or a note of the person who read it
--check is red only when an ok file gets a problem of the script or a file with one is marked ok; an edited file that did not get better is a note.
A definition (JSON) without a call to module C# is ok and not listed.
"""
from __future__ import annotations

import argparse
import hashlib
import subprocess
import sys
from collections import Counter
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import module_code as mc  # noqa: E402

STORE = "docs/audits/files"
WORDS = {"module-code": "module C# lines to replace by definitions", "hand-written": "hand-written lines of an accepted page",
         "module-names": "module names in generic code", "module-calls": "calls to module C#"}
HEAD = "# path | state | content | problems of the script | note. Written by tools/module-guard/file_audit.py; in a merge conflict run it with --update."


def git(root: Path, *args: str) -> str:
    return subprocess.run(["git", "-C", str(root), *args], capture_output=True, check=True).stdout.decode("utf-8", "replace")


def content(text: str) -> str:
    return hashlib.sha1(text.replace("\r\n", "\n").encode("utf-8")).hexdigest()[:10]


def listed(rel: str) -> bool:
    ext = "." + rel.rsplit(".", 1)[-1].lower()
    return mc.is_product(rel) and "/wwwroot/lib/" not in rel and ".min." not in rel and (ext in mc.SIZE_EXT or ext == ".json")


def module_call(target: str, modules: set[str]) -> bool:
    """A definition calls module C#: a [PemsOperation] of a module, or a piece whose name starts with a module key ('query shop.list'). An engine's
    own name ('handler record.create', 'kind grid') and an operation of a platform admin page are the pattern, not a problem."""
    key, value = target.split(" ", 1)
    if key == "operation":
        return value.split("/", 1)[0] not in mc.PLATFORM_OPERATIONS
    return key != "kind" and "." in value and value.split(".", 1)[0] in modules


def problems_of(files: dict[str, str], modules: set[str] | None = None, known: set[str] | None = None) -> dict[str, dict[str, int]]:
    """{path: {problem: count}} of the files that have one."""
    snap = mc.snapshot(files, modules, known)
    keys = mc.module_names(files) if modules is None else modules
    out: dict[str, Counter] = {}
    for rel, (place, _, lines) in snap["file-sizes"].items():
        if lines:
            out.setdefault(rel, Counter())["hand-written" if place == mc.ACCEPTED_PLACE else "module-code"] += lines
    for item in [*snap["engine-names"], *snap["loose-names"]]:
        out.setdefault(item.split(" :: ")[0], Counter())["module-names"] += 1
    for rel, text in files.items():
        if rel.endswith(".json") and listed(rel):
            sites: Counter = Counter()
            try:
                mc.targets_in(mc.json.loads(text), set(), sites)
            except ValueError:
                continue   # guard.py refuses a broken definition
            calls = sum(n for t, n in sites.items() if module_call(t, keys))
            if calls:
                out.setdefault(rel, Counter())["module-calls"] += calls
    return {rel: dict(sorted(c.items())) for rel, c in out.items() if listed(rel)}


def show(p: dict[str, int]) -> str:
    return ", ".join(f"{k} {n}" for k, n in p.items())


def parse(text: str) -> dict[str, list[dict]]:
    """Every row by path. Conflict markers and headers are skipped, so a list with a merge conflict can be read and written again."""
    rows: dict[str, list[dict]] = {}
    for line in text.splitlines():
        cells = [c.strip() for c in line.split("|")]
        if len(cells) == 5 and not line.startswith(("#", "<<<<<<<", "=======", ">>>>>>>")) and cells[1] in {"ok", "clean", "fix"}:
            rows.setdefault(cells[0], []).append(dict(zip(("path", "state", "content", "problems", "note"), cells)))
    return rows


def pick(rows: list[dict], now: str | None) -> dict:
    """One row of several (a merge): the one read at the content of today, else an ok one, else a note, else the first."""
    return sorted(rows, key=lambda r: (r["content"] != now, r["state"] != "ok", not r["note"]))[0]


def read_store(root: Path, rev: str | None) -> dict[str, list[dict]]:
    if rev is None:
        texts = [p.read_text(encoding="utf-8") for p in sorted((root / STORE).glob("*.txt"))]
    else:
        names = [n for n in git(root, "ls-tree", "-r", "--name-only", rev, "--", STORE).splitlines() if n.endswith(".txt")]
        texts = [git(root, "show", f"{rev}:{n}") for n in names]
    rows: dict[str, list[dict]] = {}
    for t in texts:
        for rel, r in parse(t).items():
            rows.setdefault(rel, []).extend(r)
    return rows


def shard(rel: str) -> str:
    parts = rel.split("/")
    return ".".join(parts[:2] if len(parts) > 2 else parts[:1]) + ".txt"


def build(files: dict[str, str], found: dict[str, dict[str, int]], store: dict[str, list[dict]]) -> dict[str, dict]:
    """The new list: the script's numbers of today, with the marks and notes people made."""
    out = {}
    for rel in sorted(files):
        if not listed(rel) or (rel.endswith(".json") and rel not in found and not any(r["note"] for r in store.get(rel, []))):
            continue
        now, p = content(files[rel]), show(found.get(rel, {}))
        old = pick(store[rel], now) if rel in store else {"state": "clean", "content": now, "note": ""}
        # an ok file keeps the content it was read at: a later change is read as a diff from there
        state = "fix" if p or (old["state"] == "fix" and old["note"]) else "ok" if old["state"] == "ok" else "clean"
        out[rel] = {"path": rel, "state": state, "content": old["content"] if state == "ok" else now, "problems": p,
                    "note": old["note"] if state == old["state"] or state == "fix" and old["state"] == "fix" else ""}
    return out


def write_store(root: Path, rows: dict[str, dict]) -> None:
    folder = root / STORE
    folder.mkdir(parents=True, exist_ok=True)
    shards: dict[str, list[str]] = {}
    for rel in sorted(rows):
        r = rows[rel]
        shards.setdefault(shard(rel), []).append(" | ".join((rel, r["state"], r["content"], r["problems"], r["note"])))
    for p in folder.glob("*.txt"):
        if p.name not in shards:
            p.unlink()
    for name, lines in shards.items():
        (folder / name).write_text("\n".join([HEAD, *lines]) + "\n", encoding="utf-8", newline="\n")


def check(base: dict[str, str], head: dict[str, str], base_found: dict, head_found: dict, base_store: dict, head_store: dict) -> tuple[list[str], list[str]]:
    """(red lines, notes)"""
    red, notes = [], []
    for rel, rows in sorted(head_store.items()):
        if rel in head_found and any(r["state"] == "ok" for r in rows):
            red.append(f"{rel} is marked ok and has a problem: {show(head_found[rel])}. Fix the file, or run file_audit.py --update.")
    for rel, rows in sorted(base_store.items()):
        if any(r["state"] == "ok" for r in rows) and rel not in base_found and rel in head_found and not any(rel in x for x in red):
            red.append(f"{rel} was ok and goes backward: {show(head_found[rel])}. What is specific belongs in a definition (guideline 10 section 0.2b).")
    for rel in sorted(head):
        if not listed(rel) or base.get(rel) == head[rel]:
            continue
        state = verdict(base_found.get(rel, {}), head_found.get(rel, {}))
        rows = head_store.get(rel, [])
        if state in {"same", "worse"}:
            notes.append(f"{rel} was edited and is not better ({show(head_found[rel])}). Improve it in this job, or say in the pull request why not (guideline 10 section 0.2c).")
        elif rel not in head_found and not rel.endswith(".json") and not any(r["state"] == "ok" and r["content"] == content(head[rel]) for r in rows):
            notes.append(f"{rel} was edited: read {'the change' if any(r['state'] == 'ok' for r in rows) else 'it once'}, then file_audit.py --ok {rel}")
    return red, notes


def verdict(before: dict[str, int], after: dict[str, int]) -> str:
    if not before and not after:
        return "ok"
    if any(after.get(k, 0) > before.get(k, 0) for k in WORDS):
        return "worse"
    return "better" if any(after.get(k, 0) < before.get(k, 0) for k in WORDS) else "same"


def read_at(root: Path, rel: str, wanted: str) -> str | None:
    """The commit where the file had the content it was marked ok at (looked for in its last 40 changes)."""
    for sha in git(root, "log", "-40", "--format=%h", "--", rel).split():
        try:
            if content(git(root, "show", f"{sha}:{rel}")) == wanted:
                return sha
        except subprocess.CalledProcessError:
            continue
    return None


def self_test() -> int:
    slug, defs = '"shop.order"', mc.DEFS
    base = {f"{defs}/module/core/shop.json": "{}", "PEMS.Web/Definitions/Eng.cs": "class Eng { int X() => 1; }\n",
            "PEMS.Web/Definitions/Old.cs": f"class Old {{ string X() => {slug}; }}\n",
            "PEMS.Web/Functions/Shop/A.cs": "namespace PEMS.Web.Functions.Shop;\nclass A\n{\n    int X() => 1;\n    int Y() => 1;\n}\n",
            f"{defs}/model/core/shop.order.json": mc.json.dumps({"payload": {"load": {"query": "shop.list"}}})}
    eng, old, fun, model = "PEMS.Web/Definitions/Eng.cs", "PEMS.Web/Definitions/Old.cs", "PEMS.Web/Functions/Shop/A.cs", f"{defs}/model/core/shop.order.json"
    found = problems_of(base)
    first = build(base, found, {})
    marked = {eng: [{**first[eng], "state": "ok", "note": "SCRUM-1"}]}
    bad = {**base, eng: f"class Eng {{ string X() => {slug}; }}\n"}
    good = {**base, eng: "class Eng { int X() => 2; }\n"}
    less = {**base, fun: "namespace PEMS.Web.Functions.Shop;\nclass A\n{\n    int X() => 1;\n}\n"}
    touched = {**base, fun: base[fun].replace("X()", "Z()")}

    def run(head: dict, store: dict) -> tuple[list[str], list[str]]:
        return check(base, head, found, problems_of(head), store, store)

    line = lambda state, c, note: f"{eng} | {state} | {c} |  | {note}"
    conflict = "\n".join([HEAD, "<<<<<<< HEAD", line("clean", "0000000000", ""), "=======", line("ok", content(base[eng]), "SCRUM-2"), ">>>>>>> x"])
    later = build(good, problems_of(good), marked)[eng]
    noted = build(base, found, {eng: [{**first[eng], "state": "fix", "note": "a list of plants stands in the code"}]})[eng]
    cases = [
        (first[eng]["state"] == "clean" and first[old]["state"] == "fix" and first[fun]["state"] == "fix" and first[model]["state"] == "fix", "first states"),
        ("module-names" in found[old] and "module-code" in found[fun] and "module-calls" in found[model], "the three problems are found"),
        ([module_call(t, {"shop"}) for t in ("operation ShopPage/List", "query shop.list", "handler record.create", "kind grid", "operation Designer/Save")]
         == [True, True, False, False, False], "only calls to module C# count, not the engine's own names"),
        (f"{defs}/module/core/shop.json" not in first, "a definition without a call is not listed"),
        (run(base, marked) == ([], []), "nothing changed: silent"),
        (len(run(bad, marked)[0]) == 1, "an ok file that names a module is red"),
        (run(bad, {})[0] == [], "a file nobody marked ok is the lock's work, not red here"),
        (run(good, marked)[0] == [] and "the change" in run(good, marked)[1][0], "a changed ok file: read the change"),
        ("it once" in run(good, {})[1][0], "a changed clean file: read it once"),
        (run(less, {}) == ([], []), "a smaller module file is better"),
        ("not better" in run(touched, {})[1][0], "an edited problem file that is not better gets a note"),
        (len(run(base, {old: [{**first[old], "state": "ok"}]})[0]) == 1, "a file with a problem can not be marked ok"),
        (later["state"] == "ok" and later["content"] == content(base[eng]), "an ok file keeps the content it was read at"),
        (build(bad, problems_of(bad), marked)[eng]["state"] == "fix", "an ok mark falls with a new problem"),
        (noted["state"] == "fix" and noted["note"], "a problem a reader wrote stays"),
        (build(base, found, parse(conflict))[eng]["note"] == "SCRUM-2", "a merge conflict keeps the ok mark"),
        (shard("PEMS.Web/Program.cs") == "PEMS.Web.txt" and shard(eng) == "PEMS.Web.Definitions.txt", "one list per folder"),
    ]
    failed = [what for ok, what in cases if not ok]
    for what in failed:
        print(f"SELF-TEST FAIL: {what}")
    print(f"self-test: {len(failed)} failure(s)" if failed else f"self-test: ok ({len(cases)} cases)")
    return 1 if failed else 0


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("paths", nargs="*")
    ap.add_argument("--repo", default=".")
    ap.add_argument("--base", help="default: where the branch left origin/main")
    ap.add_argument("--head", help="a commit; default: the working tree")
    ap.add_argument("--key", default="", help="the Jira key of the job that read the file")
    for flag in ("--changed", "--ok", "--problem", "--update", "--check", "--summary", "--self-test"):
        ap.add_argument(flag, action="store_true")
    a = ap.parse_args()
    if a.self_test:
        return self_test()
    root = Path(git(Path(a.repo), "rev-parse", "--show-toplevel").strip())
    paths = [p.replace("\\", "/").rstrip("/") for p in a.paths]

    if a.changed or a.check:
        base_rev = a.base or git(root, "merge-base", "origin/main", a.head or "HEAD").strip()
        base, head = mc.read_tree(root, base_rev), mc.read_tree(root, a.head)
        base_found = problems_of(base)
        head_found = problems_of(head, mc.module_names(base), set(base))
        red, notes = check(base, head, base_found, head_found, read_store(root, base_rev), read_store(root, a.head))
        if a.changed:
            for rel in sorted(set(base) | set(head)):
                if listed(rel) and base.get(rel) != head.get(rel) and (rel in base_found or rel in head_found):
                    after = "deleted" if rel not in head else show(head_found.get(rel, {})) or "no problem"
                    print(f"{'better' if rel not in head else verdict(base_found.get(rel, {}), head_found.get(rel, {})):7} {rel}: {show(base_found.get(rel, {})) or 'no problem'} -> {after}")
        for n in notes:
            print(f"FILE-AUDIT note: {n}")
        for r in red:
            print(f"FILE-AUDIT: {r}")
        print(f"file audit: {len(red)} problem(s), {len(notes)} note(s)")
        return 1 if red and a.check else 0

    store = read_store(root, None) or read_store(root, "origin/main")   # a branch from before the list reads the one of main
    if a.update or a.ok or a.problem:
        files = mc.read_tree(root, a.head)
        found = problems_of(files)
        rows = build(files, found, store)
        targets = paths[:1] if a.problem else paths
        for rel in targets if a.ok or a.problem else []:
            if rel not in files or not listed(rel):
                print(f"FILE-AUDIT: {rel} is no product file")
                return 1
            if a.ok and rel in found:
                print(f"FILE-AUDIT: {rel} is not ok: {show(found[rel])}")
                return 1
            note = f"{paths[1].replace('|', '/')} ({a.key})" if a.problem and len(paths) > 1 else a.key
            rows[rel] = {"path": rel, "state": "ok" if a.ok else "fix", "content": content(files[rel]), "problems": show(found.get(rel, {})), "note": note}
        write_store(root, rows)
        store = {rel: [r] for rel, r in rows.items()}
        if not a.update:
            return 0
    if a.update or a.summary:
        states = Counter(pick(r, None)["state"] for r in store.values())
        total: Counter = Counter()
        for r in store.values():
            for part in filter(None, pick(r, None)["problems"].split(", ")):
                total[part.rsplit(" ", 1)[0]] += int(part.rsplit(" ", 1)[1])
        print(f"{sum(states.values())} files: " + ", ".join(f"{states[s]} {s}" for s in ("ok", "clean", "fix")))
        for k, n in total.items():
            print(f"  {n} {WORDS.get(k, k)}")
        return 0

    for rel in sorted(r for r in store if any(r == p or r.startswith(p + "/") for p in paths)):
        disk = root / rel
        now = content(disk.read_text(encoding="utf-8-sig", errors="replace")) if disk.exists() else None
        r = pick(store[rel], now)
        hint = ""
        if r["state"] == "ok" and now and now != r["content"]:
            sha = read_at(root, rel, r["content"])
            hint = f" CHANGED since: read only git diff {sha} -- {rel}" if sha else " CHANGED since it was read"
        print(f"{r['state']:5} {rel}: {'; '.join(x for x in (r['problems'], r['note']) if x) or 'nothing found, not read yet'}{hint}")
    for p in paths:
        if not any(r == p or r.startswith(p + "/") for r in store):
            print(f"ok    {p}: a definition without calls to module C#, or no product code" if p.endswith(".json") else f"new   {p}: not on the list yet")
    return 0


if __name__ == "__main__":
    sys.exit(main())
