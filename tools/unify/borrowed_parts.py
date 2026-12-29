#!/usr/bin/env python3
"""What a model takes from another model of its module by naming it, the same rules as PEMS.Web/Definitions/BorrowedModelParts.cs.

    python tools/unify/borrowed_parts.py --write [module ...]    # writes the access and the choices that another model of the module says already as its name
    python tools/unify/borrowed_parts.py --list  [module ...]    # shows which models have the same access or choices, and changes nothing

- `"access": { "of": "shop.order" }`: rows, rights, gates and conditions of that model; what stands beside it comes before them;
- `"choices": "shop.order.priority"`: the choices of that field; of a status field the statuses of its flow, each with the word the table keeps.
  `"choices": "used"` names no field: the words the rows hold today.

Same words do not always mean the same thing, so `--write` takes only the modules it is given. Standard library only.
"""
from __future__ import annotations

import argparse
import json
import sys

from section_words import as_state

OF, CHOICES, USED, DERIVED = "of", "choices", "used", ("derived", "derivedOff")
ACCESS = ("rowAccess", "rights", "everyone", *DERIVED, "permissions", "gates", "conditions")
CLOSED = {"default": "none", "rules": []}


def fields_of(doc: dict | None) -> list[dict]:
    fields = (doc or {}).get("payload", {}).get("fields")
    return [f for f in fields if isinstance(f, dict)] if isinstance(fields, list) else []


def named(field: dict) -> str | None:
    return field[CHOICES] if isinstance(field.get(CHOICES), str) and field[CHOICES] != USED else None


def choices_of(models: dict[str, dict], flows: dict[str, dict], asked: str) -> list | None:
    model, _, slug = asked.rpartition(".")
    field = next((f for f in fields_of(models.get(model)) if f.get("slug") == slug), {})
    if field.get("type") == "status" and CHOICES not in field:
        return statuses_of(models[model], flows.get(model), slug)
    return field[CHOICES] if isinstance(field.get(CHOICES), list) else None


def statuses_of(model: dict, flow: dict | None, slug: str) -> list | None:
    column = (((model["payload"].get("storage") or {}).get("adopt") or {}).get("columns") or {}).get(slug)
    words = (column.get("values") if isinstance(column, dict) else None) or {}
    found: dict[str, dict] = {}
    for status in ((flow or {}).get("payload") or {}).get("statuses") or []:
        if isinstance(status, dict) and status.get("slug"):
            word = words.get(status["slug"], status["slug"])
            found.setdefault(word, {"slug": status["slug"], "value": word, "title": as_state(status).get("title")})
    return list(found.values()) or None


def whole(docs: dict[str, dict]) -> dict[str, dict]:
    """The containers, each model with the parts it takes written out."""
    models, flows = ({doc["key"]: doc for doc in docs.values() if doc["kind"] == kind} for kind in ("model", "flow"))
    return {path: whole_model(doc, models, flows) if doc["kind"] == "model" else doc for path, doc in docs.items()}


def whole_model(doc: dict, models: dict[str, dict], flows: dict[str, dict]) -> dict:
    payload = doc["payload"]
    access, owner = payload.get("access"), None
    if isinstance(access, dict) and isinstance(access.get(OF), str):
        owner, access = access[OF], {k: v for k, v in access.items() if k != OF}
    takes = any(map(named, fields_of(doc)))
    if owner is None and not takes:
        return doc
    payload = dict(payload)
    if takes:
        payload["fields"] = [{**f, CHOICES: choices_of(models, flows, named(f)) or f[CHOICES]} if isinstance(f, dict) and named(f) else f
            for f in payload["fields"]]
    if owner is not None:
        given = (models.get(owner) or {}).get("payload", {}).get("access") if owner in models else None
        if owner not in models or isinstance(given, dict) and OF in given:
            payload["access"] = {**{k: v for k, v in access.items() if k not in ACCESS}, "rowAccess": CLOSED}
        else:
            says = any(k in access for k in DERIVED)
            payload["access"] = access | {k: v for k, v in (given or {}).items() if k in ACCESS and k not in access and not (says and k in DERIVED)}
    return {**doc, "payload": payload}


def short(docs: dict[str, dict], modules: list[str]) -> dict[str, dict]:
    """The models of the modules with what an earlier model of the module says already as its name. The first by key that says it keeps it."""
    out, first = dict(docs), {}
    for path, doc in sorted(docs.items(), key=lambda d: d[1]["key"]):
        module = doc["key"].split(".")[0]
        if doc["kind"] != "model" or module not in modules:
            continue
        payload = dict(doc["payload"])
        access = payload.get("access")
        taken = {k: v for k, v in access.items() if k in ACCESS} if isinstance(access, dict) and OF not in access else {}
        if size(taken) > 4:
            owner = first.setdefault((module, "access", text(taken)), doc["key"])
            if owner != doc["key"]:
                payload["access"] = {OF: owner, **{k: v for k, v in access.items() if k not in ACCESS}}
        fields = []
        for field in fields_of(doc):
            choices = field.get(CHOICES)
            if isinstance(choices, list) and len(choices) > 2 and field.get("slug"):
                owner = first.setdefault((module, CHOICES, text(choices)), f"{doc['key']}.{field['slug']}")
                field = field if owner == f"{doc['key']}.{field['slug']}" else {**field, CHOICES: owner}
            fields.append(field)
        if isinstance(payload.get("fields"), list) and len(fields) == len(payload["fields"]):
            payload["fields"] = fields
        if payload != doc["payload"]:
            out[path] = {**doc, "payload": payload}
    return out


def text(node) -> str:
    return json.dumps(node, sort_keys=True, ensure_ascii=False)


def size(node) -> int:
    return 1 + sum(map(size, node.values() if isinstance(node, dict) else node)) if isinstance(node, (dict, list)) else 1


def main() -> int:
    import convert as cv
    import readable as rd
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("modules", nargs="*")
    parser.add_argument("--write", action="store_true")
    parser.add_argument("--list", action="store_true")
    given = parser.parse_args()
    docs = rd.files()
    made = short(docs, given.modules or sorted({d["key"].split(".")[0] for d in docs.values()} if given.list else []))
    if text(whole(made)) != text(whole(docs)):
        raise cv.ConvertError("the models would not say the same")
    changed = [path for path in docs if made[path] != docs[path]]
    for path in changed:
        payload = made[path]["payload"]
        print(path, (payload.get("access") or {}).get(OF, ""),
            *(f"{f['slug']} = {f[CHOICES]}" for f in fields_of(made[path]) if isinstance(f.get(CHOICES), str)))
        if given.write:
            file = cv.ROOT / cv.DEFS / path
            file.write_text(rd.as_before(file.read_text(encoding="utf-8-sig"), made[path]), encoding="utf-8", newline="\n")
    print(f"{len(changed)} models")
    return 0


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    sys.exit(main())
