"""The classes of faults.py about what a button opens: what its action refuses, what the form shows, what one hands over and the other reads. Each class
gives (place, what) for every hit. Standard library only."""
from __future__ import annotations

import ast
import json
import re
import subprocess
from functools import lru_cache
from pathlib import Path
from typing import NamedTuple

from expression_tree import Unknown, names_in, parsed, path_of, value
from shipped import ROUTE, Member, Offer, Shipped, address, asked, mapped, objects, place, saves, slug_of, steps, texts, values_of, ways, words
import member_users   # tools/unify, on the path since shipped

STATE = ("status", "bool")
WRITES = ("record.create", "record.update", "record.save", "record.create-rows", "workflow.transition")
ENGINE = {"id", "rowVersion", "comment", "ids", "culture"}   # what the program itself sends


@lru_cache(maxsize=None)
def reads(s: Shipped, section: str, key: str) -> set[str]:
    """The names a page, form or action reads of what it is opened with."""
    target = s.get(section, key)
    if section == "actions":
        sources = [s.given(k) or () for _, n in s.objects(target) if isinstance(k := n.get("dataSource"), str)]
        return values_of(target).union(words(target), *sources)
    if section == "forms":
        fields = target.get("fields") or []
        load = s.get("sources", (target.get("load") or {}).get("source") or "")
        options = [s.get("sources", f["optionsFrom"]) for f in fields if isinstance(f.get("optionsFrom"), str)]
        return {"formMode", *(f.get("name") for f in fields)} | asked([target, load, options]).union(*map(values_of, saves(s, target).values()))
    bound = [n["bindings"] for _, n in s.objects(target) if isinstance(n.get("bindings"), dict)]
    shape = s.get("components", str(target.get("template")))   # the page it is a copy of, which may read the id
    return asked([target, shape, *(s.get("sources", to[1]) for b in bound for t in texts(b) if (to := address(t)) and to[0] == "sources")])


@lru_cache(maxsize=None)
def needs(s: Shipped, section: str, key: str) -> set[str]:
    """What it cannot do without: the hidden required fields of a form without stored values, the id of the first record of a page."""
    target = s.get(section, key)
    if section == "forms":
        way = next((w for w in ways(target) if not w.get("load")), {"fields": []})
        return {f["name"] for f in way["fields"] if f.get("hidden") is True and f.get("required") is True and not {"default", "value"} & f.keys()}
    records = [r for _, n in s.objects(target) if isinstance(b := n.get("bindings"), dict) and isinstance(r := b.get("record"), dict)]
    return asked([r.get("id") for r in records[:1] if section == "pages" and "?" not in str(r.get("source"))])


def rows_not_told(s: Shipped):
    """33. The address of a button in a list keeps `{{name}}`, which nothing fills in a row: a shared piece was not given the name."""
    for o in s.offers:
        for x, v in o.given.items():
            if "/columns/" in o.place and re.fullmatch(r"\{\{\w+\}\}", v):
                yield o.place, f"hands over '{x}' as {v}"


def unread_parameters(s: Shipped):
    """5. A link hands over what its target does not read, or not what its target cannot do without."""
    for o in s.offers:
        target = s.get(o.section, o.key)
        if target is None or target.get("fieldsFrom"):
            continue
        for x in sorted(o.given.keys() - reads(s, o.section, o.key) - {ROUTE}):
            yield o.place, f"hands over '{x}', which {o.section[:-1]} {o.key} does not read"
        opened = o.section == "pages" or not {ROUTE, "formMode"} & o.given.keys()   # a form with the record in its address has its values
        for x in sorted(needs(s, o.section, o.key) - o.given.keys()) if opened else ():
            yield o.place, f"does not hand over '{x}', which {o.section[:-1]} {o.key} needs"


class Refusal(NamedTuple):
    """An action refuses by the state of a record: the posted name the record is found by, its model, the field, and the expression that is true when it
    refuses, with the name the field has in it."""
    posted: str
    model: str
    field: str
    when: str
    name: tuple[str, ...]


