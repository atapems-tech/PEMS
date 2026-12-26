#!/usr/bin/env python3
"""SCRUM-1420: writes models whose fields still stand under the `name` of a record type with the slugs of a model, and proves that their pages and forms stay as they were.

    python tools/unify/slugs.py --convert supply.guarantee supply.code     # these models, and the seeds of their rows in the modules
    python tools/unify/slugs.py --left                                     # the models still to do, by module

What people and other definitions use keeps its old name: the record type (`legacy.recordType`), the addresses, the permissions and the columns of a list (`as`, so saved views and links keep working).
A model with a section or a property this script does not know is refused with its place; add the case here, do not edit the model by hand. Standard library only.
"""
from __future__ import annotations

import argparse
import re
import sys
from collections import Counter

import convert as cv
import model_sections as ms
import readable as rd

SYSTEM = {"id": "id", "recordKey": "record-key", "isActive": "is-active", "createdAt": "created-at", "createdBy": "created-by", "updatedAt": "updated-at", "updatedBy": "updated-by"}
DROPPED = {"searchable", "sortable", "workflow"}   # a list says its own search and sort; the model names its flow
KNOWN = {"model", "menu", "fields", "access", "list", "form", "detail", "views", "defaults", "sources", "actions"}
DERIVED_OFF = ["create", "edit", "delete", "export", "toggle", "transition"]   # the model keeps the pages it had; none is added
EXPRESSION = re.compile(r"\b(values|row|settings)\.([A-Za-z_]\w*)")
TEMPLATE = re.compile(r"\{(\w+)\}")


class Unknown(Exception):
    pass


def kebab(name: str) -> str:
    return re.sub(r"(?<=[a-z0-9])(?=[A-Z])", "-", name).lower()


def slugs_of(fields: list[dict]) -> dict[str, str]:
    """The slug of each field: its name in small letters with dashes; a lookup drops its last word Id when that name is free."""
    out, taken = {}, {kebab(f["name"]) for f in fields} | set(SYSTEM.values())
    for f in fields:
        slug = kebab(f["name"])
        short = slug[:-3] if f["type"] == "lookup" and slug.endswith("-id") else slug
        out[f["name"]] = short if short == slug or short not in taken else slug
        taken.add(out[f["name"]])
    return out


class Names:
    """The new names of the models being converted: each record type its model, each of its fields its slug."""

    def __init__(self, docs: list[dict]):
        held = {d["payload"]["model"]["origin"]["key"]: d for d in docs}
        self.model = {record: d["key"] for record, d in held.items()}
        self.fields = {record: d["payload"]["fields"] for record, d in held.items()}
        self.defaults = {record: d["payload"].get("defaults") or {} for record, d in held.items()}
        self.slugs = {record: slugs_of(fields) for record, fields in self.fields.items()}
        self.profiles: dict[tuple[str, str], str] = {}   # (record type, file field): the upload profile its form names

    def field(self, record: str, name: str) -> str:
        """A field of `record`; the fields of any other type keep their names."""
        if record not in self.slugs:
            return name
        found = (SYSTEM | self.slugs[record]).get(name)
        if found is None:
            raise Unknown(f"{record}: '{name}' is not a field")
        return found

    def expression(self, text: str, record: str, settings: str | None = None) -> str:
        def one(m):
            name = self.field((settings or "") if m[1] == "settings" else record, m[2])
            return f"{m[1]}['{name}']" if "-" in name else f"{m[1]}.{name}"
        return EXPRESSION.sub(one, text)

    def template(self, text: str, record: str) -> str:
        return TEMPLATE.sub(lambda m: "{" + self.field(record, m[1]) + "}", text)


def only(node: dict, known: set[str], at: str) -> None:
    if more := set(node) - known:
        raise Unknown(f"{at}: {sorted(more)}")


# ------------------------------------------------------------------------------------------------------------------------------ the parts
def field(n: Names, record: str, f: dict, twins: dict, defaults: dict) -> dict:
    out = {}
    for k, v in f.items():
        if k in DROPPED:
            continue
        if k == "name":
            out["slug"] = n.field(record, v)
        elif k == "target":
            out[k] = n.model.get(v, v)
        elif k == "compute":
            out["formula"] = n.expression(v, record, (f.get("settings") or {}).get("recordType"))
        elif k == "settings":
            only(v, {"recordType", "upTo", "of"}, f"{record}.{f['name']}.settings")
            out[k] = {**v, "recordType": n.model.get(v["recordType"], v["recordType"])} | ({"upTo": n.field(v["recordType"], v["upTo"]), "of": n.field(record, v["of"])} if "upTo" in v else {})
        elif k == "rollup":
            only(v, {"recordType", "parent", "measure", "field"}, f"{record}.{f['name']}.rollup")
            out[k] = {**v, "recordType": n.model.get(v["recordType"], v["recordType"])} | {p: n.field(v["recordType"], v[p]) for p in ("parent", "field") if p in v}
        elif k in {"type", "title", "maxLength", "multiline", "required", "unique", "numbering", "min", "max", "precision", "scale", "default"}:
            out[k] = v
        else:
            raise Unknown(f"{record}.{f['name']}: {k}")
    if f["name"] in twins:
        out["twin"] = n.field(record, twins[f["name"]])
    if f["name"] in defaults:
        out["default"] = defaults[f["name"]]
    return out


