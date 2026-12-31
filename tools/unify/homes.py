#!/usr/bin/env python3
"""The one home of every source and action (chapter 10, section 0.2a): what one container uses stands there; what several use in the model of its module
whose rows it reads; what several use and reads others in one that uses it, and in the module when it stands in none of them. A member never goes to another
module than its only user's: with a module switched off its members go too. So what several modules use never stands in one of them, only with its rows.
An action that works on the rows of the model it stands in is at home there, whoever shows its button; what is written with a shared piece of its container
stays beside that piece, as long as its user is of the same module; so does what is worked out of other sources of its module.

    python tools/unify/homes.py --check                 # every source and action outside its home; answers 1 when there is one
    python tools/unify/homes.py --move core.bid erm     # moves those that stand in, or go to, these modules (or models); each only when it stays the same

Standard library only.
"""
from __future__ import annotations

import argparse
import json
import sys

import convert as cv
import member_users as mu
import model_sections as ms
import model_targets
import readable
import shared_pieces
from file_text import written

KINDS = {"sources": "data-source", "actions": "action"}
ONE, MODEL, MODULE, NOBODY = "only its user", "the model it reads", "its module", "nobody names it"


def of_program() -> set[tuple[str, str]]:
    """The members the program asks for by their address, in a script or a component (the saved views of a grid, the bell); they stay where they stand."""
    found = cv.git("grep", "-h", "-o", "-I", "-E", "/(d|x|a)/[a-z][a-z0-9.-]+", "--", "PEMS.UI", "PEMS.Web", "PEMS.Application", ":!*.min.js")
    return set().union(*(mu.named(line) for line in found.split()))


def asked_by(program: set[tuple[str, str]], what: tuple[str, str]) -> bool:
    """Whether the program asks for a member: by its whole address, or by a beginning that ends with a dash and gets its last word there."""
    return what in program or any(section == what[0] and key.endswith("-") and what[1].startswith(key) for section, key in program)


def names_piece(node, own: dict) -> bool:
    """Whether a part is written with a piece of the `shared` it stands beside."""
    if isinstance(node, dict):
        return node.get("use") in own or any(names_piece(v, own) for v in node.values())
    return isinstance(node, list) and any(names_piece(v, own) for v in node)


class Homes:
    """Where the members of the containers stand, who uses them and what they read."""

    def __init__(self, docs: dict[str, dict]):
        self.docs, self.users = docs, mu.users(docs)
        self.path = {doc["key"]: path for path, doc in docs.items() if doc["kind"] == "model"}
        self.modules = {doc["key"]: path for path, doc in docs.items() if doc["kind"] == "module"}
        self.module = {key: doc["key"] for doc in docs.values() if doc["kind"] == "module" for v in (doc["payload"].get("contents") or {}).values()
            for key in v}
        self.held, self.stands = {}, {}
        self.pieces = {(s, k) for doc in readable.files().values() if (own := doc["payload"].get("shared")) for s in KINDS
            for k, entry in (doc["payload"].get(s) or {}).items() if names_piece(entry, own)}
        for path, doc in docs.items():
            for d in cv.unpack(doc):
                section = next((s for s, k in cv.MEMBER_KIND.items() if k == d["kind"]), None)
                if section in mu.MEMBERS:
                    self.held[section, d["key"]] = path, d["payload"]

    def module_of(self, path: str) -> str:
        key = self.docs[path]["key"]
        return key if self.docs[path]["kind"] == "module" else self.module.get(key, key.split(".")[0])

    def wrong(self) -> list[tuple[tuple[str, str], str, str, str]]:
        """Each member of `sources` and `actions` outside its home: what, where it stands, the reason, its home (empty when nobody names it)."""
        out, program = [], of_program()
        for path, doc in self.docs.items():
            for what in ((s, k) for s in KINDS for k in doc["payload"].get(s) or {}):
                by = {self.held[u][0] if isinstance(u, tuple) else u for u in self.users.get(what, ()) if not isinstance(u, tuple) or u in self.held}
                if by == {path} or asked_by(program, what):
                    continue
                payload = self.held[what][1]
                asked = (payload.get("parameters") or {}).get("fieldOf")   # the choices of one field are read by the right of its model
                reads = {asked} & {*self.path} or {t for t in mu.texts(payload) if t in self.path}
                model = self.path[next(iter(reads))] if len(reads) == 1 else None
                if model and self.module_of(model) != self.module_of(path) and {self.module_of(p) for p in by} <= {self.module_of(path)}:
                    model = None   # only its own module asks: it goes with that module; one that others ask too goes with its rows
                if not by:
                    reason, home = NOBODY, ""
                elif model and (model in by | {path} or len(by) > 1):
                    reason, home = MODEL, model
                elif len(by) == 1:
                    reason, home = ONE, next(iter(by))
                elif path in by or doc["key"] in reads:
                    continue
                else:
                    reason, home = MODULE, self.modules[self.module_of(path)]
                near, own = home and self.module_of(home) == self.module_of(path), self.module_of(path)
                if near and what in self.pieces or what[0] == "actions" and doc["key"] in reads:
                    continue
                if not near and by and any(self.module_of(self.held["sources", t][0]) == own for t in mu.texts(payload) if ("sources", t) in self.held):
                    continue   # worked out of the sources of its own module, for a page of another
                if home != path:
                    out.append((what, path, reason, home))
        return out


