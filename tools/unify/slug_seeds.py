"""The shipped rows of a model under its slugs, and the proof that a conversion changed nothing. Standard library only."""
from __future__ import annotations

import convert as cv
import model_sections as ms
from slug_names import Names, SYSTEM, only

def by_slug(n: Names, own: str, fields: list) -> list:
    """The lines of a record by the slugs of its fields."""
    names = n.slugs[own]
    return [names.get(f, f) if isinstance(f, str) else {**f, "key": names.get(f.get("key"), f.get("key"))} for f in fields]


def seeds(n: Names, node):
    """The lists of rows (reference data) of the converted models, under their slugs; the rows keep their keys (record-key)."""
    if isinstance(node, list):
        return [seeds(n, x) for x in node]
    if not isinstance(node, dict):
        return node
    if node.get("recordType") in n.slugs and isinstance(node.get("rows"), list) and "list" in node:
        record = node["recordType"]
        only(node, {"key", "list", "recordType", "owner", "sample", "rows"}, f"the seed {node['key']}")
        out = {}
        for k, v in node.items():
            out[k] = (n.model[record] if k == "recordType" else [{**r, "values": {n.field(record, a): b for a, b in r["values"].items()}} for r in v]
                if k == "rows" else v)
            if k == "recordType":
                out["keyField"] = "record-key"
        return out
    return {k: seeds(n, v) for k, v in node.items()}


# ------------------------------------------------------------------------------------------------------------------------------ the proof
def proof(n: Names, before: dict, after: dict) -> list[str]:
    """The pages of the model as they were, the forms as they were but for the names of their fields, and every name a source gave."""
    own = before["payload"]["model"]["origin"]["key"]
    names, wrong = SYSTEM | n.slugs[own], []
    was, now = ({(d["kind"], d["key"]): d["payload"] for d in cv.unpack(x) if d["kind"] in ("page", "form", "data-source", "action")} for x in (before, after))
    for at in sorted({*was, *now}):
        a, b = was.get(at), now.get(at)
        if at[0] == "action":
            # a create the convention of its key says
            if b is None and not at[1].endswith("-create") or a is None or b is not None and b.get("kind") != "convention" and set(a) != set(b):
                wrong.append(f"{at}: the action")
        elif a is None or b is None:
            wrong.append(f"{at}: {'new' if a is None else 'gone'}")
        elif at[0] == "data-source":
            # a source that names no field gives them all
            every = {*n.slugs[own].values()} if "fields" not in (b.get("parameters") or {}) and "fields" in (a.get("parameters") or {}) else set()
            if missing := given(a) - given(b) - every:
                wrong.append(f"{at}: no longer gives {sorted(missing)}")
        elif at[0] == "form":
            def renamed(p):
                return {**p, "fields": [{**f, "name": names.get(f["name"], f["name"]), **({"optionsFrom": options(n, own, f)} if "optionsFrom" in f else {}),
                                               **{k: n.expression(f[k], own) for k in ("visible", "readonlyWhen") if isinstance(f.get(k), str)}}
                                               for f in p["fields"]],
                        **({"modes": {m: {**x, **({"fields": {names.get(k, k): v for k, v in x["fields"].items()}} if "fields" in x else {})}
                        for m, x in p["modes"].items()}} if "modes" in p else {})}
            if not ms.same(renamed(a), b):
                wrong.append(f"{at}: the form")
        elif not ms.same(*({**x, **({"regions": ms.shown_parts(x["regions"], lambda fields: by_slug(n, own, fields))} if "regions" in x else {})}
                for x in (a, b))):
            wrong.append(f"{at}: the page")
    return wrong


def options(n: Names, own: str, f: dict) -> str:
    """The derived choices of the record type a lookup points to, as the derived choices of its model; choices that are written out stay."""
    key = f["optionsFrom"]
    return n.model[key[:-8]] + ".options" if key not in n.stored and key == n.target(own, f["name"]) + "-options" and key[:-8] in n.model else key


def given(payload: dict) -> set[str]:
    p = payload.get("parameters") or {}
    group = p.get("groupBy")
    return {*(p.get("fields") or []), *ms.names_of(p), *(m["name"] for m in p.get("measures") or []), *([group] if isinstance(group, str) else group or [])}
