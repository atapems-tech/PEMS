"""The command line of the short shapes (part_shapes.py, form_steps.py and the others): each writes one shape in the files of the modules, and only where the
file gives back the same definitions. Standard library only."""
from __future__ import annotations

import argparse
import sys

import arrangements as ar
import convert as cv
import model_sections as ms
import readable as rd


def same_documents(doc: dict, new: dict) -> bool:
    """True when both ways to write a container give the same documents."""
    before, after = (sorted(ms.norm(rd_member(d)) for d in cv.unpack(x)) for x in (doc, new))
    return before == after and ms.same(*(ar.expand(cv.written_out(x)) for x in (doc, new)))


def rd_member(d: dict) -> dict:
    """A definition with the version it has when it names none."""
    return {"version": 1, **d}


def modules(docs: dict) -> dict[str, str]:
    """The module of every container: the one that lists it in its `contents`, else the first part of its key."""
    out = {path: doc["key"].split(".")[0] for path, doc in docs.items()}
    for doc in docs.values():
        if doc["kind"] == "module" and doc["key"] != "core":
            for name, kind in (("screens", "screen"), ("models", "model"), ("flows", "flow")):
                out.update({f"{kind}/core/{key}.json": doc["key"] for key in (doc["payload"].get("contents") or {}).get(name) or []})
    return out


SHAPES = ("name_lists", "step_shapes", "grant_shapes", "form_steps", "part_shapes", "seed_rows", "filtered_parts")


def shape_files(short, what: str, about: str) -> int:
    """The command line of one short shape: writes it in the files of the modules, or tells which file is written another way."""
    ap = argparse.ArgumentParser(description=about, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("modules", nargs="*")
    ap.add_argument("--write", action="store_true")
    ap.add_argument("--check", action="store_true")
    a = ap.parse_args()
    sys.stdout.reconfigure(encoding="utf-8")
    docs, long, before, after = rd.files(), [], 0, 0
    of = modules(docs)
    for path, doc in sorted(docs.items()):
        if a.modules and of[path] not in a.modules:
            continue
        new = short(doc)
        if new != doc and (ms.size(new["payload"]) > ms.size(doc["payload"]) or not same_documents(doc, new)):
            new = doc   # longer, or a piece it uses stands elsewhere
        before, after = before + ms.size(doc["payload"]), after + ms.size(new["payload"])
        if new != doc:
            long.append(path)
            if a.write:
                rd.write(new)
    print(f"{len(long)} containers with {what} that can be shorter: {before} -> {after} values", *(f"NOT SHORT {p}" for p in long if a.check), sep="\n")
    return 1 if a.check and long else 0


def every(doc: dict) -> dict:
    """The container in every shape: what stands several times is written the same way everywhere."""
    import importlib
    for name in SHAPES:
        new = importlib.import_module(name).short(doc)
        doc = new if ms.size(new["payload"]) <= ms.size(doc["payload"]) else doc
    return doc


def other_forms() -> list[str]:
    """The containers that write something another way than the rest."""
    return [path for path, doc in sorted(rd.files().items()) if (new := every(doc)) != doc and same_documents(doc, new)]


if __name__ == "__main__":
    sys.exit(shape_files(every, "a part, a step or a list", __doc__))
