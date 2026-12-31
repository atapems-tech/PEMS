"""The shipped definitions as the engines read them, for the scripts that look for faults in all of them (faults.py): every page, form, source and action
written out, the names a source gives, the words a field may hold, every button with what it opens and what it hands over. Standard library only."""
from __future__ import annotations

import re
import sys
from collections import defaultdict
from functools import cached_property, lru_cache
from pathlib import Path
from typing import NamedTuple

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "unify"))
import model_sections as ms  # noqa: E402
import named_choices  # noqa: E402
import readable  # noqa: E402
from expression_tree import parsed, path_of, results  # noqa: E402
from member_users import texts  # noqa: E402

KINDS = {"p": "pages", "f": "forms", "a": "actions", "d": "sources", "x": "sources"}
ADDRESS = re.compile(r"^/([pfadx])/([A-Za-z0-9][\w.-]*?)(?:/([^?]*))?(?:(?:\?|(?=\$\{))(.*))?$")
PARAM = re.compile(r"\bparams?[.:]([A-Za-z_][\w-]*)")
ROUTE = "/id"   # the record named in the address itself (/f/order/7): the form then opens with its stored values
POSTED = re.compile(r"\b(?:field:|values\.|posted\.|param:)([A-Za-z_][\w-]*)")
SHOWN = ("showWhen", "visible", "step", "steps", "when", "gate", "whenParam")
OPENS = ("href", "url", "formUrl", "newUrl", "editUrl", "hrefTemplate")
WORD = re.compile(r"[A-Za-z_][\w-]*")

# --------------------------------------------------------------------------------------------------------------------------------------- nodes
def objects(node, at: str = ""):
    """Every object of a node with its address; an entry with a name of its own is told by it."""
    if isinstance(node, dict):
        yield at, node
        for k, v in node.items():
            yield from objects(v, f"{at}/{k}" if at else k)
    elif isinstance(node, list):
        for i, v in enumerate(node):
            own = next((v[n] for n in ("key", "name", "id", "as") if isinstance(v.get(n), str)), i) if isinstance(v, dict) else i
            yield from objects(v, f"{at}/{own}")


def words(node, hidden: bool = True) -> set[str]:
    """The words of the names and texts of a node, without what is written for people."""
    if isinstance(node, dict):
        if {"en", "fa"} & node.keys() or not hidden and node.get("hidden") is True:
            return set()
        return {w for k in node for w in (k, *WORD.findall(k))}.union(*(words(v, hidden) for v in node.values()))
    if isinstance(node, list):
        return set().union(*(words(v, hidden) for v in node))
    return {node, *WORD.findall(node)} if isinstance(node, str) else set()


def camel(slug: str) -> str:
    first, *rest = slug.split("-")
    return first + "".join(p[:1].upper() + p[1:] for p in rest)


def slug_of(name: str) -> str:
    return re.sub(r"(?<!^)([A-Z])", lambda m: "-" + m[1].lower(), name)


def address(text: str) -> tuple[str, str, dict[str, str]] | None:
    """What an address of the program opens and what it hands over; the record in the address itself under ROUTE."""
    if not (m := ADDRESS.match(text.strip())):
        return None
    given = {ROUTE: m[3]} if m[3] else {}
    for pair in re.split(r"&(?![^{]*\}\})", (m[4] or "").partition("#")[0]):
        name, _, value = pair.lstrip("?").partition("=")
        if WORD.fullmatch(name.removeprefix("f.")):
            given[name.removeprefix("f.")] = value
    return KINDS[m[1]], m[2], given


class Offer(NamedTuple):
    """A button or link: where it stands, what it opens, what it hands over, the object itself, the source of the row or record it stands
    on, and the conditions under which it is shown (a step of the flow is one)."""
    place: str
    section: str
    key: str
    given: dict[str, str]
    said: dict
    source: str | None
    shown: tuple[str, ...]

    @property
    def steps(self) -> tuple[str, ...]:
        """The conditions that are steps of the flow."""
        return tuple(self.said[n] for n in ("step", "steps") if isinstance(self.said.get(n), str))


class Member(NamedTuple):
    path: str
    section: str
    key: str
    payload: dict


