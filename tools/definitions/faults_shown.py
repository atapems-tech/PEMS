"""The classes of faults.py about what a person sees and fills in: numbers in place of names, words without texts, boxes of the wrong kind, words and names
that are not there, limits that differ. Each class gives (place, what) for every hit. Standard library only."""
from __future__ import annotations

import ast
import re

from expression_tree import names_in, parsed, path_of
from faults_opened import written
from shipped import Shipped, address, objects, place, saves, slug_of, steps, tables, texts

RECORDS = ("record", "record-object", "record-aggregate", "rows-pipeline")   # the sources whose names the definition says
ID = re.compile(r"[a-z]Id$")
TYPES = {"bool": "a switch", "number": "a number box", "decimal": "a number box", "date": "a date box", "datetime": "a date and time box", "choice": "a select"}
CODE = re.compile(r"\btrue\b|\bfalse\b|YYYY-MM", re.I)
DUE = re.compile(r"due|deadline|expir|until|finish|valid-?to|end-?date", re.I)
SETTING = re.compile(r"settings\[?'([\w-]+\.[\w.-]+)'")
TEXTUAL = ("text", "choice", "status", "user", "multichoice")
BY_HEART = re.compile(r"(?<!&)\bids?\b|comma separated|separated by commas|\bkeys?\b", re.I)
FEW = 5   # below it a number is a count of things, no limit
COMMON = set("from days number least most above below after before first score weight maximum minimum count that with percent".split())
UNIT = re.compile(r"\((h|hours|hrs|min|minutes|d|days|%)\)")
UNIT_FA = re.compile(r"ساع|دقیقه|روز|٪|%|درصد|\bh\b")
SITE = 25   # MB a field without its own limit takes (UploadOptions.MaxFileSizeMb), unless the site says otherwise


def numbers_of_records(s: Shipped):
    """3. A column, fact, filter or field of a form shows or asks the number of another record in place of its label or a select."""
    for m, at, node, source, columns, row in tables(s):
        for c in columns:
            name = str(c.get("key"))
            field = s.field_of(source, name)
            if not c.get("labels") and not c.get("template") and c.get("hidden") is not True and (refers(s, field) if field else ID.search(name)):
                yield f"{place(m)} {at}/{name}", "shows the number of a record" + (f" ({s.fields[field[0]][field[1]].get('target')})" if field else "")
        for f in node.get("filters") or [] if isinstance(node.get("filters"), list) else []:
            if isinstance(f, dict) and typed(f) and ID.search(str(f.get("name"))):
                yield f"{place(m)} {at}/{f['name']}", "asks the number of a record"
    for m in s.of("pages"):
        for at, node in s.objects(m.payload):
            for f in node.get("fields") or [] if "resetUrl" in node else []:
                if isinstance(f, dict) and typed(f) and ID.search(str(f.get("name"))):
                    yield f"{place(m)} {at}/{f['name']}", "asks the number of a record"
    for m in s.of("forms"):
        to = written(s, m)
        for f in m.payload.get("fields") or []:
            if typed(f) and (refers(s, to.get(f.get("name"), (None,))[:2]) or ID.search(str(f.get("name")))):
                yield f"{place(m)} {f['name']}", "asks the number of a record"


def typed(field: dict) -> bool:
    """The person types into it."""
    return field.get("kind") in (None, "text", "number", "textArea", "textarea") and field.get("hidden") is not True and field.get("readOnly") is not True \
        and not {"options", "optionsFrom", "searchSource", "optionsSource"} & field.keys()


def refers(s: Shipped, field) -> bool:
    return bool(field) and len(field) == 2 and (s.fields[field[0]].get(field[1]) or {}).get("type") == "lookup"


