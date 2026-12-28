#!/usr/bin/env python3
"""The short way to write a step of `steps`, the same rules as PEMS.Application/Definitions/StepShapes.cs.

    python tools/unify/step_shapes.py --write [module ...]    # writes the steps of the containers short (of every module when none is named)
    python tools/unify/step_shapes.py --check                 # answers 1 when a step could be shorter, or when its short form is not the same step
    python tools/unify/step_shapes.py --largest 15            # the largest step lists with their number of values

- a parameter of the handler stands on the step itself, without `parameters`; the parameter `values` is written `compute` there, because `values` are what the
step is given;
- a step on the rows of the model it stands in names no `recordType`;
- the `map` of a write may be a list of names: a name in camel case stands for the field of that name;
- in `values`, `"field": ["reason"]` is `"reason": "field:reason"` and `"step:v": ["note"]` is `"note": "step:v.note"`;
- `"first": ["code", { "text": "name" }]` of rows.read takes the column `code` under its own name;
- the row sets a step or a source reads are short too (set_shapes.py);
- `id` is the value `id`; a step that works on one record and says none takes the posted one.

Each step is kept short only when it gives back the same step. Standard library only.
"""
from __future__ import annotations

import argparse
import functools
import re
import sys

import model_sections as ms
import set_shapes
from model_sections import size
from name_lists import like_text, short_names
from section_sources import name_list

STEP = {"as", "handler", "when", "writes", "parameters", "values", "afterRefusal"}   # what a step says itself, whatever its handler reads
ID, COMPUTE, POSTED, READ, FIRST = "id", "compute", "field:id", "record.read", "first"
# the handlers that work on rows of one model: without a recordType, the model the step stands in
ON_MODEL = {"record.create", "record.create-rows", "record.createFrom", "record.delete", "record.merge", "record.number", "record.read", "record.save",
    "record.toggle", "record.update",
            "record.update-where", "phase.check", "phase.record", "workflow.cancel", "workflow.start", "workflow.transition"}
ON_ONE = {"record.delete", "record.read", "record.toggle", "record.update", "workflow.transition"}   # the handlers that work on the record the value `id` names


@functools.cache
def inputs(handler: str | None) -> frozenset[str]:
    """The parameters the catalog declares for a handler."""
    def of(key: str) -> set[str]:
        entry = ms.INPUTS.get(key) or {}
        return set(entry.get("properties") or {}).union(*map(of, entry.get("include") or []))
    return frozenset(of(f"action:{handler}"))


def whole_step(step: dict, record: str | None) -> dict:
    """The step with everything written out."""
    if not all(isinstance(step.get(part) or {}, dict) for part in ("parameters", "values")):
        return step   # the check of the steps says what is wrong
    handler, declared = step["handler"], inputs(step["handler"])
    out, parameters, values = {}, dict(step.get("parameters") or {}), whole_values(step.get("values") or {})
    for name, value in step.items():
        parameter = "values" if name == COMPUTE else name
        if name in STEP or parameter not in declared and name != ID:
            out[name] = value
        else:
            into = parameters if parameter in declared else values
            both = isinstance(into.get(parameter), dict) and isinstance(value, dict)
            into[parameter] = {**into[parameter], **value} if both else value
    if isinstance(parameters.get(FIRST), list):
        parameters[FIRST] = name_list(parameters[FIRST], str)
    if record and handler in ON_MODEL:
        parameters.setdefault("recordType", record)
    if handler in ON_ONE and not (handler == READ and "match" in parameters):
        values.setdefault(ID, POSTED)
    return out | ({"parameters": parameters} if parameters else {}) | ({"values": values} if values else {})


def whole_values(values: dict) -> dict:
    """`"field": ["reason"]` is `"reason": "field:reason"`, and `"step:v": ["note"]` is `"note": "step:v.note"`."""
    out = {}
    for name, value in values.items():
        out |= {n: said(name, n) for n in value} if isinstance(value, list) else {name: value}
    return out


def said(source: str, name: str) -> str:
    return f"{source}{'.' if ':' in source else ':'}{name}"


def short_values(values: dict) -> dict:
    """The values with those that keep their name in a list under their source; a single one says it as shortly by itself."""
    names = {}
    for name, value in values.items():
        source = value[:-len(name) - 1] if isinstance(value, str) else ""
        if source and source not in values and value == said(source, name) and re.fullmatch(r"[a-z]+(:[A-Za-z][A-Za-z0-9-]*)?", source):
            names.setdefault(source, []).append(name)
    many = {source: found for source, found in names.items() if len(found) > 1}
    listed = {name for found in many.values() for name in found}
    return {**many, **{k: v for k, v in values.items() if k not in listed}}


