#!/usr/bin/env python3
"""SCRUM-1467: the form fields a user fills in and no step of the action reads, the same rules as PEMS.Application/Definitions/LostParts.cs (the regions a
layout does not have are told by convert.py --check).

    python tools/unify/lost_parts.py     # answers 1 when a shipped form loses a field

A step that names each value it reads is known (NAMING); of a form with any other step nothing is said. Standard library only.
"""
from __future__ import annotations

import re
import sys

import readable as rd

NAMING = ("record.", "values.", "action.", "workflow.", "person.", "rows.", "notification.", "phase.", "access.")
ALWAYS = {"comment", "file", "rowVersion", "id"}   # read without being named
WORD = re.compile(r"[A-Za-z_][\w-]*")


def words(node) -> set[str]:
    """The words of the names and texts of a node, without what is written for people."""
    if isinstance(node, dict):
        return set() if {"en", "fa"} & node.keys() else {w for k in node for w in WORD.findall(k)}.union(*map(words, node.values()))
    if isinstance(node, list):
        return set().union(*map(words, node))
    return set(WORD.findall(node)) if isinstance(node, str) else set()


def steps(node):
    if isinstance(node, dict) and isinstance(node.get("handler"), str):
        yield node
    for value in node.values() if isinstance(node, dict) else node if isinstance(node, list) else ():
        yield from steps(value)


def read(form: dict, actions: dict[str, dict]) -> set[str] | None:
    """The words of the actions of a form; None when one of them may read a value without naming it."""
    asked = [key for o in [form, *(form.get("submitActions") or [])] for key in (o.get("actionKey"), o.get("action")) if isinstance(key, str)]
    found, seen = set(), set()
    if not asked:
        return None
    for key in asked:
        if key in seen:
            continue
        seen.add(key)
        if key not in actions:
            return None
        for step in steps(actions[key]):
            given = step.get("parameters") or {}
            unnamed = step["handler"] in ("record.save", "record.create", "record.update") and not {"fields", "map"} & {*given}
            if unnamed or step["handler"].startswith("record.import.") or not step["handler"].startswith(NAMING):
                return None
            if step["handler"] == "action.run" and "values" not in step and isinstance(given.get("action"), str):
                asked.append(given["action"])
        found |= words(actions[key])
    return found


def lost(form: dict, actions: dict[str, dict]) -> list[str]:
    known = read(form, actions)
    if known is None:
        return []
    fields = [f for f in form.get("fields") or [] if isinstance(f, dict)]
    about = words([v for k, v in form.items() if k not in ("fields", "columns", "id")])
    return [name for f in fields if (name := f.get("name")) and name not in ALWAYS and f.get("readOnly") is not True and f.get("hidden") is not True
        and not (f.get("kind") == "checkbox" and f.get("required") is True) and name not in known | about
        and name not in words([{k: v for k, v in o.items() if k != "name"} for o in fields if o.get("name") != name])]


def main() -> int:
    given = rd.given(rd.load())
    actions = {key: d["payload"] for (kind, key), d in given.items() if kind == "action"}
    found = [(key, name) for (kind, key), d in given.items() if kind == "form" for name in lost(d["payload"], actions)]
    print(f"{len(found)} form fields that no step reads", *(f"LOST {key}: {name}" for key, name in found), sep="\n")
    return 1 if found else 0


if __name__ == "__main__":
    sys.exit(main())
