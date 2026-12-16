#!/usr/bin/env python3
"""Service-method inventory per definition family (Robust DEC sweep, SCRUM-1097; audit SCRUM-1038 gap G1).

    python tools/definition-audit/service_inventory.py                      # summary per batch and family
    python tools/definition-audit/service_inventory.py --family meeting     # one family in detail
    python tools/definition-audit/service_inventory.py --write docs/audit-snapshots/SCRUM-1097
    python tools/definition-audit/service_inventory.py --ref origin/main    # read a git ref instead of the working tree
                                                                            # (works in a sparse checkout; nothing is checked out)

A family is the first segment of a definition key (`meeting-create` -> `meeting`); `--family x` also takes `xs`.
For every family it lists:
  - the definitions and the ones that call a hand-written operation (provider operation / operation-options / operation-file,
    handler operation.invoke, a form `load`, an entity action `validate`, an action step): the G1 count;
  - the operations they call: model, action, the interface or class that carries the [PemsOperation] attribute, the classes that
    implement that interface, and the DbSets those classes touch;
  - the candidate seeders: *Seeder.cs files that touch the same DbSets or carry the family's name;
and globally the operations no definition calls any more (candidates for deletion once their other callers are checked).
Standard library only, no build, no database.
"""
import argparse, collections, json, re, subprocess, sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
DEFS = "PEMS.Persistence/Definitions/System/"
OP_PROVIDERS = {"operation", "operation-options", "operation-file"}
NAME = re.compile(r"[A-Za-z_]\w*")   # an operation model or action name (a binding such as "field:model" is not one)

# The Robust DEC sweep batches (coordination note 2026-12-03); a family not listed here is reported under "other".
BATCHES = {
    "B1 foundation": "meeting meetings",
    "B2 PRD": "production",
    "B3 RPT": "report reports executive calendar dashboard home",
    "B4 COR": "letter letters cartable",
    "B5 PPL": "tm task tasks team teams employee employees organization discipline disciplines dw my profile",
    "B6 AST": "equipment mmd mechanical instrument instruments efla fl functional classification asset assets tag tags barcode relationship criticality",
    "B7 MNT": "work cal maintenance cmms permit isolation gas execution simops shift crew job moc",
    "B8 REL": "strategy assignment rcm rel reliability failure finding reading history inspection inspections kpi qc",
    "B9 WHS": "pc material store mr mrq mrs replenishment inventory warehouse intake",
    "B10 PUR": "po purchase procurement pre tender contract contracts vendor vendors irn",
    "B11 DOC": "eng vdr dcc mdb document documents transmittal mdr tq technical table",
}
FAMILY_BATCH = {f: b for b, fams in BATCHES.items() for f in fams.split()}
# module keys that already follow the pattern (not in any batch)
MODULES = {"corp", "erm", "km", "productivity", "maturity", "indicators", "services", "supply"}


class Source:
    """Files of the working tree, or of a git ref read with one `git cat-file --batch`."""

    def __init__(self, ref=None):
        self.ref = ref
        if ref:
            out = subprocess.run(["git", "-C", str(ROOT), "ls-tree", "-r", "--name-only", ref], capture_output=True, check=True).stdout
            self.paths = out.decode("utf-8").splitlines()
        else:
            self.paths = [p.relative_to(ROOT).as_posix() for p in ROOT.rglob("*")
                          if p.is_file() and not {"bin", "obj", ".git", "node_modules"} & set(p.relative_to(ROOT).parts)]

    def read_many(self, paths):
        paths = list(paths)
        if not self.ref:
            return {p: (ROOT / p).read_text(encoding="utf-8-sig", errors="replace") for p in paths}
        proc = subprocess.run(["git", "-C", str(ROOT), "cat-file", "--batch"], input="".join(f"{self.ref}:{p}\n" for p in paths).encode("utf-8"),
                              capture_output=True, check=True)
        data, pos, out = proc.stdout, 0, {}
        for p in paths:
            header_end = data.index(b"\n", pos)
            header = data[pos:header_end].split()
            if len(header) < 3 or header[1] == b"missing":
                pos = header_end + 1
                continue
            size = int(header[2])
            blob = data[header_end + 1: header_end + 1 + size]
            pos = header_end + 1 + size + 1
            out[p] = blob.decode("utf-8-sig", errors="replace")
        return out


