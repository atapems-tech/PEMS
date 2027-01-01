"""The classes of faults.py about what is saved and said: ranges and quantities nothing guards, what is filled in and never shown or shown and never filled
in, sentences in one language, stored words and inner numbers in texts. Each class gives (place, what) for every hit. Standard library only."""
from __future__ import annotations

import ast
import re
from functools import lru_cache
from pathlib import Path

from expression_tree import parsed, path_of
from faults_opened import written
from shipped import Shipped, camel, objects, place, saves, slug_of, steps, tables, texts, ways, words

ROOT = Path(__file__).resolve().parents[2]
CODE = ("PEMS.Web", "PEMS.Persistence", "PEMS.Infrastructure", "PEMS.Application")
NUMBERS = ("number", "decimal")
FAR = {"from": ("to",), "min": ("max",), "minimum": ("maximum",), "low": ("high",), "lower": ("upper",), "start": ("end", "finish"), "medium": ("high",)}
AMOUNT = re.compile(r"(^|-)(quantity|qty|hours|minutes|amount|cost|price|weight|capacity|percent|rate)($|-)")
SENTENCE = re.compile(r"[A-Za-z]{2,}[,:]? \(?[A-Za-z]{2,}")
GIVES = ("if_", "coalesce", "trim", "left", "pick", "concat")   # the functions that hand a text on
INNER = re.compile(r"#\{\{?\w*[iI]d\}|#'\s*\+\s*text\(")
NAMED = re.compile(r"\{\{?([\w-]+)\}?\}")
QUOTED = re.compile(r"«([^«»{}]{3,60})»")
LOOKS = ("record.read", "record.measure", "record.number")   # a step that writes nothing
CORRECTS = ("record.update", "record.update-where", "record.delete", "record.toggle", "record.save", "record.bulk", "record.merge", "workflow.transition")
FILLED = ("rollup", "numbering", "formula", "default")   # a field the engine fills by itself


def pascal(slug: str) -> str:
    return "".join(p[:1].upper() + p[1:] for p in slug.split("-"))


@lru_cache(maxsize=1)
def written_in_code() -> frozenset[str]:
    """The names of the classes that write records, without the shapes of the tables."""
    found: set[str] = set()
    for project in CODE:
        for path in (ROOT / project).rglob("*.cs"):
            if not {"bin", "obj", "Migrations", "Configurations"} & set(path.parts):
                found |= names(path.read_text(encoding="utf-8-sig"))
    return frozenset(found)


def names(text: str) -> set[str]:
    return set(re.findall(r"[A-Za-z][\w-]*", text))


def asked_in_forms(s: Shipped) -> dict[tuple[str, str], list[tuple[str, dict, bool]]]:
    """Each field a person fills in: the form, the field of the form, and whether the form opens with what is stored."""
    found: dict[tuple[str, str], list] = {}
    for m in s.of("forms"):
        to, again = written(s, m), "edit" in (m.payload.get("modes") or {})
        for way in ways(m.payload):
            for f in way["fields"]:
                if f["name"] in to and not f.get("hidden"):
                    found.setdefault(to[f["name"]][:2], []).append((place(m), f, again or bool(way.get("load"))))
    return found


def ranges_unguarded(s: Shipped):
    """22. The two ends of a range are filled in and nothing refuses an end before its start."""
    asked = asked_in_forms(s)
    for model, fields in s.fields.items():
        rules = None
        for low, field in fields.items():
            parts = low.split("-")
            for i, part in enumerate(parts):
                for far in FAR.get(part, ()):
                    high = "-".join((*parts[:i], far, *parts[i + 1:]))
                    if high not in fields or (model, high) not in asked or field.get("type") != fields[high].get("type") or field.get("type") not in (*NUMBERS, "date", "datetime"):
                        continue
                    rules = rules or [t for t in texts(s.docs[s.path[model]]["payload"]) if re.search("[<>]|diffDays", t)]
                    if not any(all({n, camel(n)} & names(t) for n in (low, high)) for t in rules):
                        yield f"{s.path[model].split('/')[-1]} fields/{high}", f"may lie before '{low}'"


