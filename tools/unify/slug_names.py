"""The names of the fields of old record types and the slugs that take their place. Standard library only."""
from __future__ import annotations

import re

SYSTEM = {"id": "id", "recordKey": "record-key", "isActive": "is-active", "createdAt": "created-at", "createdAtUtc": "created-at", "createdBy": "created-by",
    "updatedAt": "updated-at", "updatedAtUtc": "updated-at", "updatedBy": "updated-by"}
DROPPED = {"searchable", "sortable", "workflow"}   # a list says its own search and sort; the model names its flow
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
        short = slug[:-3] if f.get("type") == "lookup" and slug.endswith("-id") else slug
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
        self.unique = {record: (d["payload"].get("rules") or {}).get("unique") or [] for record, d in held.items()}
        self.stored = {key for d in docs for key in d["payload"].get("sources") or {}}   # the sources written out, so not the derived ones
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

    def key(self, record: str) -> str:
        return self.model.get(record, record)

    def target(self, record: str, name: str) -> str:
        return next((f.get("target", "") for f in self.fields.get(record, []) if f["name"] == name), "")

    def where(self, where: dict, record: str) -> dict:
        """A fixed filter: its fields; a group, a path or another model is not known here."""
        if odd := [x for x in where if not re.fullmatch(r"\w+", x) or x in ("exists", "notExists")]:
            raise Unknown(f"{record}: where {odd}")
        return {self.field(record, x): c for x, c in where.items()}

    def unique_rules(self, rules: list[dict], record: str) -> list[dict]:
        for r in rules:
            only(r, {"fields", "message", "ignoreEmpty"}, record + ": a unique rule")
        return [{**r, "fields": [self.field(record, x) for x in r["fields"]]} for r in rules]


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
            out["formula"] = n.expression(v, record, f["settings"] if isinstance(f.get("settings"), str) else (f.get("settings") or {}).get("recordType"))
        elif k == "settings" and isinstance(v, str):
            out[k] = n.key(v)
        elif k == "settings":
            only(v, {"recordType", "upTo", "of"}, f"{record}.{f['name']}.settings")
            out[k] = ({**v, "recordType": n.model.get(v["recordType"], v["recordType"])}
                | ({"upTo": n.field(v["recordType"], v["upTo"]), "of": n.field(record, v["of"])} if "upTo" in v else {}))
        elif k == "rollup":
            only(v, {"recordType", "parent", "measure", "field", "where", "order"}, f"{record}.{f['name']}.rollup")
            child = v["recordType"]
            out[k] = ({**v, "recordType": n.key(child)} | {p: n.field(child, v[p]) for p in ("parent", "field", "order") if p in v}
                | ({"where": n.where(v["where"], child)} if "where" in v else {}))
        elif k in {"type", "title", "maxLength", "multiline", "required", "unique", "numbering", "min", "max", "precision", "scale", "default", "list"}:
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


def measure(n: Names, record: str, m: dict, at: str) -> dict:
    only(m, {"name", "fn", "field", "of", "by", "expr", "settings", "where"}, at + ": a measure")
    return {k: n.field(record, v) if k == "field" else n.where(v, record) if k == "where"
        else n.expression(v, record, m.get("settings")) if k == "expr" else n.key(v) if k == "settings" else v
        for k, v in m.items()}


def lookup(n: Names, record: str, path: str) -> str:
    name, label = path.split(".", 1)
    target = next((f["target"] for f in n.fields[record] if f["name"] == name), "")
    return n.field(record, name) + "." + (n.field(target, label) if target in n.slugs else label)


def searched(n: Names, own: str, s: dict) -> dict:
    only(s, {"fields", "label", "subLabel", "where", "url", "title"}, own + ".search")
    return {**s, "fields": [n.field(own, x) for x in s["fields"]], "label": n.field(own, s["label"]), "subLabel": n.field(own, s["subLabel"]),
        "where": n.where(s["where"], own), "url": n.template(s["url"], own)}


def reminder(n: Names, own: str, r: dict) -> dict:
    only(r, {"name", "when", "to", "title", "message", "url"}, own + ".reminders")
    return {**r, "when": n.expression(r["when"], own), "to": [n.field(own, x) for x in r["to"]], "url": n.template(r["url"], own),
        **{k: {x: n.template(y, own) for x, y in r[k].items()} for k in ("title", "message")}}


def row_access(n: Names, own: str, given):
    def one(r):
        only(r, {"roles", "where"}, own + ".rowAccess")
        return {**r, **({"where": n.where(r["where"], own)} if "where" in r else {})}
    if isinstance(given, list):
        return [one(r) for r in given]
    only(given, {"default", "rules", "grant"}, own + ".rowAccess")
    return {**given, "rules": [one(r) for r in given["rules"]], **({"grant": grant(n, own, given["grant"])} if "grant" in given else {})}


def grant(n: Names, own: str, g: dict) -> dict:
    """The grant of a row: its field, or the field `through` of the row a lookup points to."""
    only(g, {"field", "through", "source"}, own + ".rowAccess.grant")
    return {**g, "field": n.field(own, g["field"]), **({"through": n.field(n.target(own, g["field"]), g["through"])} if "through" in g else {})}