CONVENTIONS = {"create": "record.create", "delete": "record.delete"}


class Shipped:
    """All definitions, written out."""

    def __init__(self, docs: dict[str, dict] | None = None):
        self.docs = docs or readable.load()
        self.choices = named_choices.choices(self.docs)
        self.models = {d["key"]: d["payload"] for d in self.docs.values() if d["kind"] == "model"}
        self.flows = {d["key"]: d["payload"] for d in self.docs.values() if d["kind"] == "flow"}
        self.fields = {key: {f["slug"]: f for f in p.get("fields") or [] if isinstance(f, dict) and "slug" in f} for key, p in self.models.items()}
        self.path = {d["key"]: path for path, d in self.docs.items() if d["kind"] in ("model", "module")}
        self.held: dict[tuple[str, str], Member] = {}
        for path, doc in self.docs.items():
            for s in (*ms.HELD, ms.TABLES):
                for k, e in readable.members(doc["payload"], s).items():
                    if isinstance(e, dict) and "payload" in e:
                        self.held[s, k] = Member(path, s, k, e["payload"])
            if doc["kind"] == "model":
                for s, k, d, _ in ms.expand(doc["key"], doc):
                    self.held.setdefault((s, k), Member(path, s, k, d["payload"]))
                for k, e in (doc["payload"].get("detail") or {}).items():   # the page of a record of the model's own screens, as it is written
                    if isinstance(e, dict) and ms.gives_screen(doc["payload"], "detail", k):
                        self.held["pages", k] = Member(path, "pages", k, e)
        for (section, key), m in self.held.items():
            if section == "actions" and m.payload.get("kind") == "convention":   # the save of the model by itself, as a step like any other
                word = CONVENTIONS.get(re.split(r"[.-]", key)[-1], "record.update")
                own = key.rsplit(".", 1)[0] if key.rsplit(".", 1)[0] in self.models else self.docs[m.path]["key"]
                given = {"model": own, **(m.payload.get("parameters") or {})}
                self.held[section, key] = m._replace(payload={**m.payload, "handler": word, "parameters": given})

        self.by_section: dict[str, list[Member]] = defaultdict(list)
        for m in self.held.values():
            self.by_section[m.section].append(m)
        self.walked: dict[int, list] = {}

    def of(self, section: str) -> list[Member]:
        return self.by_section[section]

    def objects(self, payload: dict) -> list[tuple[str, dict]]:
        """`objects` of a whole member or container, walked once: every class goes through them."""
        if id(payload) not in self.walked:
            self.walked[id(payload)] = list(objects(payload))
        return self.walked[id(payload)]

    def get(self, section: str, key: str) -> dict | None:
        return m.payload if (m := self.held.get((section, key))) else None

    # -------------------------------------------------------------------------------------------------------------------------- rows
    @lru_cache(maxsize=None)
    def given(self, key: str) -> frozenset[str] | None:
        """The names the rows of a source may have; None when a class gives them."""
        source = self.get("sources", key)
        provider = (source or {}).get("provider") or ""
        if provider != "rows-pipeline" and not provider.startswith("record"):
            return None
        said_ = source.get("parameters") or {}
        if provider == "record-aggregate":   # a row is a group with its measures: the field a measure adds up is no name of it
            named = {k: [x.get("name") for x in said_[k]] for k in ("measures", "lookups") if isinstance(said_.get(k), list)}
            return frozenset(words({**{k: v for k, v in said_.items() if k not in ("model", "where", "filterable", "sort", "permission")}, **named}))
        names = words(said_, hidden=False) | {"id"} | ({"treeLabel"} if "tree" in said_ else set())
        for stage in said_.get("stages") or []:   # the ending many lists share
            if isinstance(stage, dict) and isinstance(stage.get("stages"), str):
                names |= self.given(stage["stages"]) or set()
        if not said_.get("fields") and said_.get("model") in self.fields:
            names |= {n for f in self.fields[said_["model"]] for n in (f, camel(f))}
        if provider == "rows-pipeline":
            before = self.given(said_.get("source") or "")
            if before is None:
                return None
            names |= before
        return frozenset(names)

    @lru_cache(maxsize=None)
    def field_of(self, key: str, name: str) -> tuple[str, str] | None:
        """The field (model, slug) whose stored word stands under a name of the rows of a source; None for anything worked out or unknown."""
        for _ in range(6):
            source = self.get("sources", key) or {}
            said_ = source.get("parameters") or {}
            if source.get("provider") == "rows-pipeline":
                stages = said_.get("stages") or []
                if any(name in words({k: v for k, v in s.items() if k not in ("where", "limit")}) for s in stages if isinstance(s, dict)):
                    return None
                key = said_.get("source") or ""
                continue
            model = said_.get("model")
            if source.get("provider") not in ("record", "record-object") or model not in self.fields:
                return None
            name = (said_.get("as") or {}).get(name, name) if isinstance(said_.get("as"), dict) else name
            if any(isinstance(x, dict) and name in (x.get("name"), x.get("visibleAs")) for part in ("computed", "lookups", "counts", "measures")
                    for x in said_.get(part) or [] if isinstance(said_.get(part), list)):
                return None
            slug = name if name in self.fields[model] else slug_of(name)
            return (model, slug) if slug in self.fields[model] else None
        return None

    def worked_out(self, key: str) -> list[tuple[str, str]]:
        """The names of the rows of a source that an expression gives, in the order they are worked out."""
        said_ = (self.get("sources", key) or {}).get("parameters") or {}
        found = self.worked_out(said_["source"]) if isinstance(said_.get("source"), str) and said_["source"] != key else []
        found = found + [(c["name"], c["expression"]) for c in said_.get("computed") or [] if isinstance(c, dict) and isinstance(c.get("expression"), str)]
        for stage in said_.get("stages") or []:
            found += [(n, e) for n, e in (stage.get("compute") or {}).items() if isinstance(e, str)] if isinstance(stage, dict) else []
        return found

    @lru_cache(maxsize=None)
    def said_words(self, key: str, name: str) -> set[str]:
        """The words an expression of a source writes under a name; none for a name with `texts`."""
        said_ = (self.get("sources", key) or {}).get("parameters") or {}
        found: set[str] = set()
        if isinstance(said_.get("as"), dict):
            name = said_["as"].get(name, name)
        for stage in reversed(said_.get("stages") or []):
            if not isinstance(stage, dict):
                continue
            if name in (stage.get("texts") or {}):
                return found
            if isinstance(stage.get("select"), dict):
                if name not in stage["select"]:
                    return found
                name = stage["select"][name] if isinstance(stage["select"][name], str) else name
            if isinstance(expression := (stage.get("compute") or {}).get(name), str):
                if path_of(tree := parsed(expression))[:1] != ("row",):
                    return found | results(tree)
                name = path_of(tree)[1]
        for c in said_.get("computed") or []:
            if isinstance(c, dict) and c.get("name") == name:
                return found if c.get("texts") or not isinstance(c.get("expression"), str) else found | results(parsed(c["expression"]))
        return found | self.said_words(said_["source"], name) if isinstance(said_.get("source"), str) and said_["source"] != key else found

    def held_words(self, model: str, slug: str, stored: bool = False) -> set[str] | None:
        """The words a choice or status field may hold; None for a field without a list of its own."""
        found = self.choices.get(f"{model}.{slug}")
        return {w for c in found for w in ((c[1],) if stored and not c[3] else c[:2])} if found else None

    @cached_property
    def texts(self) -> list[str]:
        """Every text of the containers, those of people too."""
        return [t for doc in self.docs.values() for t in texts(doc["payload"])]

    @cached_property
    def offers(self) -> list[Offer]:
        """Every button and link of the pages and lists."""
        return [o for m in (*self.of("pages"), *self.of(ms.TABLES)) for o in self._offers(m)]

    def _offers(self, m: Member):
        nodes, records = dict(self.objects(m.payload)), {}   # records: the source of the rows or the record a part stands on, by the address of the part
        for at, node in nodes.items():
            if (source := rows_of(node)) and (to := address(source)) and to[0] == "sources":
                records[at] = to[1]
        for at, node in nodes.items():
            above = [at[:i] for i, c in enumerate(at) if c == "/"] + [at]
            shown = tuple(str(nodes[a][n]) for a in above for n in SHOWN if a in nodes and nodes[a].get(n)) \
                + tuple(str(r["showWhen"]) for a in above if isinstance(r := nodes.get(f"{a}/bindings/record"), dict) and r.get("showWhen"))
            for name in OPENS:
                if isinstance(node.get(name), str) and (to := address(node[name])) and to[0] != "sources":
                    values = node.get("values") if isinstance(node.get("values"), dict) else {}
                    given = to[2] | {k: v for k, v in values.items() if isinstance(v, str)} | ({"ids": ""} if "/bulkActions" in at else {})
                    holder = next((records[a] for a in reversed(above) if a in records), None)
                    yield Offer(f"{place(m)} {at}/{name}", to[0], to[1], given, node, holder, shown)


