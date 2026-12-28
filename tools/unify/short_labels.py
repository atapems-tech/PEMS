"""The labels, titles and filters of shorten.py: the same without each text that a default gives."""
from __future__ import annotations

import model_sections as ms
import readable as rd


def size(node) -> int:
    return len(rd.written(node))


def shorter(now, others):
    return min([now, *others], key=size)


def bare(one, whole, *texts: str):
    """The same without each of the texts that `whole` gives back."""
    for text in texts:
        less = {k: v for k, v in one.items() if k != text} if isinstance(one, dict) else one
        one = less if less != one and ms.same(whole(less), whole(one)) else one
    return one


def bare_options(line):
    return ({**line, "options": [bare(o, lambda x: ms.as_value(x, "label"), "label") for o in line["options"]]} if isinstance(line, dict)
        and isinstance(line.get("options"), list) else line)


def bare_field(field: dict) -> dict:
    """A field of a model without the title its name gives and the type and size it has anyway, its choices without the titles their values give."""
    out = ({**field, "choices": [bare(c, lambda x: ms.as_value(x, "title"), "title") for c in field["choices"]]} if isinstance(field.get("choices"), list)
        else field)
    return bare(out, ms.whole_field, "title", *ms.unsaid(field))


def short_column(m: ms.Model, written, names: dict | None):
    """The shortest way to write a column of a part."""
    full = m.part_column(written, names)
    if not isinstance(full, dict) or "key" not in full:
        return written
    if full["key"] == ms.BUTTONS_COLUMN["key"] and isinstance(full.get("actions"), list):
        return shorter(written, [rd.without(ms.BUTTONS_COLUMN, full)])
    rest = {k: v for k, v in rd.without(m.part_column(full["key"], names), full).items() if k != "key"}
    return shorter(written, [{ms.FIELD: full["key"], **rest} if rest else full["key"]])


def short_filter(m: ms.Model, written):
    full = m.filter_line(written)
    return bare_options(shorter(written, [rd.fold_line(full, m.filter_line, "name")]))


def short_labels(m: ms.Model, e: dict, names: dict) -> dict:
    """An entry of a page without the labels a default gives in its parts and its arguments."""
    def lines(default_of):
        return lambda fields: [shorter(f, [rd.fold_line(ms.line(f, default_of, "key"), default_of, "key")]) for f in fields]

    def part(p):
        given = p.get("inputs") if isinstance(p, dict) else None
        if isinstance(given, dict) and isinstance(given.get("columns"), list):
            given = {**given, "columns": [short_column(m, c, m.names_at(given.get("url"))) for c in given["columns"]]}
        if isinstance(given, dict) and p.get("component") == ms.FILTERS and isinstance(given.get("fields"), list):
            given = {**given, "fields": [short_filter(m, f) for f in given["fields"]]}
        return {**p, "inputs": given} if isinstance(given, dict) else p
    if isinstance(e.get("parts"), dict):
        parts = {name: [part(p) for p in some] if isinstance(some, list) else some for name, some in e["parts"].items()}
        e = {**e, "parts": ms.shown_parts(parts, lambda fields, source: lines(
            lambda n: m.detail_field(n, m.names_shown(source, names)))(fields))}
    if "record" in e:
        e = {**e, "record": lines(lambda n: m.detail_field(n, names))(e["record"])}
    if "columns" not in e and isinstance((e.get("args") or {}).get("fields"), list):
        e = {**e, "args": {**e["args"], "fields": lines(lambda n: m.label(n, names))(e["args"]["fields"])}}
    return e
