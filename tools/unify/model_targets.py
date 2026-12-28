#!/usr/bin/env python3
"""A lookup names the model it points to, and the fields of that model, where an older definition names a table and its columns (the same words as
PEMS.Application/Definitions/OldTargets.cs).

    python tools/unify/model_targets.py --check    # 1 when a definition still names a table
    python tools/unify/model_targets.py --write    # writes them as models

`"target": "entity:Equipment", "targetLabel": "TagNumber"` becomes `"target": "assets.equipment", "targetLabel": "tag-number"`, and a list that shows
`equipment.TagNumber` shows
`equipment.tag-number`. Which model and which field: PEMS.Application/Definitions/old-targets.json. Standard library only.
"""
from __future__ import annotations

import argparse
import json
import re
import sys

import convert as cv

OLD = "entity:"
# the words of the tables without a model are left as they are
OLD_TARGETS = cv.ROOT / "PEMS.Application/Definitions/old-targets.json"
MAP = {word: words for word, words in json.loads(OLD_TARGETS.read_text(encoding="utf-8")).items() if "model" in words}
WORD = re.compile(r"(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])")
PART = re.compile(r"\{([^{}]*)\}")
# lookup.Column or lookup.{A} {B} in a text that names fields; the lookup is a field, so it starts with a small letter
PATH = re.compile(r"(?<![\w.'])(?<![\w.]-)([a-z][a-z0-9\-]*)\.([A-Z][A-Za-z0-9]*)(?:\.([A-Z][A-Za-z0-9]*))?(?![\w\-])")
TEXTS = ("sort", "search", "fields", "subLabel", "text", "label", "pattern", "require", "numbering", "defaultSort", "order", "title")


def slug(entity: str, name: str) -> str:
    """The field of the model over the table for a column; `EmployeeId.Position` is a field of the row that one points to."""
    first, _, then = name.partition(".")
    own = MAP.get(entity, {}).get("fields", {}).get(first) or WORD.sub("-", first[:-2] if first.endswith("Id") and len(first) > 2 else first).lower()
    return f"{own}.{slug(first.removesuffix('Id'), then)}" if then else own


def label(entity: str | None, text):
    if isinstance(text, dict):
        return {k: label(entity, v) for k, v in text.items()}
    if not isinstance(text, str):
        return text
    return PART.sub(lambda m: "{" + slug(entity, m[1]) + "}", text) if "{" in text else slug(entity, text) if text[:1].isupper() else text


class Targets:
    """The table each lookup field of each model points to, as the definitions say it before they are converted."""

    def __init__(self, docs: dict[str, dict]):
        self.of: dict[str, dict[str, str]] = {}
        self.points: dict[str, dict[str, str]] = {}
        everywhere: dict[str, set[str]] = {}
        for doc in docs.values():
            if doc["kind"] != "model":
                continue
            own, points = self.of.setdefault(doc["key"], {}), self.points.setdefault(doc["key"], {})
            for field in doc["payload"].get("fields") or []:
                if not isinstance(field, dict) or not isinstance(field.get("target"), str):
                    continue
                name = field.get("slug") or field.get("name")
                points[name] = field["target"]
                if field["target"].startswith(OLD):
                    own[name] = field["target"][len(OLD):]
                    everywhere.setdefault(name, set()).add(own[name])
        self.any = {name: next(iter(found)) for name, found in everywhere.items() if len(found) == 1}
        self.models = {entity: words["model"] for entity, words in MAP.items()}

    def entity(self, model: str | None, field: str | None) -> str | None:
        """The table a field points to: the model's own field, else the only table a field of this name points to anywhere."""
        if not field:
            return None
        return self.of[model].get(field) if model in self.of and field in self.points[model] else self.any.get(field)

    def beyond(self, model: str | None, field: str | None, then: str) -> str | None:
        """The table a field of the row a lookup points to names (`post.team.Name`)."""
        target = self.points.get(model or "", {}).get(field or "")
        return self.entity(target, then) if target else None


def whole(doc: dict, targets: Targets) -> dict:
    return {**doc, "payload": Walk(targets).node(doc["payload"], doc["key"] if doc["kind"] == "model" else None, ())}