def entry_of(file: dict, homes: Homes, what: tuple[str, str], home: str) -> dict | None:
    """The one entry of the home that uses the member, which then holds it in `reads` or `actions`; None for the section itself."""
    by = [u for u in homes.users.get(what, ()) if isinstance(u, tuple)]
    if file["kind"] != "model" or len(by) != 1 or homes.held[by[0]][0] != home:
        return None
    found = [e for s in ms.SECTIONS if isinstance(e := (file["payload"].get(s) or {}).get(by[0][1]), dict)]
    return found[0] if len(found) == 1 and ms.TABLE not in found[0] else None


def place_of(file: dict, what: tuple[str, str]) -> dict | None:
    """The object of a file that holds the member: its section, or the entry of a list or form that has it for itself; None for one a page writes in it."""
    section, key = what
    if key in (file["payload"].get(section) or {}):
        return file["payload"][section]
    own = "reads" if section == "sources" else "actions"
    entries = [e.get(own) for s in ms.SECTIONS for e in (file["payload"].get(s) or {}).values() if isinstance(e, dict)]
    return next((held for held in entries if isinstance(held, dict) and key in held), None)


def shapes(entry: dict, whole: dict, own: str, home: dict):
    """The ways to write a moved entry, the shortest first: without the model when its rows are the home's, as it is, with its model, written out."""
    mine = home["key"] if home["kind"] == "model" else None
    if entry.get("model") == mine:
        yield {k: v for k, v in entry.items() if k != "model"}
    yield entry
    yield {**entry, "model": own}
    yield {k: v for k, v in whole.items() if k not in ("version", "description")}


class Reader:
    """One container as the engines read it, with the shared pieces and the models of all; read once, so that a move is proved in no time."""

    def __init__(self, files: dict[str, dict]):
        self.modules = shared_pieces.of_modules(files.values())
        self.targets = model_targets.Targets({path: shared_pieces.whole(doc, self.modules) for path, doc in files.items()})

    def served(self, doc: dict, what: tuple[str, str]) -> dict | None:
        """The document of a member; its title is that of its container and says nothing."""
        whole = readable.whole(shared_pieces.whole(doc, self.modules), self.targets)
        found = [d["payload"] for d in cv.unpack(whole) if (d["kind"], d["key"]) == (KINDS[what[0]], what[1])]
        return found[0] if len(found) == 1 else None


def move(modules: list[str]) -> int:
    files, homes = readable.files(), Homes(readable.load())
    reader = Reader(files)
    done, stays, touched = 0, [], set()
    for what, path, reason, home in homes.wrong():
        at = {homes.docs[p]["key"] for p in (path, home) if p} | {homes.module_of(p) for p in (path, home) if p}
        if reason == NOBODY or not at & {*modules}:
            continue
        section, key = what
        before, source, target = homes.held[what][1], files[path], files[home]
        if (stood := place_of(source, what)) is None:
            stays.append(f"{section} {key}: {path} -> {home}")
            continue
        entry = stood.pop(key)
        holder = entry_of(target, homes, what, home)
        into = target["payload"].setdefault(section, {}) if holder is None else holder.setdefault("reads" if section == "sources" else "actions", {})
        whole = homes.docs[path]["payload"][section][key]
        for shape in shapes(entry, whole, source["key"], target):
            into[key] = shape
            try:
                same = ms.same(reader.served(target, what), before)
            except (ValueError, KeyError, TypeError, cv.ConvertError):   # a shared piece or a field the home does not have
                same = False
            if same:
                break
        if same:
            done += 1
            touched |= {path, home}
        else:
            del into[key]
            stood[key] = entry
            stays.append(f"{section} {key}: {path} -> {home}")
        for payload in (source["payload"], target["payload"]):
            if payload.get(section) == {}:
                del payload[section]
    for path in touched:
        order = cv.SECTION_ORDER[files[path]["kind"]]
        files[path]["payload"] = {s: files[path]["payload"][s] for s in sorted(files[path]["payload"], key=lambda s: order.index(s) if s in order else -1)}
        readable.write(files[path])
    print(f"{done} moved, {len(touched)} files written, {len(stays)} stay", *stays, sep="\n  ")
    return 0


def check() -> int:
    wrong = Homes(readable.load()).wrong()
    for (section, key), path, reason, home in wrong:
        print(f"{section} {key}: {path} -> {home or '-'} ({reason})")
    print(f"{len(wrong)} sources and actions outside their home")
    return 1 if wrong else 0


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--check", action="store_true")
    ap.add_argument("--move", nargs="+", metavar="module")
    a = ap.parse_args()
    sys.stdout.reconfigure(encoding="utf-8")
    return move(a.move) if a.move else check()


if __name__ == "__main__":
    sys.exit(main())