def posted_id(step: dict, records: dict) -> str | None:
    """The posted name of the id of the record a step works on; None when it is a new one or found another way."""
    values, match = step.get("values") if isinstance(step.get("values"), dict) else {}, (step.get("parameters") or {}).get("match")
    if match and not (isinstance(match, dict) and [*match] == ["id"]) or step["handler"] in ("record.create", "record.update-where", "values.compute"):
        return None
    by = values.get(match["id"], f"field:{match['id']}") if match else values.get("id", "field:id")
    if by.startswith("step:"):
        before, _, name = by.removeprefix("step:").partition(".")
        return records[before][1] if before in records and name == "id" else None
    return by.removeprefix("field:") if by.startswith("field:") else None


def state_of(s: Shipped, model: str | None, name: str) -> str | None:
    """The field that says the state of a record under this name."""
    fields = s.fields.get(model or "") or {}
    field = name if name in fields else slug_of(name)
    held = fields.get(field) or {}
    return field if (held.get("type") in STATE or f"{model}.{field}" in s.choices) and field != "is-active" else None


def refusals(s: Shipped, action: dict):
    """What an action refuses in any case by the state of a record that is there already."""
    records: dict[str, tuple[str, str | None]] = {}   # a step that read a record: its model and the posted name of its id
    for step, under in steps(action):
        given, values = step.get("parameters") or {}, step.get("values") if isinstance(step.get("values"), dict) else {}
        model, posted = given.get("model"), posted_id(step, records)
        if step.get("as") and model:
            records[step["as"]] = (model, posted)
        if under or step.get("when"):
            continue
        maps = {f: n for n, f in mapped(given.get("map")).items()}
        rules = [r for r in (*(given.get("deny") or []), *(given.get("refuse") or [])) if isinstance(r, dict)]
        if step["handler"] == "record.create":
            own = (s.models.get(model or "", {}).get("rules") or {}).get("validation") or []
            rules += [r for r in own if r.get("lookups") and r.get("on") in (None, "create")]
        for rule in rules:
            found = []
            for path in names_in(rule.get("when") or ""):
                source = values.get(path[1]) if path[0] == "values" and len(path) == 2 else None
                at, name = (model, posted), path[-1]
                if path[0] in ("step", "steps") and len(path) == 3:
                    at = records.get(path[1])
                elif isinstance(source, str) and source.startswith("step:"):
                    before, _, name = source.removeprefix("step:").partition(".")
                    at = records.get(before)
                elif path[0] == "lookups" and len(path) == 3:
                    field = (rule.get("lookups") or {}).get(path[1])
                    by = values.get(maps.get(field, field), f"field:{maps.get(field, field)}")
                    at = ((s.fields[model].get(field) or {}).get("target"), by.removeprefix("field:")) if by.startswith("field:") else None
                elif path[0] != "row":
                    at = None
                field = state_of(s, at[0], name) if at and at[1] else None
                found.append(Refusal(at[1], at[0], field, rule["when"], path) if field else None)
            if found and all(found) and len(found) == 1:
                yield found[0]
        gate = (((s.models.get(model or "") or {}).get("access") or {}).get("gates") or {}).get(given.get("gate") or "") or {}
        for where in () if given.get("optional") else (given.get("where"), gate.get("where")):
            for name, asked_ in where.items() if posted and isinstance(where, dict) else ():
                if (field := state_of(s, model, name)) and (when := as_refusal(asked_)):
                    yield Refusal(posted, model, field, when, ("it",))
        slug = str(values.get("transition"))
        if step["handler"] == "workflow.transition" and slug.startswith("literal:") and posted:
            flow = s.flows.get(given.get("flow") or model) or {}
            start = next((t.get("from") for t in flow.get("transitions") or [] if t.get("slug") == slug.removeprefix("literal:")), None)
            if start and not given.get("flow"):
                status = next((f for f, d in s.fields[model].items() if d.get("type") == "status"), "status")
                yield Refusal(posted, model, status, f"it not in {start}", ("it",))


def as_refusal(asked_) -> str | None:
    """A condition of `where` as the expression that is true when a value does not meet it."""
    if isinstance(asked_, (str, bool)):
        return None if str(asked_).startswith(("param:", "$")) else f"it != {json.dumps(asked_)}"
    if isinstance(asked_, list):
        return f"it not in {json.dumps(asked_)}"
    word, of = next(iter(asked_.items())) if isinstance(asked_, dict) and len(asked_) == 1 else ("", None)
    return {"in": f"it not in {json.dumps(of)}", "eq": f"it != {json.dumps(of)}", "notIn": f"it in {json.dumps(of)}", "ne": f"it == {json.dumps(of)}"}.get(word)