def words_without_texts(s: Shipped):
    """4. A word an expression gives reaches the screen as it is, in English for every reader."""
    for m, at, node, source, columns, _ in tables(s):
        for c in columns:
            name = c.get("key")
            if not isinstance(name, str) or c.get("labels"):
                continue
            said_ = [w for w in s.said_words(source, name) if re.search(r"[A-Za-z]{2}", w)]
            if said_:
                yield f"{place(m)} {at}/{name}", f"shows {', '.join(repr(w) for w in sorted(said_)[:5])} of /d/{source} without texts"


def filtered(s: Shipped, page: dict) -> dict[str, tuple[str, str]]:
    """The field of a model each filter of a page narrows: the page hands `params.x` to a source under a name of its rows."""
    out = {}
    for t in texts(page):
        if (to := address(t)) and to[0] == "sources":
            for name, v in to[2].items():
                if (m := re.fullmatch(r"(?:eq:)?\{\{params\.(\w+)(?:\|url)?\}\}", v)) and (field := s.field_of(to[1], name)):
                    out[m[1]] = field
    return out


def texts_for_values(s: Shipped):
    """7. A text box for a yes or no, a number, a choice or a date; a text that asks to type `true` or a stored word."""
    for m in (*s.of("forms"), *s.of("pages")):
        form = m.section == "forms"
        to = written(s, m) if form else filtered(s, m.payload)
        for at, f in s.objects(m.payload):
            if not isinstance(f.get("name"), str) or not (form and at.startswith("fields/") or not form and "value" in f and "label" in f) or not typed(f):
                continue
            field = to.get(f["name"])
            of = s.fields[field[0]][field[1]] if field else {}
            wants = TYPES.get("choice" if of.get("choices") else of.get("type"))
            if wants and f.get("kind") != "number" and not (of.get("choices") and of.get("type") == "text"):
                yield f"{place(m)} {at}", f"a text box where {wants} belongs ({field[0]}.{field[1]})"
            for n in ("label", "helpText", "placeholder"):
                told = f.get(n)
                told = told.get("en") if isinstance(told, dict) else told
                if isinstance(told, str) and CODE.search(told):
                    yield f"{place(m)} {at}", f"its {n} asks to type a code: {told[:80]!r}"


def compared(node) -> list[tuple[tuple[str, ...], str]]:
    """Every value an expression compares with a word."""
    out = []
    for n in ast.walk(node) if node is not None else ():
        if isinstance(n, ast.Compare) and len(n.ops) == 1:
            for a, b in ((n.left, n.comparators[0]), (n.comparators[0], n.left)):
                while isinstance(a, ast.Call) and path_of(a.func)[:1] in (("coalesce",), ("text",)) and a.args:
                    a = a.args[0]
                words_ = [b] if isinstance(b, ast.Constant) else b.elts if isinstance(b, (ast.List, ast.Tuple)) else []
                if path_of(a):
                    out += [(path_of(a), w.value) for w in words_ if isinstance(w, ast.Constant) and isinstance(w.value, str) and w.value]
    return out


def conditions(where, fields: dict):
    """Every field of `where`, inside `$or` too, with the words it is compared with."""
    for name, asked_ in where.items() if isinstance(where, dict) else ():
        if name == "$or":
            for branch in asked_ if isinstance(asked_, list) else ():
                yield from conditions(branch, fields)
        elif name in fields:
            held = list(asked_.values()) if isinstance(asked_, dict) else [asked_]
            for w in (x for v in held for x in (v if isinstance(v, list) else [v])):
                if isinstance(w, str) and w and not w.startswith(("param:", "$", "field:", "step:")):
                    yield name, w