def family_of(key):
    return key.split("-", 1)[0]


def operation_refs(node, kinds):
    """(model, action, how) for every operation a definition payload calls.

    Besides the operation providers and handler, any object that names a string `model` and `action` is a call, wherever it is
    nested: a form `load`, an entity action `validate`, an action step, an operation `precondition`, a dataset of the pdf provider
    (`datasets.<name>`) or any other wrapper (SCRUM-1148: the pdf datasets were missed, so called operations were reported as
    having no caller). A nested pair counts only when both are plain names; `args` such as { "model": "field:model" } are bindings."""
    found = []
    counted = set()   # the parameters already counted as a provider's or handler's call

    def walk(n, path):
        if isinstance(n, dict):
            params = n.get("parameters") if isinstance(n.get("parameters"), dict) else None
            if n.get("provider") in OP_PROVIDERS and params and isinstance(params.get("model"), str):
                found.append((params["model"], params.get("action"), "provider:" + n["provider"]))
                counted.add(id(params))
            if n.get("handler") == "operation.invoke" and params and isinstance(params.get("model"), str):
                found.append((params["model"], params.get("action"), "handler:operation.invoke"))
                counted.add(id(params))
            if (id(n) not in counted and isinstance(n.get("model"), str) and isinstance(n.get("action"), str)
                    and NAME.fullmatch(n["model"]) and NAME.fullmatch(n["action"])):
                parent = path[-1] if path else ""
                how = parent if parent in ("load", "validate", "operation") else "nested:" + ".".join(path[-2:])
                found.append((n["model"], n["action"], how))
            for k, v in n.items():
                walk(v, path + [k])
        elif isinstance(n, list):
            for v in n:
                walk(v, path)

    walk(node, [])
    return found


ATTR = re.compile(r'PemsOperation\(\s*"(\w+)"\s*,\s*"(\w+)"(?:\s*,\s*"([^"]*)")?[^)]*\)')   # also with named arguments (Roles = "...")
SIG = re.compile(r'^\s*(?:public\s+)?(?:async\s+)?[\w<>\[\],?.() ]+?\s+(\w+)\s*\(', re.M)
TYPE_DECL = re.compile(r'\b(interface|class|record)\s+(\w+)')
DBSET = re.compile(r'DbSet<(\w+)>\s+(\w+)')


def scan_operations(cs_files):
    ops = {}
    for path, text in cs_files.items():
        if "PemsOperation(" not in text:
            continue
        decls = [(m.start(), m.group(1), m.group(2)) for m in TYPE_DECL.finditer(text)]
        for m in ATTR.finditer(text):
            owner = next(((kind, name) for pos, kind, name in reversed(decls) if pos < m.start()), ("?", "?"))
            sig = SIG.search(text, m.end())
            ops[(m.group(1), m.group(2))] = {"model": m.group(1), "action": m.group(2), "permission": m.group(3),
                                            "owner": owner[1], "ownerKind": owner[0], "method": sig.group(1) if sig else None, "file": path}
    return ops