def signed(n: Names, record: str, name: str) -> str:
    return "-" + n.field(record, name[1:]) if name.startswith("-") else n.field(record, name)


def asked(n: Names, own: str, p: dict, at: str) -> dict:
    """The parameters of a source over the rows of a converted model: its fields by slug, and `as` for every name the pages know."""
    record = p.get("recordType", own)
    if record not in n.slugs:
        return p
    slugs, out, shown = n.slugs[record], {}, None
    for k, v in p.items():
        if k == "recordType":
            out[k] = n.model[v]
        elif k == "fields":
            out[k], shown = [n.field(record, x) for x in v], v
        elif k == "search":
            out[k] = [n.field(record, x) for x in v]
        elif k == "sort":
            out[k] = [signed(n, record, x) for x in v]
        elif k == "lookups":
            out[k] = {name: lookup(n, record, path) for name, path in v.items()} if isinstance(v, dict) else [
                x | dict(zip(("field", "label"), lookup(n, record, f"{x['field']}.{x['label']}").split(".", 1))) for x in v]
        elif k == "where":
            out[k] = {n.field(record, x): c for x, c in v.items()}
        elif k == "measures":
            out[k] = [m | ({"field": n.field(record, m["field"])} if "field" in m else {}) for m in v]
        elif k == "groupBy":
            out[k], shown = n.field(record, v), [v]
        elif k == "value":
            out[k] = n.field(record, v)
        else:
            raise Unknown(f"{at}: {k}")
    provider = p.get("provider")
    if shown is None and "measures" not in p and "value" not in p:
        shown = [*slugs, "isActive"]
    renamed = {x: n.field(record, x) for x in shown or [] if n.field(record, x) != x}
    if set(out.get("fields") or []) == {*slugs.values(), "is-active"}:
        out.pop("fields")   # every field: what a source gives when it says nothing
    return out | ({"as": renamed} if renamed else {})


def lookup(n: Names, record: str, path: str) -> str:
    name, label = path.split(".", 1)
    target = next((f["target"] for f in n.fields[record] if f["name"] == name), "")
    return n.field(record, name) + "." + (n.field(target, label) if target in n.slugs else label)


def source(n: Names, own: str, entry: dict, at: str) -> dict:
    """An entry `rows` or `reads` of a page: its parameters stand beside its own properties."""
    held = {k: v for k, v in entry.items() if k in ms.SOURCE_OWN}
    rows = asked(n, own, {k: v for k, v in entry.items() if k not in ms.SOURCE_OWN}, at) if entry.get("provider", "record").startswith("record") else {k: v for k, v in entry.items() if k not in held}
    return held | rows


def saved(n: Names, own: str, save: dict, page: str | None, title: dict, at: str) -> dict:
    """What a save says besides the convention of its key (ActionConventions.cs): the same create with its files, without what the fields and the form already say."""
    steps = save.get("steps")
    if steps is None:
        return save
    create = [s for s in steps if s["handler"] == "record.create"]
    if len(create) != 1 or any(s["handler"] not in ("record.create", "file.upload") for s in steps) or create[0]["parameters"].get("recordType") != own:
        raise Unknown(f"{at}: the steps")
    only(create[0]["parameters"], {"recordType", "map", "required", "defaults"}, at)
    required = {f["name"] for f in n.fields[own] if f.get("required")}
    for name, value in (create[0]["parameters"].get("defaults") or {}).items():
        if n.defaults[own].get(name) != value:
            raise Unknown(f"{at}: the default of {name}")
    if not set(create[0]["parameters"].get("required") or []) <= required:
        raise Unknown(f"{at}: required")
    for s in steps:
        if s["handler"] == "file.upload":
            only(s["parameters"], {"field", "profile", "folder", "required"}, at)
            if s["parameters"].get("profile", "attachment") != "attachment":
                n.profiles[(own, s["parameters"]["field"])] = s["parameters"]["profile"]
    out = {k: v for k, v in save.items() if k != "steps"}
    convention = {"success": {"en": title["en"] + " saved.", "fa": title["fa"] + " ثبت شد."}, "redirect": page}
    out = {k: v for k, v in out.items() if k not in convention or not ms.same(v, convention[k])}
    return {} if set(out) <= {"description"} else out