def words_no_choice_has(s: Shipped):
    """8. A word compared with, or written into, a choice or status field that has no such choice."""
    def wrong(model, field, word):
        type_ = s.fields.get(model, {}).get(field, {}).get("type")
        if type_ == "status" and any(word == t.get("slug") for t in s.flows.get(model, {}).get("transitions") or []):
            return False   # a form asks for the transition itself
        held = s.held_words(model, field) if model in s.fields and field in s.fields[model] else None
        return held is not None and word not in held and s.fields[model][field].get("choices") != "used"

    for path, doc in s.docs.items():
        payload, own = doc["payload"], doc["key"] if doc["kind"] == "model" else ""
        for at, node in s.objects(payload):
            if not own and "model" not in node or "scopeTargets" in at:   # the rows of a list are ranked within those of another model
                continue
            model = node["model"] if isinstance(node.get("model"), str) else own if at.startswith(("access", "rules", "fields")) else ""
            fields = s.fields.get(model) or {}
            for part in ("where",) if model else ():
                for name, w in conditions(node.get(part), fields):
                    if wrong(model, name, w):
                        yield f"{path.split('/')[-1]} {at}/{part}", f"{model}.{name} is never {w!r}"
            for part in ("defaults", "set"):
                for name, w in node[part].items() if model and isinstance(node.get(part), dict) else ():
                    w = w if part == "defaults" else (m[1] if isinstance(w, str) and (m := re.fullmatch(r"'([^']*)'", w)) else None)
                    if isinstance(w, str) and not w.startswith(("$", "param:")) and wrong(model, name, w):
                        yield f"{path.split('/')[-1]} {at}/{part}", f"writes {w!r} into {model}.{name}"
            for part in ("when", "expression", "$expr"):
                for name, w in compared(parsed(node[part])) if model and isinstance(node.get(part), str) else ():
                    field = name[1] if len(name) == 2 and name[0] in ("row", "record", "values") else ""
                    field = field if field in fields else slug_of(field)
                    if wrong(model, field, w):
                        yield f"{path.split('/')[-1]} {at}/{part}", f"compares {model}.{field} with {w!r}, no choice of it"
    for m, at, node, source, columns, row in tables(s):
        for where, inner in objects(node):
            for name, w in compared(parsed(inner["showWhen"])) if isinstance(inner.get("showWhen"), str) else ():
                if name[0] == row and len(name) == 2 and (field := s.field_of(source, name[1])) and wrong(*field, w):
                    yield f"{place(m)} {at}/{where}", f"{name[1]} ({'.'.join(field)}) is never {w!r}"
        for c in columns:
            field = s.field_of(source, str(c.get("toneField") or c.get("key")))
            for w in [*(c.get("tones") or {}), *(c["labels"] if isinstance(c.get("labels"), dict) else {})] if field else ():
                if wrong(*field, w):
                    yield f"{place(m)} {at}/{c.get('key')}", f"a colour or text for {w!r}, which {'.'.join(field)} never is"
    for m in s.of("forms"):
        for name, (model, field, _) in written(s, m).items():
            f = next(f for f in m.payload["fields"] if f.get("name") == name)
            offered = [x.get("value") for x in f["options"] if isinstance(x, dict)] if isinstance(f.get("options"), list) else []
            for w in [*offered, f.get("default")]:
                if isinstance(w, str) and w and not re.search(r"[${]", w) and wrong(model, field, w):
                    yield f"{place(m)} {name}", f"offers {w!r}, no choice of {model}.{field}"


def names_no_source_gives(s: Shipped):
    """9. A condition, a colour or a label reads a name the rows do not have (the columns of a `record` source: ShownColumnsTests)."""
    for m, at, node, source, columns, row in tables(s):
        names, provider = s.given(source), (s.get("sources", source) or {}).get("provider")
        if names is None or provider not in RECORDS:
            continue
        for c in columns:
            for n in ("toneField", "labelField", "key")[:3 - (provider == "record")]:
                if isinstance(c.get(n), str) and not c[n].startswith("_") and not c[n].isdigit() and c[n] not in names:
                    yield f"{place(m)} {at}/{c.get('key')}", f"{n} '{c[n]}' is no name of /d/{source}"
        for where, inner in objects(node):
            for n, v in inner.items():
                if (n in ("sort", "groupBy", "idField") or n.endswith("Field") and n not in ("toneField", "labelField")) and isinstance(v, str) \
                        and v.strip("-") and v.strip("-") not in names:
                    yield f"{place(m)} {at}/{where}", f"{n} '{v}' is no name of /d/{source}"
            for n in ("showWhen", "when", "activeWhen"):
                for path in sorted(names_in(inner[n])) if isinstance(inner.get(n), str) else ():
                    if path[0] == row and len(path) > 1 and path[1] not in names:
                        yield f"{place(m)} {at}/{where}", f"{n} reads '{path[1]}', no name of /d/{source}"