def states(s: Shipped, model: str, field: str) -> list[tuple]:
    """Every state a record may have, as (slug, stored word)."""
    if s.fields[model][field].get("type") == "bool":
        return [(True, "true"), (False, "false")]
    return [c[:2] for c in s.choices.get(f"{model}.{field}") or []]


def met(expression: str, known: dict, all_words: set | None = None) -> bool | None:
    """Whether a condition holds; None when it reads something the definitions do not say, or compares with other words than a state has. A row gives the slug
    or the stored word of a state: the one it is compared with."""
    tree = parsed(expression)
    constants = {n.value for n in ast.walk(tree) if isinstance(n, ast.Constant)} if tree is not None else set()
    if all_words and {c for c in constants if c and isinstance(c, str)} - all_words:
        return None
    said = {k: next((w for w in v if w in constants), v[0]) if isinstance(v, tuple) else v for k, v in known.items()}
    try:
        return bool(value(tree, said))
    except (Unknown, TypeError, AttributeError, IndexError):
        return None


def offered_where_refused(s: Shipped):
    """1. A button of a row or record that is shown in a state in which its action refuses."""
    for o in s.offers:
        target = s.get(o.section, o.key)
        if target is None or o.section == "pages":
            continue
        for r in dict.fromkeys(r for a in (saves(s, target).values() if o.section == "forms" else [target]) for r in refusals(s, a)):
            handed = o.given.get(r.posted, o.given.get(ROUTE, "{id}" if o.section == "actions" and not o.given else None) if r.posted == "id" else None)
            if handed is None or "{" not in handed:
                continue
            refused = [x for x in states(s, r.model, r.field) if met(r.when, {r.name: x})]
            told = shown_states(s, o, r, refused)
            if told:
                yield o.place, f"{o.section[:-1]} {o.key} refuses {r.model} in {r.field} {', '.join(str(x[0]) for x in told)}"


def narrowed(s: Shipped, key: str, given: dict | None = None) -> dict:
    """The `where` of a source, or of the one it is built on, with the constants it is asked with."""
    source = s.get("sources", key) or {}
    said, given = source.get("parameters") or {}, given or {}
    if source.get("provider") == "rows-pipeline" and isinstance(said.get("source"), str) and said["source"] != key:
        args = {n: given.get(str(v).removeprefix("param:").rstrip("?"), v) for n, v in (said.get("args") or {}).items()}
        return narrowed(s, said["source"], args)
    where = said.get("where") if isinstance(said.get("where"), dict) else {}
    asked_ = {n: given.get(str(v).removeprefix("param:").rstrip("?")) if str(v).startswith("param:") else v for n, v in where.items()}
    return {n: v.removeprefix("literal:") if isinstance(v, str) else where[n] if v is None else v for n, v in asked_.items()}


def shown_states(s: Shipped, o: Offer, r: Refusal, refused: list[tuple]) -> list[tuple]:
    """The refused states in which the button is shown; none when what hides it cannot be told from here."""
    names = [n for n in (s.given(o.source or "") or ()) if s.field_of(o.source, n) == (r.model, r.field)]
    where = narrowed(s, o.source or "")
    if (kept := as_refusal(where.get(r.field))) and names:
        refused = [x for x in refused if met(kept, {("it",): x}) is False]
    elif r.field in words(where):
        return []
    flow = s.flows.get(r.model) or {}
    out, all_words = [], {w for x in states(s, r.model, r.field) for w in x}
    for x in refused:
        known: dict = {("row", n): x for n in names}
        for name, expression in s.worked_out(o.source or ""):
            known.setdefault(("row", name), known.get(path_of(parsed(expression))) or met(expression, known, all_words))
        known |= {k: v for (_, n), v in [*known.items()] if v is not None for k in (("record", n), (n,))}
        known = {k: v for k, v in known.items() if v is not None}
        offered = [t["slug"] for t in flow.get("transitions") or [] if x[0] in (t.get("from") or [])]
        if all(any(n in offered for n in c.split(",")) if c in o.steps else met(c, known, all_words) for c in o.shown):
            out.append(x)
    return out


