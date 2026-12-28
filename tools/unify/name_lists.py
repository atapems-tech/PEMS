#!/usr/bin/env python3
"""A list of names in place of an object whose names only repeat each other, the same rules as PEMS.Application/Definitions/ModelFieldLines.cs.

    python tools/unify/name_lists.py [module ...] --write     # writes the names of the containers short (of every module when none is named)
    python tools/unify/name_lists.py --check                 # answers 1 when a container could be shorter

- `"fields": ["issueDate"]` of a source reads the field `issue-date` as `issueDate`, without a line in `as`; a source that lists
  no fields names them in `"as": ["issueDate"]`;
- `"map": ["issueDate", "title"]` of a write fills `issue-date` and `title`; an object in the list holds the names that say something else;
- `"columns": ["code", { "itemName": "name" }]` of a join or a union takes the column `code` under its own name;
- `legacy.columns` of a converted model names only the old names that are not the camel case of the field (`adopted_columns.py`).

Each container is kept short only when it gives the same documents. Standard library only.
"""
from __future__ import annotations

import re
import sys

import model_sections as ms
from adopted_columns import short_legacy

FEW = 2   # one name beside an object is no shorter than the object


def short_source(m: ms.Model, asked: dict) -> dict:
    """What a source reads, with the second names that are the camel case of a field in its `fields`."""
    second, fields = asked.get("as"), asked.get("fields")
    if isinstance(second, dict) and isinstance(fields, list):
        record = asked.get("recordType", m.record)
        read, named = {f.get("name") if isinstance(f, dict) else f for f in fields}, {}
        for name, slug in second.items():
            if isinstance(slug, str) and slug in read and slug not in named and name != slug == m.slug_of(name, record):
                named[slug] = name
        rest = {n: s for n, s in second.items() if named.get(s) != n}
        asked = {k: v for k, v in asked.items() if k != "as"} | ({"as": rest} if rest else {})
        asked["fields"] = [named.get(f, f) if isinstance(f, str) else {**f, "name": named[f["name"]]} if f.get("name") in named else f for f in fields]
    if isinstance(second, dict) and not isinstance(fields, list):
        asked = {**asked, "as": short_names(second, lambda n: m.slug_of(n, asked.get("recordType", m.record)))}
    if isinstance(asked.get("stages"), list):
        asked = {**asked, "stages": [short_columns(s) for s in asked["stages"]]}
    return asked


def short_columns(stage: dict) -> dict:
    return {kind: {**said, "columns": short_names(said["columns"], str)} if kind in ("join", "union") and isinstance(said.get("columns"), dict) else said
        for kind, said in stage.items()} if isinstance(stage, dict) else stage


def short_names(names: dict, stands_for) -> dict | list:
    """The names as a list, with those that say something else in one object at its end; the object itself when that is no shorter."""
    alone = [n for n, v in names.items() if v == stands_for(n)]
    rest = {n: v for n, v in names.items() if n not in alone}
    return [*alone, *([rest] if rest else [])] if len(alone) >= (FEW if rest else 1) and not like_text(rest) else names


def like_text(node) -> bool:
    """True for names that read as languages (`id`, `ok`): the check of the stored files takes such an object for a text, but under `map`, `values` and the like
    (FileDefinitionStore.cs: NotText)."""
    return isinstance(node, dict) and node != {} and all(re.fullmatch("[a-z]{2}(-[A-Za-z]{2})?", name) and isinstance(v, str) for name, v in node.items())


def short(doc: dict) -> dict:
    """The container with every list of names written short; a shared piece that is used on rows of several models stays as it is."""
    import shorten
    for new in (written(doc, True), written(doc, False)):
        if new == doc or shorten.same_documents(doc, new):
            return new
    raise AssertionError(doc["key"])


def written(doc: dict, shared: bool) -> dict:
    m = ms.Model(doc["key"], doc)
    sources = {id(s.get("parameters", s)) for s in ms.written_sources(doc["payload"]).values()
               if "use" not in s and ms.provider_of(s) in ("record", "record-aggregate", "rows-pipeline")}
    if shared:
        sources |= {id(p) for p in (doc["payload"].get("shared") or {}).values() if isinstance(p, dict) and "use" not in p}

    def go(node, place):
        if isinstance(node, list):
            return [go(x, place) for x in node]
        if not isinstance(node, dict):
            return node
        step = place == "steps" and isinstance(node.get("handler"), str)
        out = dict(node) if step else {k: go(v, k) for k, v in node.items()}   # the steps inside a step are not written out
        if id(node) in sources:
            out = short_source(m, out)
        write = node.get("parameters") if isinstance(node.get("parameters"), dict) else node
        if (str(node.get("handler")).startswith("record.") or place == "save") and isinstance(write.get("map"), dict):
            names = short_names(write["map"], lambda n: m.slug_of(n, write.get("recordType", m.record)))
            out = {**out, "parameters": {**out["parameters"], "map": names}} if write is not node else {**out, "map": names}
        return out
    return {**doc, "payload": short_legacy(go(doc["payload"], ""), doc["key"])}


if __name__ == "__main__":
    import shorten
    sys.exit(shorten.shape_files(short, "a list of names", __doc__))