def days(s: Shipped) -> set[tuple[str, str]]:
    """The fields that hold a day: a date, or a moment every form asks as a date."""
    held = {(m, n) for m, fields in s.fields.items() for n, f in fields.items() if f.get("type") == "date"}
    for m in s.of("forms"):
        kinds = {f["name"]: f.get("kind") for f in m.payload.get("fields") or []}
        held |= {(model, field) for name, (model, field, _) in written(s, m).items() if kinds[name] == "date"}
    return held


def late_a_day_early(s: Shipped):
    """10. The day something is due compared with the moment, or late on the day itself: what is due today is not late yet."""
    of_day = days(s)
    any_model = {n for _, n in of_day}

    def day(name: str, model: str) -> bool:
        slug = name if name in s.fields.get(model, {}) else slug_of(name)
        return bool(DUE.search(name)) and ((model, slug) in of_day if slug in s.fields.get(model, {}) else slug in any_model)

    for path, doc in s.docs.items():
        nodes = dict(s.objects(doc["payload"]))
        for at, node in nodes.items():
            model, where = node["model"] if isinstance(node.get("model"), str) else doc["key"], f"{path.split('/')[-1]} {at}"
            for name, asked_ in node.items():
                if isinstance(asked_, dict) and "$now" in (asked_.get("lt"), asked_.get("gte")) and day(name, model_above(nodes, at, doc["key"])):
                    yield f"{where}/{name}", "a day compared with $now"
                elif isinstance(asked_, str) and re.search(r"now\(\)|diffDays", asked_) and name not in ("en", "fa"):
                    for told in due_faults(parsed(asked_), lambda n: day(n, model if name != "$expr" else model_above(nodes, at, doc["key"]))):
                        yield f"{where}/{name}", told


def model_above(nodes: dict[str, dict], at: str, own: str) -> str:
    """The model the nearest object around an address names, else that of the container."""
    above = [at[:i] for i, c in enumerate(at) if c == "/"] + [at]
    return next((nodes[a]["model"] for a in reversed(above) if isinstance(nodes.get(a, {}).get("model"), str)), own)


def due_faults(tree, day):
    """What compares a day in the wrong way in an expression."""
    for n in ast.walk(tree) if tree is not None else ():
        if not isinstance(n, ast.Compare) or len(n.ops) != 1:
            continue
        a, b, op = n.left, n.comparators[0], n.ops[0]
        for now, other, early in ((a, b, (ast.Gt, ast.LtE)), (b, a, (ast.Lt, ast.GtE))):   # today < now() is true all day long, today <= now() too
            if isinstance(op, early) and isinstance(now, ast.Call) and path_of(now.func) == ("now",) and (name := path_of(other)[-1:]) and day(name[0]):
                yield f"the day {name[0]} compared with now()"
        if isinstance(a, ast.Call) and path_of(a.func) == ("diffDays",) and len(a.args) == 2 and isinstance(b, ast.Constant) and b.value == 0:
            first, second = (path_of(x)[-1:] for x in a.args)
            if first and day(first[0]) and isinstance(op, ast.LtE) or second and day(second[0]) and isinstance(op, ast.GtE):
                yield "late on the day itself: diffDays(...) with 0 taken in"