class Walk:
    def __init__(self, targets: Targets):
        self.t = targets

    def node(self, node, model, path):
        if isinstance(node, list):
            return [self.node(n, model, path) for n in node]
        if isinstance(node, str):
            return self.text(node, model) if any(p in TEXTS for p in path[-2:]) else node
        if not isinstance(node, dict):
            return node
        if path[:1] == ("import",) or path[-1:] == ("import",):
            return node   # the mapping of an import names columns until it is read by the model too
        own = next((node[k] for k in ("recordType", "of") if isinstance(node.get(k), str) and node[k] in self.t.points), model)
        out = dict(node)
        if isinstance(node.get("target"), str) and node["target"].startswith(OLD):
            out = self.pointing(node, node["target"][len(OLD):])
        if path[-1:] == ("linkTexts",) and node.get("entity") in MAP:
            entity = node["entity"]
            out = {"model" if k == "entity" else k: MAP[entity]["model"] if k == "entity" else slug(entity, v) if k in ("label", "second", "active") else v
                for k, v in node.items()}
        if path[-1:] == ("follows",) and node.get("entity") in MAP and isinstance(node.get("values"), dict):   # the lookup says which model
            values = {k: label(node["entity"], v) if isinstance(v, str) and "{" in v else v for k, v in node["values"].items()}
            out = {k: values if k == "values" else v for k, v in node.items() if k != "entity"}
        made = {}
        for key, value in out.items():
            at = path + (key,)
            if key == "lookups" and isinstance(value, (list, dict)):
                made[key] = self.lookups(value, own)
            elif key == "require" and isinstance(value, dict):
                made[key] = {self.text(k, own): v for k, v in value.items()}
            else:
                made[key] = self.node(value, own, at)
        return made

    def pointing(self, node: dict, entity: str) -> dict:
        out = {**node, "target": MAP[entity]["model"]}
        if "targetLabel" in node:
            out["targetLabel"] = label(entity, node["targetLabel"])
        if isinstance(node.get("label"), (str, dict)) and "field" not in node:
            out["label"] = label(entity, node["label"])
        if isinstance(node.get("mustExist"), dict) and isinstance(node["mustExist"].get("where"), dict):
            out["mustExist"] = {**node["mustExist"], "where": {slug(entity, k): v for k, v in node["mustExist"]["where"].items()}}
        if isinstance(node.get("typed"), dict):
            out["typed"] = {**node["typed"], "by": [label(entity, b) for b in node["typed"].get("by") or []]}
        return out

    def lookups(self, given, model):
        if isinstance(given, list):
            named: dict[str, str] = {}
            return [self.lookup(l, model, named, l.get("name")) if isinstance(l, dict) else l for l in given]
        named = {}
        return {name: self.lookup(l, model, named, name) for name, l in given.items()}

    def lookup(self, given, model, named: dict, name):
        """`named`: the table of the ids an earlier lookup of the list gave (`from`)."""
        if isinstance(given, str):
            field, _, shown = given.partition(".")
            entity = self.t.entity(model, field)
            return f"{field}.{label(entity, shown)}" if shown else given
        if not isinstance(given, dict):
            return given
        field, target = given.get("field"), given.get("target")
        entity = target[len(OLD):] if isinstance(target, str) and target.startswith(OLD) else None
        if entity is None and target is None:
            entity = self.t.entity(model, field) if field else named.get(given.get("from"))
        if entity is None and isinstance(target, str):
            entity = next((e for e, m in self.t.models.items() if m == target and self.old(given)), None)
        out = dict(given)   # a lookup of an unknown table (`via`) names its label by the same rule
        if isinstance(target, str) and target.startswith(OLD):
            out["target"] = MAP[entity]["model"]
        if "label" in given:
            out["label"] = label(entity, given["label"])
        if isinstance(given.get("columns"), dict):
            for shown, column in given["columns"].items():
                if isinstance(column, str) and column.endswith("Id") and column[:-2] in MAP:
                    named[shown] = column[:-2]
            out["columns"] = {k: slug(entity, v) if isinstance(v, str) and v[:1].isupper() else v for k, v in given["columns"].items()}
        return out

    @staticmethod
    def old(lookup: dict) -> bool:
        words = json.dumps([lookup.get("label"), lookup.get("columns")])
        return re.search(r'(?:"|\{)[A-Z][A-Za-z]*(?:"|\})', words) is not None

    def text(self, text: str, model) -> str:
        def one(found: re.Match) -> str:
            field, name, then = found[1], found[2], found[3]
            entity = self.t.entity(model, field)
            if entity is None:
                return found[0]
            if then is None:
                return f"{field}.{slug(entity, name)}"
            return f"{field}.{slug(entity, name + 'Id')}.{slug(name if name in MAP else name.removesuffix('Id'), then)}"

        def two(found: re.Match) -> str:
            entity = self.t.beyond(model, found[1], found[2])
            return f"{found[1]}.{found[2]}.{slug(entity, found[3])}" if entity else found[0]

        text = re.sub(r"(?<![\w.'])(?<![\w.]-)([a-z][a-z0-9\-]*)\.([a-z][a-z0-9\-]*)\.([A-Z][A-Za-z0-9]*)(?![\w\-.])", two, text)
        return PATH.sub(one, text)


def main() -> int:
    import readable as rd
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--write", action="store_true")
    parser.add_argument("--check", action="store_true")
    given = parser.parse_args()
    docs = rd.files()
    targets, changed = Targets(docs), 0
    for path, doc in docs.items():
        made = whole(doc, targets)
        if made == doc:
            continue
        changed += 1
        if given.write:
            file = cv.ROOT / cv.DEFS / path
            file.write_text(rd.as_before(file.read_text(encoding="utf-8-sig"), made), encoding="utf-8", newline="\n")
    print(f"{changed} definitions {'written' if given.write else 'name a table'}")
    return 1 if changed and given.check else 0


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    sys.exit(main())