def amounts_unguarded(s: Shipped):
    """23. A quantity, a price or hours below zero are saved."""
    for (model, slug), forms in asked_in_forms(s).items():
        field = s.fields[model][slug]
        if field.get("type") in NUMBERS and AMOUNT.search(slug) and field.get("min") is None and not all(f.get("min") is not None for _, f, _ in forms):
            said = {slug, camel(slug), *(f["name"] for _, f, _ in forms)}
            if not any(re.search("[<>]", t) and said & names(t) for t in texts(s.docs[s.path[model]]["payload"])):
                yield f"{s.path[model].split('/')[-1]} fields/{slug}", "is saved below zero too"


def parents_in_a_circle(s: Shipped):
    """24. A record may be put under itself: the parent is chosen, and the model does not say that its records are a tree."""
    for (model, slug), _ in asked_in_forms(s).items():
        field = s.fields[model][slug]
        if field.get("target") == model and not field.get("tree"):
            yield f"{s.path[model].split('/')[-1]} fields/{slug}", "may be the record itself or one below it"


def added_never_corrected(s: Shipped):
    """31. A form adds a record, and no action of the program changes, switches off or removes one: a typing mistake stays for ever."""
    def writes(m, handlers):
        own = s.docs[m.path]["key"] if s.docs[m.path]["kind"] == "model" else None
        return {(step.get("parameters") or {}).get("model") or step.get("model") or own for step, _ in steps(m.payload) if step["handler"] in handlers}
    alone = lambda m: len([1 for step, _ in steps(m.payload) if step["handler"].startswith(("record.", "workflow.")) and step["handler"] not in LOOKS]) == 1
    added = {model: place(f) for f in s.of("forms") for key in saves(s, f.payload) if alone(m := s.held["actions", key]) for model in writes(m, {"record.create"})}
    corrected = {s.docs[f.path]["key"] for f in s.of("forms") if "edit" in (f.payload.get("modes") or {})}.union(*(writes(m, CORRECTS) for m in s.of("actions")))
    for model in sorted({*filter(None, added)} - corrected):
        yield f"{s.path[model].split('/')[-1]} models/{model}", f"is added by {added[model]} and never corrected"


def access_said_twice(s: Shipped):
    """32. A model and its module both say its access: the words of the module no longer count for it, so a right the module gives is gone."""
    for path, doc in s.docs.items():
        for name, group in ((doc["payload"].get("access") or {}).items() if doc["kind"] == "module" else ()):
            for model in group.get("models") or [] if isinstance(group, dict) else []:
                said = s.models.get(model, {}).get("access")   # filled from the module where the model says none
                if said is None or {*group} - {"models", "derived"} <= {*said}:
                    continue
                yield f"{s.path[model].split('/')[-1]} access", f"hides the access {name} of its module; say all of it here and take the model out there"


def filled_never_shown(s: Shipped):
    """25. What a person fills in once is shown nowhere afterwards."""
    shown = set().union(*(words(m.payload) for name in ("sources", "pages", "components") for m in s.of(name)))
    for (model, slug), forms in asked_in_forms(s).items():
        if not any(load for *_, load in forms) and not {slug, camel(slug), slug.removesuffix("-fa")} & shown:
            yield f"{forms[0][0]} {slug}", "is filled in and shown nowhere"