def stems(text: str) -> set[str]:
    return {w[:6] for w in re.findall(r"[a-z]{4,}", text.lower()) if w not in COMMON}


def numbers_of_settings(s: Shipped):
    """11. A text says a number that is kept in the settings of its module: it stays as it is when the settings change."""
    named = {name for t in s.texts for name in SETTING.findall(t)}
    limits = {(model.split(".")[0], slug, f["default"]): stems(f"{slug.replace('-', ' ')} {(f.get('title') or {}).get('en', '')}")
        for model in named for slug, f in s.fields.get(model, {}).items() if f.get("type") in ("number", "decimal") and f.get("default", 0) >= FEW}
    for path, doc in s.docs.items():
        module = path.split("/")[-1].split(".")[0]
        for at, node in s.objects(doc["payload"]):
            if not isinstance(node.get("en"), str) or doc["key"] in named:
                continue
            for word in re.findall(r"(?<![\w.{-])\d+(?:\.\d+)?(?![\w}-])", node["en"]):
                for (of, slug, number), about in limits.items():
                    if of == module and float(word) == number and about & stems(node["en"]):
                        yield f"{path.split('/')[-1]} {at}", f"says {word}, the setting {slug}: {node['en'][:80]!r}"


def limits_that_differ(s: Shipped):
    """13. A field takes more than the step or the model behind it, or two uploads of one action differ."""
    for m in s.of("forms"):
        fields = {f["name"]: f for f in m.payload.get("fields") or [] if "name" in f}
        for name, (model, field, _) in written(s, m).items():
            f, most = fields[name], s.fields[model][field].get("maxLength")
            if typed(f) and most and (f.get("maxLength") or 0) > most:
                yield f"{place(m)} {name}", f"takes {f['maxLength']} letters, {model}.{field} holds {most}"
        for key, action in saves(s, m.payload).items():
            uploads = [g for step, _ in steps(action) if step["handler"].startswith("file.upload")
                and (g := step.get("parameters") or {}).get("field") in fields]
            for g in uploads:
                told = (fields[g["field"]].get("upload") or {}).get("maxMb")
                if g.get("maxFileMb") and (told != g["maxFileMb"] if told else g["maxFileMb"] < SITE):
                    yield f"{place(m)} {g['field']}", f"the field says {told or 'no limit'} MB, the step of {key} takes {g.get('maxFileMb')} MB"
            if len({g.get("maxFileMb") for g in uploads}) > 1:
                yield f"{place(m)}", "its uploads take files of different sizes"


def rows_without_a_place(s: Shipped):
    """14. A list of rows the package fills once and the customer keeps after that, without a table or a form to do so."""
    tables_ = {word: k for k, d in s.models.items() if (table := doc_table(d)) for word in (table, table[:-1], table[:-2], table[:-3] + "y")}
    seeded = {}
    for path, doc in s.docs.items():
        for key, e in (doc["payload"].get("seed") or {}).items() if doc["kind"] == "module" else ():
            for part in e["payload"].get("lists") or [e["payload"]]:
                name = (part.get("table") or {}).get("entity") if isinstance(part.get("table"), dict) else part.get("model")
                seeded.setdefault(tables_.get(name, name), f"{path.split('/')[-1]} seed/{key}")
    shown = {s_["parameters"].get("model") for m in s.of("sources") if (s_ := m.payload).get("parameters") and s_.get("kind") == "grid"}
    kept = {model for m in s.of("forms") for model, _, _ in written(s, m).values()}
    kept |= {s.docs[m.path]["key"] for m in s.of("forms")
        if any(step["handler"] != "record.toggle" for a in saves(s, m.payload).values() for step, _ in steps(a))}
    every = " ".join(t for t in s.texts if "/" in t)
    for model, at in sorted(seeded.items(), key=str):
        held, off = s.models.get(model, {}), (s.models.get(model, {}).get("access") or {}).get("derivedOff") or []
        opened = held.get("menu") or re.search(rf"/{re.escape(model.replace('.', '/'))}(?![\w-])", every)   # the pages every model has by itself
        there = {"list": model in shown or opened, "form": model in kept or opened and not {"create", "edit"} <= set(off)}
        if missing := " and ".join(w for w, found in there.items() if not found):
            yield f"{at}", f"{model} has no {missing}"