def rows_of(node: dict) -> str | None:
    """The address of the rows of a table, or of the record a part shows."""
    if isinstance(node.get("columns"), list) and isinstance(rows := node.get("url", node.get("table")), str):
        return rows
    bindings = node.get("bindings")
    record = bindings.get("record") if isinstance(bindings, dict) else None
    return record["source"] if isinstance(record, dict) and isinstance(record.get("source"), str) else None


def place(m: Member) -> str:
    return f"{m.path.split('/')[-1]} {m.section}/{m.key}"


def steps(node, under: tuple = ()):
    """The steps of an action with the conditions they stand under."""
    if isinstance(node, dict):
        if isinstance(node.get("handler"), str):
            yield node, under
        for v in node.values():
            yield from steps(v, (*under, node["when"]) if isinstance(node.get("when"), str) else under)
    elif isinstance(node, list):
        for v in node:
            yield from steps(v, under)


def asked(node) -> set[str]:
    """The values of the request a node reads (`param:x`, `params.x`)."""
    return {n for t in texts(node) for n in PARAM.findall(t)}


def values_of(node) -> set[str]:
    """The posted values an action reads: `field:x`, `values.x`, `posted.x`, `param:x` and the names a map takes."""
    found = {n for t in texts(node) for n in POSTED.findall(t)}
    for _, o in objects(node):
        found |= set(mapped(o.get("map"))) | {v for v in (o["match"] if isinstance(o.get("match"), dict) else {}).values() if isinstance(v, str)}
    return found