def shown_never_filled(s: Shipped):
    """26. A column stays empty for ever: no form, step or import writes its field."""
    given = set().union(written_in_code(), *(words(m.payload) for name in ("actions", "forms") for m in s.of(name)), *map(words, s.flows.values()),
        *(words({k: v for k, v in p.items() if k in ("import", "reminders", "workflow")}) for p in s.models.values()),
        *(words(d["payload"].get("seed") or {}) for d in s.docs.values()))
    kept = {k for k, p in s.models.items() if (((p.get("storage") or {}).get("adopt") or {}).get("write")) is False}   # tables that are only read
    for m, at, _, source, columns, _ in tables(s):
        for c in columns:
            if (of := s.field_of(source, str(c.get("key")))) and of[0] not in kept and not {of[1], camel(of[1]), pascal(of[1])} & given and not any(n in s.fields[of[0]][of[1]] for n in FILLED):
                yield f"{place(m)} {at}/{c['key']}", f"nothing fills '{of[1]}' of {of[0]}"


def handed_on(node) -> set[str]:
    """The texts an expression gives or puts together."""
    if isinstance(node, ast.Constant):
        return {node.value} if isinstance(node.value, str) else set()
    if isinstance(node, ast.BinOp):
        return handed_on(node.left) | handed_on(node.right)
    if isinstance(node, ast.IfExp):
        return handed_on(node.body) | handed_on(node.orelse)
    if isinstance(node, ast.Call) and path_of(node.func)[:1] and path_of(node.func)[0] in GIVES:
        return set().union(*map(handed_on, node.args[path_of(node.func)[0] == "if_":]))
    return set()


def sentences_in_one_language(s: Shipped):
    """27. A sentence written into an expression is English for every reader."""
    known = {w for of in s.choices.values() for c in of for w in c[:2]}
    known |= {k for m in s.held.values() for _, node in s.objects(m.payload) for k, v in node.items() if isinstance(v, dict) and "fa" in v}   # keys of `texts`
    for m in (*s.of("actions"), *s.of("sources")):
        for at, node in s.objects(m.payload):
            if at.rsplit("/", 1)[-1] not in ("values", "set", "compute", "columns") and "/computed/" not in at:
                continue
            for name, text in node.items():
                if isinstance(text, str) and "'" in text and name != "when" and not node.get("texts") and "fa" not in node:
                    for said in sorted(x for x in handed_on(parsed(text)) if SENTENCE.search(x) and x not in known):
                        yield f"{place(m)} {at}/{name}", f"says '{said.strip()}' in English to everybody"


def inner_numbers_in_texts(s: Shipped):
    """28. A text names a record by its inner number, which stands on no page."""
    for m in s.held.values():
        for at, node in s.objects(m.payload):
            for name, text in node.items():
                if isinstance(text, str) and INNER.search(text) and "isEmpty(" not in text and "coalesce(" not in text:
                    yield f"{place(m)} {at}/{name}", f"'{text[:60]}'"


def stored_words_in_messages(s: Shipped):
    """29. A refusal says the stored word of a field."""
    for m in s.of("actions"):
        for step, _ in steps(m.payload):
            given = step.get("parameters") or {}
            fields = s.fields.get(given.get("model") or s.docs[m.path]["key"], {})
            for at, node in objects(given.get("refuse") or [], "refuse"):
                for name in dict.fromkeys(NAMED.findall(node["en"])) if isinstance(node.get("en"), str) else ():
                    if (fields.get(name) or fields.get(slug_of(name)) or {}).get("choices"):
                        yield f"{place(m)} {step.get('as', '')}/{at}/{name}", f"'{node['en'][:70]}'"


def names_of_nothing(s: Shipped):
    """30. A text sends the reader to a button or page by a name nothing has."""
    said = [(path, at, node) for path, doc in s.docs.items() for at, node in s.objects(doc["payload"]) if isinstance(node.get("fa"), str)]
    plain = lambda t: " ".join(t.replace("\u200c", " ").split())
    known = {plain(n["fa"]) for *_, n in said} | {plain((d.get("title") or {}).get("fa", "")) for d in s.docs.values()}
    for path, at, node in said:
        for name in QUOTED.findall(node["fa"]):
            if not at.endswith("description") and "." not in name and plain(name) not in known:
                yield f"{path.split('/')[-1]} {at}", f"names «{name}»"