def choices_nobody_fills(s: Shipped):
    """15. A select in the filters of a page without choices: `bindings.filterOptions` written beside fields that name their own `source` takes their place."""
    for m in s.of("pages"):
        for at, o in s.objects(m.payload):
            if o.get("component") != "page-filters" or not isinstance(fields := (o.get("inputs") or {}).get("fields"), list):
                continue
            filled = {c.get("field") for c in (o.get("bindings") or {}).get("filterOptions") or []}
            for f in fields:
                if f.get("kind") == "select" and not f.get("options") and f.get("name") not in filled:
                    yield f"{place(m)} {at}/inputs/{f.get('name')}", "a select without choices"


def units_in_one_language(s: Shipped):
    """16. A text whose English names its unit, "Downtime (h)", and whose Persian leaves it out: the reader cannot tell hours from days."""
    for name, doc in s.docs.items():
        for at, o in objects(doc["payload"]):
            en, fa = o.get("en"), o.get("fa")
            if isinstance(en, str) and isinstance(fa, str) and UNIT.search(en) and not UNIT_FA.search(fa):
                yield f"{name.split('/')[-1]} {at}", f"{en} has its unit in English only"


def sets_typed(s: Shipped):
    """17. A text box for a value that is one of few words: its field has choices, or the action compares it with written words."""
    for m in s.of("forms"):
        to, acts = written(s, m), " ".join(t for a in saves(s, m.payload).values() for t in texts(a))
        for f in m.payload.get("fields") or []:
            if not isinstance(f, dict) or not typed(f) or f.get("kind") == "number":
                continue
            field = to.get(f["name"])
            if field and (held := s.held_words(*field[:2])):
                yield f"{place(m)} {f['name']}", f"asks one of {', '.join(sorted(held)[:4])} as a text"
            elif hit := re.search(rf"(?:values|posted)\.{re.escape(f['name'])}\s*(?:in\s*\[[^\]]*'|[!=]=\s*'[^']+')", acts):
                yield f"{place(m)} {f['name']}", f"asks as a text what the action compares: {hit[0]}"


def searches_nothing(s: Shipped):
    """18. The search box of a list looks only in numbers, days and links, so a typed word finds no row."""
    for m in s.of("sources"):
        of = m.payload.get("parameters") or {}
        fields = s.fields.get(of.get("model") or "")
        if m.payload.get("provider") == "record" and fields and of.get("search") \
                and not any("." in n or (fields.get(n) or {}).get("type", "text") in TEXTUAL for n in of["search"]):
            yield place(m), f"searches only {', '.join(of['search'])}"


def typed_by_heart(s: Shipped):
    """19. A text box for what a person cannot know: a user, or by its own label the numbers or keys of records."""
    for m in s.of("forms"):
        to = written(s, m)
        for f in m.payload.get("fields") or []:
            if not isinstance(f, dict) or not typed(f):
                continue
            field = to.get(f["name"])
            if field and s.fields[field[0]][field[1]].get("type") == "user":
                yield f"{place(m)} {f['name']}", "asks a user as a text"
            said = " ".join(t.get("en") or "" if isinstance(t, dict) else str(t or "") for t in (f.get("label"), f.get("placeholder"), f.get("helpText")))
            if hit := BY_HEART.search(said):
                yield f"{place(m)} {f['name']}", f"asks '{hit[0]}' to be typed"


def doc_table(model: dict):
    return (((model.get("storage") or {}).get("adopt") or {}).get("table") or {}).get("name")