def whole(doc: dict) -> dict:
    """The container with every step and row set written out."""
    doc = {**doc, "payload": set_shapes.whole(doc["payload"])}
    m = ms.Model(doc["key"], doc)

    def written(step: dict, _) -> dict:
        full = whole_step(step, m.record)
        return {**full, "parameters": m.with_map(full["parameters"])} if isinstance(full.get("parameters"), dict) else full
    return mapped(doc, written)


def mapped(doc: dict, change) -> dict:
    """The container with every step that names a handler changed: `change(step, place)`, with the names that lead to its list."""
    def go(node, place):
        if isinstance(node, list):
            return [go(x, place) for x in node]
        if not isinstance(node, dict):
            return node
        if place[-1:] == ("steps",) and isinstance(node.get("handler"), str):
            return change(node, place)
        return {k: go(v, (*place, k)) for k, v in node.items()}
    return {**doc, "payload": go(doc["payload"], ())}


# ------------------------------------------------------------------------------------------------------------------------------ writing short
def short_step(step: dict, record: str | None) -> dict:
    """The shortest way to write a step."""
    full, handler = whole_step(step, record), step.get("handler")
    declared = inputs(handler)
    parameters, values = dict(full.get("parameters") or {}), dict(full.get("values") or {})
    out = {k: v for k, v in full.items() if k not in ("parameters", "values")}
    if record and handler in ON_MODEL and parameters.get("recordType") == record:
        parameters.pop("recordType")
    if handler in ON_ONE and values.get(ID) == POSTED and not (handler == READ and "match" in parameters):
        values.pop(ID)
    if isinstance(parameters.get(FIRST), dict):
        parameters[FIRST] = short_names(parameters[FIRST], str)
    if ID in values and ID not in declared:
        out[ID] = values.pop(ID)
    if not like_text(parameters.get("values")) and all(name in declared and (name == "values" or name not in STEP) for name in parameters):
        out.update({COMPUTE if name == "values" else name: value for name, value in parameters.items()})
    elif parameters:
        out["parameters"] = parameters
    if values:
        out["values"] = short_values(values)
    last = {name: i for i, name in enumerate(["as", "handler", "when", "recordType", ID, "writes"])}
    out = {k: out[k] for k in sorted(out, key=lambda k: last.get(k, 50 if k != "values" else 99))}
    return out if ms.same(whole_step(out, record), full) and size(out) < size(step) else step


def short(doc: dict) -> dict:
    """The container with every step written short."""
    record = ms.Model(doc["key"], doc).record

    new = mapped({**doc, "payload": set_shapes.short(doc["payload"])}, lambda step, _: short_step(step, record))
    assert ms.same(whole(new), whole(doc)), doc["key"]
    return new


# ------------------------------------------------------------------------------------------------------------------------------ the files
def step_lists(doc: dict) -> list[tuple[int, str, int]]:
    """The size, the place and the number of steps of every list of steps in a container."""
    out = []

    def go(node, place):
        if isinstance(node, dict):
            for k, v in node.items():
                if k == "steps" and isinstance(v, list) and any(isinstance(s, dict) and "handler" in s for s in v):
                    out.append((size(v), place, len(v)))
                go(v, f"{place}/{k}")
        elif isinstance(node, list):
            for i, v in enumerate(node):
                go(v, f"{place}/{i}")
    go(doc["payload"], "")
    return out


def main() -> int:
    import convert as cv
    import readable as rd
    import shorten
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--write", nargs="*", metavar="module")
    ap.add_argument("--check", action="store_true")
    ap.add_argument("--largest", type=int, metavar="count")
    a = ap.parse_args()
    sys.stdout.reconfigure(encoding="utf-8")
    base, docs = cv.ROOT / cv.DEFS, rd.files()
    if a.largest:
        for values, key, place, count in sorted(((v, d["key"], p, n) for d in docs.values() for v, p, n in step_lists(d)), reverse=True)[:a.largest]:
            print(f"{values:5} {key} {place} ({count} steps)")
        return 0
    of, long, before, after = shorten.modules(docs), [], 0, 0
    for path, doc in sorted(docs.items()):
        if a.write and of[path] not in a.write:
            continue
        new = short(doc)
        before, after = before + size(doc["payload"]), after + size(new["payload"])
        if new != doc:
            long.append(path)
            if a.write is not None:
                (base / path).write_text(rd.as_before((base / path).read_text(encoding="utf-8-sig"), new), encoding="utf-8", newline="\n")
    print(f"{len(long)} containers with a step that can be shorter: {before} -> {after} values", *(f"NOT SHORT {p}" for p in long if a.check), sep="\n")
    return 1 if a.check and long else 0


if __name__ == "__main__":
    sys.exit(main())