def implementers(cs_files, type_names):
    impl = collections.defaultdict(list)
    pattern = re.compile(r'\bclass\s+(\w+)\b[^{;]*?:\s*([^{]+)\{')
    for path, text in cs_files.items():
        for m in pattern.finditer(text):
            bases = {b.strip().split("<")[0] for b in re.sub(r'\([^)]*\)', '', m.group(2)).split(",")}
            for t in type_names & bases:
                impl[t].append({"class": m.group(1), "file": path})
    return impl


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--ref", help="read this git ref instead of the working tree")
    ap.add_argument("--family", help="print one family in detail")
    ap.add_argument("--write", help="write inventory.json and inventory.md into this folder")
    args = ap.parse_args()

    src = Source(args.ref)
    def_paths = [p for p in src.paths if p.startswith(DEFS) and p.endswith(".json")]
    cs_paths = [p for p in src.paths if p.endswith(".cs") and not p.startswith(("PEMS.Tests/", "PEMS.UI.Tests", "legacy-trash/", "PEMS.Migrations/"))
                and "/Migrations/" not in p]
    files = src.read_many(def_paths + cs_paths)
    cs = {p: files[p] for p in cs_paths if p in files}

    ops = scan_operations(cs)
    owners = {o["owner"] for o in ops.values()}
    impl = implementers(cs, owners)
    dbsets = {}
    for text in cs.values():
        if "class PEMSDbContext" in text:
            dbsets = {name: ent for ent, name in DBSET.findall(text)}
    dbset_use = re.compile(r'\.(' + "|".join(sorted(dbsets, key=len, reverse=True)) + r')\b') if dbsets else None

    def touched(path):
        return sorted(set(dbset_use.findall(cs.get(path, "")))) if dbset_use else []

    class_files = collections.defaultdict(list)
    for owner, items in impl.items():
        for i in items:
            class_files[owner].append(i)

    families = collections.defaultdict(lambda: {"definitions": 0, "byKind": collections.Counter(), "calling": [], "operations": {}})
    called = collections.Counter()
    for p in def_paths:
        if p not in files:
            continue
        try:
            d = json.loads(files[p])
        except ValueError:
            continue
        key, kind = d.get("key") or Path(p).stem, d.get("kind") or p[len(DEFS):].split("/")[0]
        fam = families[family_of(key)]
        fam["definitions"] += 1
        fam["byKind"][kind] += 1
        refs = operation_refs(d.get("payload"), kind)
        refs = [r for r in refs if (r[0], r[1]) in ops] + [r for r in refs if (r[0], r[1]) not in ops and r[2] != "load"]
        if refs:
            fam["calling"].append({"key": key, "kind": kind, "calls": [f"{m}.{a} ({how})" for m, a, how in refs]})
        for m, a, how in refs:
            called[(m, a)] += 1
            o = ops.get((m, a))
            entry = fam["operations"].setdefault(f"{m}.{a}", {"model": m, "action": a, "known": o is not None, "uses": 0})
            entry["uses"] += 1
            if o:
                entry.update({"owner": o["owner"], "method": o["method"], "file": o["file"], "permission": o["permission"]})

    seeders = {p: touched(p) for p in cs if p.endswith("Seeder.cs")}
    result = {"ref": args.ref or "working tree", "families": {}, "unusedOperations": [], "totals": {}}
    for name, fam in sorted(families.items()):
        owners_here = sorted({o.get("owner") for o in fam["operations"].values() if o.get("owner")})
        classes = sorted({(c["class"], c["file"]) for o in owners_here for c in class_files.get(o, [])})
        sets = sorted({s for _, f in classes for s in touched(f)} | {s for o in fam["operations"].values() if o.get("file") for s in touched(o["file"])})
        seed = sorted(p for p, used in seeders.items() if (set(used) & set(sets)) or re.search(rf'(?i)\b{re.escape(name)}', Path(p).stem))
        result["families"][name] = {
            "batch": FAMILY_BATCH.get(name, "module" if name in MODULES else "other"),
            "definitions": fam["definitions"], "byKind": dict(fam["byKind"]), "g1": len(fam["calling"]),
            "operations": sorted(fam["operations"].values(), key=lambda o: (o["model"], o["action"] or "")),
            "owners": owners_here, "classes": [{"class": c, "file": f} for c, f in classes], "dbSets": sets,
            "seeders": [{"file": p, "dbSets": sorted(set(seeders[p]) & set(sets))} for p in seed],
            "calling": fam["calling"]}
    result["unusedOperations"] = [ops[k] for k in sorted(ops) if called[k] == 0]
    result["totals"] = {"definitions": sum(f["definitions"] for f in result["families"].values()),
                        "g1": sum(f["g1"] for f in result["families"].values()),
                        "operations": len(ops), "unusedOperations": len(result["unusedOperations"]),
                        "operationOwners": len(owners), "seeders": len(seeders)}

    if args.family:
        wanted = [f for f in (args.family, args.family + "s") if f in result["families"]]
        if not wanted:
            print(f"no family '{args.family}'", file=sys.stderr)
            return 1
        print(json.dumps({f: result["families"][f] for f in wanted}, ensure_ascii=False, indent=2))
        return 0

    md = markdown(result)
    if args.write:
        out = Path(args.write)
        out.mkdir(parents=True, exist_ok=True)
        # the snapshot keeps the operations, classes and seeders per family; the definition-by-definition list is `--family <name>`
        snapshot = dict(result, families={n: {k: v for k, v in f.items() if k != "calling"} | {"callingKeys": [c["key"] for c in f["calling"]]}
                                          for n, f in result["families"].items()})
        (out / "inventory.json").write_text(json.dumps(snapshot, ensure_ascii=False, indent=1) + "\n", encoding="utf-8", newline="\n")
        (out / "inventory.md").write_text(md, encoding="utf-8", newline="\n")
        print(f"wrote {out / 'inventory.md'} and inventory.json")
    else:
        print(md)
    return 0


