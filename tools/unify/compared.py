"""What readable.py prints of all containers: how they differ from a revision (--compare) and which old members the models still have (--stays)."""
from __future__ import annotations

import io
import pickle
import subprocess
import sys
import tarfile
import tempfile
from collections import Counter
from pathlib import Path

import convert as cv
import model_sections as ms
import readable as rd
from spare import lean


def served_at(ref: str) -> dict[tuple[str, str], object]:
    """What the containers of a revision serve, read by the tools and the defaults of that revision: a default that changed since then is a difference."""
    needed = ["tools/unify", cv.DEFS, "PEMS.Application/Definitions", "PEMS.UI.Abstractions", "PEMS.UI/Components"]
    with tempfile.TemporaryDirectory() as folder:
        tree = subprocess.run(["git", "archive", ref, *needed], cwd=cv.ROOT, capture_output=True, check=True).stdout
        with tarfile.open(fileobj=io.BytesIO(tree)) as files_then:
            files_then.extractall(folder, filter="data")
        script = "import pickle, readable as rd; from spare import lean; pickle.dump(lean(rd.given(rd.load())), open('served', 'wb'))"
        at = Path(folder, "tools/unify")
        subprocess.run([sys.executable, "-X", "utf8", "-c", script], cwd=at, check=True)
        return pickle.loads((at / "served").read_bytes())


def compare(ref: str) -> int:
    """Prints what differs from the revision; a moved screen and its line in the module are what this conversion is for, so they are counted and not told as a
    difference."""
    from spare import lean   # it reads this module
    before, now = lean(served_at(ref)), lean(rd.given(rd.load()))   # what is spare by now is spare in both
    moved = {key for kind, key in before if kind == "container" and key.startswith("screen/") and (kind, key) not in now
        and ("page", cv.origin_of(before[(kind, key)]).get("key")) in now}
    names = {key.split("/")[-1][:-5] for key in moved}
    for (kind, _), doc in before.items():
        if kind == "container" and doc["kind"] == "module" and (doc["payload"].get("contents") or {}).get("screens"):
            doc["payload"]["contents"]["screens"] = [s for s in doc["payload"]["contents"]["screens"] if s not in names]
    differ = [at for at in sorted({*before, *now}) if not ms.same(before.get(at), now.get(at)) and not (at[0] == "container" and at[1] in moved)]
    for at in differ:
        print("DIFFERENT", *at, "" if at in before and at in now else "(new)" if at in now else "(gone)")
    print(f"{len(now)} compared with {ref}: {dict(Counter(k for k, _ in now))}; {len(moved)} screens moved; {len(differ)} differences")
    return 1 if differ else 0


def stays() -> None:
    docs = rd.load()
    used, rows, count = rd.users(docs), [], Counter()
    for path, doc in docs.items():
        if doc["kind"] != "model":
            continue
        for (section, key), reason in rd.convert_model(doc, used)[1].items():
            by = sorted({u if isinstance(u, str) else f"{u[0][:-1]} {u[1]}" for u in used.get((section, key), set())})
            more = f" and {len(by) - 3} more" if len(by) > 3 else ""
            named = ": " + ", ".join(by[:3]) + more if by else ""
            rows.append(f"| {doc['key']} | {section} | `{key}` | {reason}{named} |")
            count[(section, reason)] += 1
    lines = ["# Old members the models still have (SCRUM-1328)", "",
        "Written by `python tools/unify/readable.py --stays`; do not edit. A source or action stays a member of its model when more than the pages "
        "and forms of that model use it.", "",
             "| Section | Reason | Count |", "|---|---|---|", *(f"| {s} | {r} | {n} |" for (s, r), n in sorted(count.items())), "",
             "| Model | Section | Key | Reason |", "|---|---|---|---|", *rows]
    (cv.HERE / "old-members.md").write_text("\n".join(lines) + "\n", encoding="utf-8", newline="\n")
    print(dict(count))
