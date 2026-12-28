"""The short forms of a stage of a rows-pipeline (PEMS.Application/Definitions/StageShapes.cs): a list of names in place of an object whose names only repeat
each other, and a model a stage reads without its fields. `whole` writes a stage out, `short` writes it short. Standard library only."""
from __future__ import annotations

JOINED = ("join", "union")


def name_list(names: list, stands_for) -> dict:
    """A list in place of an object of names: each name with what it stands for, and an object among them for those that say something else."""
    return {k: v for n in names for k, v in (n if isinstance(n, dict) else {n: stands_for(n)}).items()}


def whole(stage):
    return {kind: written_out(kind, said) for kind, said in stage.items()} if isinstance(stage, dict) else stage


def written_out(kind: str, said):
    if kind == "select" and isinstance(said, list):
        return name_list(said, str)
    if not isinstance(said, dict):
        return said
    if kind in JOINED:
        out = {**said, "columns": name_list(said["columns"], str)} if isinstance(said.get("columns"), list) else said
        read = out.get("read")
        if isinstance(read, dict) and "fields" not in read and isinstance(out.get("columns"), dict):
            out = {**out, "read": {**read, "fields": asked_fields(read, out)}}
        return out
    if kind == "group" and isinstance(said.get("first"), list):
        first = {n: {"calc": "first", "of": column} for n, column in name_list(said["first"], str).items()}
        return {**{k: v for k, v in said.items() if k != "first"}, "measures": {**first, **(said.get("measures") or {})}}
    return said


def asked_fields(read: dict, said: dict) -> list[str]:
    """`id`, and the fields the stage takes or matches by; not a column the read adds itself, and a second name (`as`) stands for its field."""
    added = {x.get("name") for k, v in read.items() if k != "fields" and isinstance(v, list) for x in v if isinstance(x, dict)}
    second, names = read.get("as") or {}, [*said["columns"].values(), *(said.get("match") or {}).values()]
    return list(dict.fromkeys(["id", *sorted(n for n in (second.get(n, n) for n in names) if n not in added)]))


def short(stage, short_names):
    """The stage written short, where that gives the same stage; `short_names` writes an object of names as a list."""
    return {kind: written_short(kind, said, short_names) for kind, said in stage.items()} if isinstance(stage, dict) else stage


def written_short(kind: str, said, short_names):
    if not isinstance(said, dict):
        return said
    if kind == "select":
        return short_names(said, str)
    if kind in JOINED and isinstance(said.get("columns"), dict):
        read = said.get("read")
        if isinstance(read, dict) and isinstance(read.get("fields"), list) and sorted(read["fields"], key=str) == sorted(asked_fields(read, said)):
            said = {**said, "read": {k: v for k, v in read.items() if k != "fields"}}
        return {**said, "columns": short_names(said["columns"], str)}
    if kind == "group" and isinstance(said.get("measures"), dict):
        first = [n for n, m in said["measures"].items() if m == {"calc": "first", "of": n}]
        rest = {n: m for n, m in said["measures"].items() if n not in first}
        if first:
            return {**{k: v for k, v in said.items() if k != "measures"}, "first": first, **({"measures": rest} if rest else {})}
    return said