def markdown(r):
    t = r["totals"]
    lines = [
        "# Service-method inventory per family (SCRUM-1097)", "",
        f"Source: {r['ref']}. Generated by `python tools/definition-audit/service_inventory.py --write <folder>`; "
        "`--family <name>` prints one family with every definition, operation, class and seeder.", "",
        f"{t['definitions']} definitions; **{t['g1']}** call a hand-written operation (G1). {t['operations']} `[PemsOperation]` methods on "
        f"{t['operationOwners']} interfaces or classes; **{t['unusedOperations']}** are called by no definition. {t['seeders']} `*Seeder.cs` files.", "",
        "## Per batch", "", "| Batch | Families with G1 | G1 | Operations called | Owners (interfaces) | Candidate seeders |", "|---|---|---|---|---|---|"]
    by_batch = collections.defaultdict(list)
    for name, f in r["families"].items():
        by_batch[f["batch"]].append((name, f))
    order = list(BATCHES) + ["module", "other"]
    for b in order:
        fams = by_batch.get(b, [])
        if not fams:
            continue
        g1 = sum(f["g1"] for _, f in fams)
        lines.append(f"| {b} | {', '.join(n for n, f in fams if f['g1']) or '-'} | {g1} | {sum(len(f['operations']) for _, f in fams)} | "
                     f"{len({o for _, f in fams for o in f['owners']})} | {len({s['file'] for _, f in fams for s in f['seeders']})} |")
    lines += ["", "## Per family (G1 > 0)", "", "| Family | Batch | Definitions | G1 | Operations | Interfaces or classes with the attribute | Implementing classes | Candidate seeders |",
              "|---|---|---|---|---|---|---|---|"]
    for name, f in sorted(r["families"].items(), key=lambda kv: (-kv[1]["g1"], kv[0])):
        if not f["g1"]:
            continue
        seeds = ", ".join(Path(s["file"]).stem for s in f["seeders"]) or "-"
        lines.append(f"| `{name}` | {f['batch']} | {f['definitions']} | {f['g1']} | {len(f['operations'])} | {', '.join(f['owners']) or '-'} | "
                     f"{', '.join(c['class'] for c in f['classes']) or '-'} | {seeds} |")
    lines += ["", "Candidate seeders share a DbSet with the family's services or carry its name: check each one before moving it (a shared table such as Employees "
              "links many families).", "", f"## Operations no definition calls ({t['unusedOperations']})", "",
              "Delete only after a grep for other callers (controllers, other services, AI tools, tests).", "", "| Model.Action | Owner | Method | File |", "|---|---|---|---|"]
    for o in r["unusedOperations"]:
        lines.append(f"| {o['model']}.{o['action']} | {o['owner']} | {o['method'] or '?'} | `{o['file']}` |")
    return "\n".join(lines) + "\n"


if __name__ == "__main__":
    sys.exit(main())