IMPORT = {"identityKey": list, "required": list, "parentField": str, "contextMap": dict, "columns": "values", "normalizers": "keys", "defaults": "keys", "previewTitle": "text", "previewSubtitle": "text"}


def staged(n: Names, own: str, p: dict) -> dict:
    """The parameters of record.import.*: which column of the file goes to which field."""
    def one(k, v):
        rule = IMPORT.get(k)
        return ([n.field(own, x) for x in v] if rule is list else n.field(own, v) if rule is str else {n.field(own, a): n.field(own, b) for a, b in v.items()} if rule is dict
                else {a: n.field(own, b) for a, b in v.items()} if rule == "values" else {n.field(own, a): b for a, b in v.items()} if rule == "keys" else n.template(v, own) if rule == "text" else v)
    return {k: one(k, v) for k, v in p.items()}


def form(n: Names, own: str, e: dict, page: str | None, title: dict, at: str) -> dict:
    names = SYSTEM | n.slugs[own]

    def line(f):
        return names.get(f, f) if isinstance(f, str) else {**f, "name": names.get(f["name"], f["name"])}
    out = {}
    for k, v in e.items():
        if k in ms.MODES and isinstance(v, dict):
            v = {**v, **({"fields": {names.get(x, x): y for x, y in v["fields"].items()}} if "fields" in v else {})}
            if "save" in v and not (save := saved(n, own, v["save"], page, title, f"{at}.{k}")):
                v.pop("save")
            elif "save" in v:
                v["save"] = save
        elif k == "save" and v.get("handler", "").startswith("record.import."):
            v = {**v, "parameters": staged(n, own, v["parameters"])}
        elif k == "fields":
            v = [line(f) for f in v]
        elif k in ("save", "reads", "actions", "rules"):
            raise Unknown(f"{at}: {k}")
        out[k] = v
    return out


def convert(n: Names, doc: dict, flows: dict[str, str]) -> dict:
    """The model with slugs. The order of its sections and lines stays."""
    old, head = doc["payload"], doc["payload"]["model"]
    own = head["origin"]["key"]
    only(old, KNOWN, own)
    only(head, {"module", "slug", "titleField", "legacy", "origin"}, own + ".model")
    names, page = n.slugs[own], (old.get("list") or {}).get("page")
    twins = {f["name"]: f["name"] + "Fa" for f in old["fields"] if f["type"] == "text" and f["name"] + "Fa" in names}
    p = dict(old)
    p["form"] = {k: form(n, own, e, page, doc["title"], f"{own}.form.{k}") for k, e in (old.get("form") or {}).items()}
    for section in ms.PAGES:
        if section in old:
            p[section] = {k: {**e, "rows": source(n, own, e["rows"], f"{own}.{section}.{k}")} if isinstance(e, dict) and "rows" in e else e for k, e in old[section].items()}
            for k, e in old[section].items():
                if isinstance(e, dict) and ("reads" in e or "actions" in e or "record" in e):
                    raise Unknown(f"{own}.{section}.{k}: reads, actions or record")
    if "sources" in old:
        p["sources"] = {k: {**s, "payload": {**s["payload"], "parameters": asked(n, own, s["payload"].get("parameters") or {}, f"{own}.sources.{k}")}} for k, s in old["sources"].items()}
    if old.get("actions"):
        raise Unknown(f"{own}: actions")
    p.pop("defaults", None)
    p["fields"] = [field(n, own, f, twins, old.get("defaults") or {}) for f in old["fields"]]
    for (record, name), profile in n.profiles.items():
        if record == own:
            next(f for f in p["fields"] if f["slug"] == names[name])["profile"] = profile
    access = dict(old.get("access") or {})
    only(access, {"permissions"}, own + ".access")
    access["derivedOff"] = DERIVED_OFF
    p["access"] = access
    flow = {"workflow": flows[doc["key"]]} if doc["key"] in flows else {}
    renamed = {a: b for a, b in names.items() if a != b}
    props = ["titleField", "fields", *flow, "legacy", "permissions", "derivedOff", *(["listPage"] if page else [])]
    p["model"] = {"module": head["module"], "slug": head["slug"], **({"titleField": names[head["titleField"]]} if "titleField" in head else {}), **flow,
                  "legacy": {**head["legacy"], **({"columns": renamed} if renamed else {})}, "origin": {"kind": "model", "key": doc["key"], "props": props}}
    return {**doc, "payload": {k: p[k] for k in old if k in p}}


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
            out[k] = n.model[record] if k == "recordType" else [{**r, "values": {n.field(record, a): b for a, b in r["values"].items()}} for r in v] if k == "rows" else v
            if k == "recordType":
                out["keyField"] = "record-key"
        return out
    return {k: seeds(n, v) for k, v in node.items()}


