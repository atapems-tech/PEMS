"""The short way to write the row sets of a source or a step (`sets`), by the rules of PEMS.Application/Definitions/SetShapes.cs; `step_shapes.py` writes it.

- `fields`: a list of names, each the field of that name (`workOrder` is `work-order`), an object among them for the others;
- `on` of a join: a list of columns, each equal to the column of that name in this row;
- `by`: `{ "order": "orders" }` for the values the column `id` of the set `orders` has, `"orders.request"` for another column;
- `codes`: a text lists the codes of its value, an object holds a condition by code;
- `measures`: a word is that function of the column of the same name; `expr` is said when it is another.
"""
from __future__ import annotations

import re

import name_lists
from model_sections import same
from section_sources import name_list

SETS = "sets"


def slug_of(name: str) -> str:
    return re.sub("[A-Z]", lambda c: "-" + c[0].lower(), name)


def mapped(node, change):
    """The node with every row set changed."""
    if isinstance(node, list):
        return [mapped(x, change) for x in node]
    if not isinstance(node, dict):
        return node
    node = {k: mapped(v, change) for k, v in node.items()}
    if isinstance(node.get(SETS), dict):
        node[SETS] = {k: change(s) if isinstance(s, dict) else s for k, s in node[SETS].items()}
    return node


def column(name: str) -> str:
    return "row." + name


def fields_by(one: dict):
    return slug_of if isinstance(one.get("model"), str) else str


def joins(one: dict, change) -> dict:
    if not isinstance(one.get("join"), dict):
        return one
    return {**one, "join": {k: {**j, "on": change(j["on"])} if isinstance(j, dict) and "on" in j else j for k, j in one["join"].items()}}


# ---------------------------------------------------------------------------------------------------------------------------- writing out
def measure(name: str, said):
    said = {"fn": said} if isinstance(said, str) else said
    return {"expr": "1" if said.get("fn") == "count" else column(name), **said} if isinstance(said, dict) else said


def codes_of(entry) -> list:
    if isinstance(entry, str):
        return [{"list": entry}]
    return [{"code": c, "when": when} for c, when in entry.items()] if isinstance(entry, dict) and not {"code", "list"} & set(entry) else [entry]


def whole_set(one: dict) -> dict:
    one = joins(dict(one), lambda on: name_list(on, column) if isinstance(on, list) else on)
    if isinstance(one.get("fields"), list):
        one["fields"] = name_list(one["fields"], fields_by(one))
    if (isinstance(by := one.get("by"), dict) and len(by) == 1 and "set" not in by
            and isinstance(place := next(iter(by.values())), str) and place.count(".") < 2):
        at, _, other = place.partition(".")
        one["by"] = {"field": next(iter(by)), "set": at, "column": other or "id"}
    if isinstance(one.get("codes"), dict):
        one["codes"] = {k: [c for entry in v for c in codes_of(entry)] if isinstance(v, list) else v for k, v in one["codes"].items()}
    if isinstance(one.get("group"), dict) and isinstance(one["group"].get("measures"), dict):
        one["group"] = {**one["group"], "measures": {k: measure(k, m) for k, m in one["group"]["measures"].items()}}
    return one


def whole(node):
    return mapped(node, whole_set)


# ---------------------------------------------------------------------------------------------------------------------------- writing short
def short_measure(name: str, said):
    if not isinstance(said, dict):
        return said
    less = {k: v for k, v in said.items() if (k, v) != ("expr", measure(name, {"fn": said.get("fn")})["expr"])}
    return less["fn"] if set(less) == {"fn"} else less


def short_codes(entries: list) -> list:
    out = []
    for entry in entries:
        if isinstance(entry, dict) and set(entry) == {"list"}:
            out.append(entry["list"])
        elif isinstance(entry, dict) and set(entry) == {"code", "when"} and entry["code"] not in ("code", "list"):
            if not (out and isinstance(out[-1], dict) and not {"code", "list"} & set(out[-1]) and entry["code"] not in out[-1]):
                out.append({})
            out[-1][entry["code"]] = entry["when"]
        else:
            out.append(entry)
    return out


def short_set(one: dict) -> dict:
    full = whole_set(one)
    made = joins(dict(full), lambda on: name_lists.short_names(on, column) if isinstance(on, dict) else on)
    if isinstance(made.get("fields"), dict) and "use" not in made["fields"]:
        made["fields"] = name_lists.short_names(made["fields"], fields_by(made))
    by = made.get("by")
    if isinstance(by, dict) and set(by) == {"field", "set", "column"}:
        named = {by["field"]: by["set"] + ("" if by["column"] == "id" else "." + by["column"])}
        made["by"] = by if name_lists.like_text(named) else named
    if isinstance(made.get("codes"), dict):
        made["codes"] = {k: short_codes(v) if isinstance(v, list) else v for k, v in made["codes"].items()}
    if isinstance(made.get("group"), dict) and isinstance(made["group"].get("measures"), dict) and "use" not in made["group"]["measures"]:
        made["group"] = {**made["group"], "measures": {k: short_measure(k, m) for k, m in made["group"]["measures"].items()}}
    return made if same(whole_set(made), full) else one


def short(node):
    return mapped(node, short_set)