def mapped(node) -> dict[str, str]:
    """A map of a save as posted name to field."""
    if isinstance(node, dict):
        return {k: v for k, v in node.items() if isinstance(v, str)}
    return {n: f for x in node for n, f in (mapped(x) if isinstance(x, dict) else {x: slug_of(x)}).items()} if isinstance(node, list) else {}


def ways(form: dict) -> list[dict]:
    """The form as its modes open it: each with its own fields, action and load."""
    modes = [m for m in (form.get("modes") or {}).values() if isinstance(m, dict)]
    fields = [f for f in form.get("fields") or [] if isinstance(f, dict) and "name" in f]
    return [{**form, **m, "fields": [{**f, **(own.get(f["name"]) or {})} for f in fields if own.get(f["name"], f) is not None]}
        for m in modes for own in [m.get("fields") or {}]] or [{**form, "fields": fields}]


def tables(s: Shipped):
    """Every object that shows rows or one record: its member, its address, the object, the key of its source, the columns or fields it shows, and what an
    expression in it calls the row."""
    for m in (*s.of("pages"), *s.of("components")):
        for at, node in s.objects(m.payload):
            if (to := address(rows_of(node) or "")) and to[0] == "sources":
                row = "row" if isinstance(node.get("columns"), list) else "record"
                holder = node if row == "row" else node.get("inputs") or {}
                shown = holder.get("columns" if row == "row" else "fields")
                yield m, at, holder, to[1], [c for c in shown or [] if isinstance(c, dict)], row


def saves(s: Shipped, form: dict) -> dict[str, dict]:
    """The actions a form, or one way of it, posts to."""
    of = [form, *(form.get("modes") or {}).values(), *(form.get("submitActions") or [])]
    keys = dict.fromkeys(k for w in of if isinstance(w, dict) for k in (w.get("actionKey"), w.get("action")) if isinstance(k, str))
    return {k: a for k in keys if (a := s.get("actions", k))}