# ------------------------------------------------------------------------------------------------------------------------------ the proof
def proof(n: Names, before: dict, after: dict) -> list[str]:
    """The pages of the model as they were, the forms as they were but for the names of their fields, and every name a source gave."""
    own = before["payload"]["model"]["origin"]["key"]
    names, wrong = SYSTEM | n.slugs[own], []
    was, now = ({(d["kind"], d["key"]): d["payload"] for d in cv.unpack(x) if d["kind"] in ("page", "form", "data-source")} for x in (before, after))
    for at in sorted({*was, *now}):
        a, b = was.get(at), now.get(at)
        if a is None or b is None:
            wrong.append(f"{at}: {'new' if a is None else 'gone'}")
        elif at[0] == "data-source":
            if missing := given(a) - given(b):
                wrong.append(f"{at}: no longer gives {sorted(missing)}")
        elif at[0] == "form":
            def renamed(p):
                return {**p, "fields": [{**f, "name": names.get(f["name"], f["name"]), **({"optionsFrom": options(n, f["optionsFrom"])} if "optionsFrom" in f else {})} for f in p["fields"]],
                        **({"modes": {m: {**x, **({"fields": {names.get(k, k): v for k, v in x["fields"].items()}} if "fields" in x else {})} for m, x in p["modes"].items()}} if "modes" in p else {})}
            if not ms.same(renamed(a), b):
                wrong.append(f"{at}: the form")
        elif not ms.same(a, b):
            wrong.append(f"{at}: the page")
    return wrong


def options(n: Names, key: str) -> str:
    """The derived choices of a record type, as the derived choices of its model."""
    return n.model[key[:-8]] + ".options" if key.endswith("-options") and key[:-8] in n.model else key


def given(payload: dict) -> set[str]:
    p = payload.get("parameters") or {}
    group = p.get("groupBy")
    return {*(p.get("fields") or []), *ms.names_of(p), *(m["name"] for m in p.get("measures") or []), *([group] if isinstance(group, str) else [])}


def old_style(docs: dict[str, dict]) -> dict[str, str]:
    return {d["key"]: path for path, d in docs.items() if d["kind"] == "model" and "name" in (d["payload"].get("fields") or [{}])[0]}


def run(keys: list[str]) -> int:
    docs, base = rd.load(), cv.ROOT / cv.DEFS
    left = old_style(docs)
    if wrong := [k for k in keys if k not in left]:
        raise SystemExit(f"not a model with fields by name: {wrong}")
    chosen = {k: docs[left[k]] for k in keys}
    n = Names(list(chosen.values()))
    flows = {d["key"]: d["payload"]["flow"]["slug"] for d in docs.values() if d["kind"] == "flow" and "of" not in d["payload"]["flow"]}
    new = {left[k]: convert(n, d, flows) for k, d in chosen.items()}
    if wrong := [f"{k}: {w}" for k in keys for w in proof(n, chosen[k], new[left[k]])]:
        raise SystemExit("\n".join(wrong))
    for path, doc in docs.items():
        if doc["kind"] == "module" and not ms.same(changed := seeds(n, doc), doc):
            new[path] = changed
    outside = {path: cv.json.dumps(d) for path, d in {**docs, **new}.items()}
    for record in n.model:
        for path, text in outside.items():
            if re.search(rf'"(recordType|target|model)": "{record}"', text) and not (path in new and docs[path]["kind"] == "model") and '"legacy": {"recordType": "%s"' % record not in text:
                print(f"STILL NAMED {record} in {path}")
    for path, doc in new.items():
        room = 170 if doc["kind"] == "model" else 0
        (base / path).write_text(text_of(doc, (base / path).read_text(encoding="utf-8-sig"), room), encoding="utf-8", newline="\r\n")
    print(f"{len(keys)} models with slugs, {len(new) - len(keys)} modules with seeds")
    return 0


def text_of(doc: dict, before: str, room: int) -> str:
    return (rd.written(doc) if room else cv.json.dumps(doc, ensure_ascii=False, indent=2)) + ("\n" if before.endswith("\n") else "")


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--convert", nargs="+", metavar="model")
    ap.add_argument("--left", action="store_true")
    a = ap.parse_args()
    sys.stdout.reconfigure(encoding="utf-8")
    if a.convert:
        return run(a.convert)
    for module, count in sorted(Counter(k.split(".")[0] for k in old_style(rd.load())).items()):
        print(count, module)
    return 0


if __name__ == "__main__":
    sys.exit(main())