def written(s: Shipped, m: Member) -> dict[str, tuple[str, str, str | None]]:
    """The field of a model each field of a form is saved in: posted name to (model, field, the posted id of the record that is changed; None for a new one)."""
    out: dict[str, tuple[str, str, str | None]] = {}
    form, own = m.payload, s.docs[m.path]["key"]
    names = {f["name"] for f in form.get("fields") or [] if isinstance(f, dict) and "name" in f}
    actions = saves(s, form)
    if not actions and own in s.fields and re.match(re.escape(own).replace(r"\.", "[.-]"), m.key):   # the save every model has by itself
        return {n: (own, f, None) for n in names for f in [n if n in s.fields[own] else slug_of(n)] if f in s.fields[own]}
    for action in actions.values():
        records: dict = {}
        for step, _ in steps(action):
            given, values = step.get("parameters") or {}, step.get("values") if isinstance(step.get("values"), dict) else {}
            fields, posted = s.fields.get(given.get("model") or ""), posted_id(step, records)
            if step.get("as") and fields:
                records[step["as"]] = (given["model"], posted)
            if not fields or step["handler"] not in WRITES:
                continue
            by = {n: v.removeprefix("field:") if isinstance(v, str) and v.startswith("field:") else None for n, v in values.items()}
            for name, field in (mapped(given.get("map")) or {n: n if n in fields else slug_of(n) for n in names}).items():
                if (sent := by.get(name, name)) in names and field in fields:
                    out.setdefault(sent, (given["model"], field, posted if step["handler"] != "workflow.transition" else None))
    return out


def edits_without_load(s: Shipped):
    """2. A form that changes a stored record opens without its values, so a save empties them or asks them again."""
    for m in s.of("forms"):
        opened = [o for o in s.offers if (o.section, o.key) == ("forms", m.key) and ROUTE not in o.given]
        for way in ways(m.payload):
            if way.get("load") or m.payload.get("fieldsFrom"):
                continue
            fields = {f["name"]: f for f in way["fields"]}
            lost = {n for o in opened for n, (_, _, record) in written(s, m._replace(payload=way)).items()
                if "{" in o.given.get(record or "", "") and n not in o.given and not fields[n].get("hidden")}
            if lost:
                yield place(m), f"writes {', '.join(sorted(lost))} of a stored record and does not show what is stored"


def empties_what_is_stored(s: Shipped):
    """20. Such a form (class 2) that may also be saved with the field left empty, and can be opened a second time: its button is always there, and its action
    refuses no state of the record."""
    for m in s.of("forms"):
        may = {f["name"] for f in m.payload.get("fields") or [] if isinstance(f, dict) and "name" in f and not f.get("required")}
        opened = [o for o in s.offers if (o.section, o.key) == ("forms", m.key) and ROUTE not in o.given and not o.shown]
        refused = {r.posted for a in saves(s, m.payload).values() for r in refusals(s, a)}
        for way in ways(m.payload):
            fields = {} if way.get("load") or m.payload.get("fieldsFrom") else {f["name"]: f for f in way["fields"]}
            for n, (_, _, record) in written(s, m._replace(payload=way)).items() if fields else ():
                shown = n in may and not fields[n].get("hidden")
                if shown and record not in refused and any("{" in o.given.get(record or "", "") and n not in o.given for o in opened):
                    yield f"{place(m)} {n}", "opens empty over a stored value, and a save without it empties the record"


def lists_not_told(s: Shipped):
    """21. A field takes its choices from a source that asks which record they belong to, and its optionsArgs do not say it: the list stays empty."""
    for m in s.of("forms"):
        for f in m.payload.get("fields") or []:
            source = s.get("sources", f["optionsFrom"]) if isinstance(f, dict) and isinstance(f.get("optionsFrom"), str) else None
            where = ((source or {}).get("parameters") or {}).get("where")
            for name in sorted({v.removeprefix("param:") for v in where.values() if isinstance(v, str) and v.startswith("param:") and not v.endswith("?")}
                    - {*(f.get("optionsArgs") or {})}) if isinstance(where, dict) else ():
                yield f"{place(m)} {f['name']}", f"its list {f['optionsFrom']} asks '{name}', which optionsArgs do not give"


def values_nobody_sends(s: Shipped):
    """6. An action reads a posted value that no form and no button that leads to it sends (a field no step reads: tools/unify/lost_parts.py)."""
    sent: dict[str, set[str]] = {}
    for m in s.of("forms"):
        given = {f.get("name") for f in m.payload.get("fields") or []}.union(*(o.given for o in s.offers if (o.section, o.key) == ("forms", m.key)))
        for key in saves(s, m.payload):
            sent.setdefault(key, set()).update(given if not m.payload.get("fieldsFrom") else {"*"})
    for o in s.offers:
        if o.section == "actions":
            sent.setdefault(o.key, set()).update(o.given)
    for m in s.of("actions"):
        if m.key not in sent or "*" in sent[m.key]:
            continue
        for step, _ in steps(m.payload):
            for name, v in (step.get("values") or {}).items() if isinstance(step.get("values"), dict) else ():
                if isinstance(v, str) and v.startswith("field:") and (asked_ := v.removeprefix("field:")) not in sent[m.key] | ENGINE:
                    yield f"{place(m)} {step.get('as') or step['handler']}/{name}", f"reads field:{asked_}, which nothing sends"
            given = step.get("parameters") or {}
            own = {*(step.get("values") or {}), *(given.get("values") or {}), *(given.get("compute") or {}), *mapped(given.get("map"))}
            known = own | sent[m.key] | ENGINE | {*s.fields.get(given.get("model") or "", {})}
            for rule in (*(given.get("deny") or []), *(given.get("refuse") or [])):
                for path in sorted(names_in(rule.get("when") or "")) if isinstance(rule, dict) else ():
                    if path[0] in ("values", "posted") and len(path) > 1 and path[1] not in known:
                        yield f"{place(m)} {step.get('as') or step['handler']}", f"a rule reads {'.'.join(path)}, which nothing sends"


def in_the_menu(s: Shipped):
    """The pages and forms the menu places open: the one a place names, else the pages of the container it stands in (MenuSection.OwnTarget)."""
    for path, doc in s.docs.items():
        menu = doc["payload"].get("menu") or {}
        for entry in (menu, *(menu.get("links") or []), *(menu.get("items") or [])):
            if named := entry.get("page") or entry.get("form"):
                yield named
            elif entry.get("in") or doc["kind"] == "screen" and entry:
                yield from (m.key for m in s.of("pages") if m.path == path and not m.key.endswith("-details"))


def named_by_the_program() -> set[str]:
    """What the shell, a script or a class opens: an address or a component said as a text of the code."""
    asked_ = ["git", "grep", "-ohE", r"""["'](/[pf]/|def:)[a-z][a-z0-9-]+""", "--", *(f"{d}/*{e}" for d in ("PEMS.Web", "PEMS.UI") for e in (".cs", ".cshtml", ".js"))]
    said = subprocess.run(asked_, cwd=Path(__file__).resolve().parents[2], capture_output=True, text=True, check=True).stdout
    return {re.split("[/:]", line)[-1] for line in said.split()}


def nobody_reaches(s: Shipped):
    """12. A page, form or component no menu, link, button, part or line of the program names (sources and actions: LostLinksShippedTests)."""
    known = member_users.users(s.docs)
    worked_out = {w for t in s.texts if "'" in t for w in re.findall(r"'([\w.-]+)'", t)}
    details = {address(str(e.get("page")))[1] for d in s.docs.values() if isinstance(e := d["payload"].get("detail"), dict) and address(str(e.get("page")))}
    shown = {page for d in s.docs.values() if d["kind"] == "screen" and d["payload"]["screen"].get("program") for page in d["payload"]["pages"]}   # the program shows them itself
    known_ = {*shown, *in_the_menu(s), *named_by_the_program(), *worked_out, *details, *(str(m.payload.get("template")) for m in s.held.values())}
    for section in ("pages", "forms", "components"):
        for m in s.of(section):
            if not known.get((section, m.key)) and m.key not in known_:
                yield place(m), "nothing leads to it"
