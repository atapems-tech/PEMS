"""Every input of the definition catalog has its place in the definition editor, or a written reason why not.

    python tools/definitions/editor_places.py             what has no place, 1 when there is any
    python tools/definitions/editor_places.py --only source:rows   only the lines whose place starts so
    python tools/definitions/editor_places.py --shipped   what the shipped definitions say that the catalog does not allow

The editor works from the catalog, so an input has a place when
- its section names a tab of the editor (`tab`), and that tab shows its sections (the shared piece `sections` with the kind and the tab);
- the way to it is declared: a type, the `items` of a list, the `properties` or `additionalProperties` of an object, a `$ref`, or a `select`;
- it has a title (`inputName.*` of default-texts.json) and a description, both in English and Persian, and so have its fixed values (`choiceName.*`).
A line that is only edited as text says why: `asText` with `en` and `fa`; what stands under it needs no place of its own.
"""
import argparse
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
CATALOG = ROOT / "PEMS.Application/Definitions/definition-catalog.json"
TEXTS = ROOT / "PEMS.UI.Abstractions/default-texts.json"
SHIPPED = ROOT / "PEMS.Persistence/Definitions"
PIECE = "sections"
SIMPLE = {"string", "number", "integer", "boolean"}


def types(line):
    kind = line.get("type")
    return {t for t in (kind if isinstance(kind, list) else [kind]) if t and t != "null"}


def resolve(catalog, line):
    for _ in range(8):
        if not isinstance(line, dict) or not str(line.get("$ref", "")).startswith("#/"):
            break
        found = catalog
        for name in line["$ref"][2:].split("/"):
            found = found.get(name.replace("~1", "/").replace("~0", "~"), {}) if isinstance(found, dict) else {}
        line = found
    return line if isinstance(line, dict) else {}


def said(text):
    return isinstance(text, dict) and all(isinstance(text.get(c), str) and text[c].strip() for c in ("en", "fa"))


def inner(line):
    """The lines under a line, each with the name of its step."""
    for name, held in (line.get("properties") or {}).items():
        yield "/" + name, name, held
    for word, step in (("additionalProperties", "/*"), ("items", "/0")):
        if isinstance(line.get(word), dict):
            yield step, None, line[word]


def every(node):
    """Every object in a part of the catalog."""
    if isinstance(node, dict):
        yield node
    for held in node.values() if isinstance(node, dict) else node if isinstance(node, list) else []:
        yield from every(held)


def closed(catalog, line):
    """Why the editor has no way into a value of this line; None when it has one."""
    if "select" in line or said(line.get("asText")):
        return None
    whole = resolve(catalog, line)
    kinds = types(whole)
    if "select" in whole or said(whole.get("asText")):
        return None
    if not kinds and whole.get("properties") is None:
        return "no type"
    if "object" in kinds and whole.get("properties") is None and not isinstance(whole.get("additionalProperties"), dict):
        return "an object, but not what is in it"
    if "array" in kinds and not whole.get("items"):
        return "a list, but not of what"
    return None


def reached(catalog):
    """The entries of `inputs` a definition comes to from one of the four kinds."""
    inputs, seen, todo = catalog["inputs"], set(), list(catalog["kinds"].values())
    while todo:
        line = todo.pop()
        if not isinstance(line, dict):
            continue
        names = list(line.get("include") or [])
        if str(line.get("$ref", "")).startswith("#/"):
            if line["$ref"].startswith("#/inputs/"):
                names.append(line["$ref"][len("#/inputs/"):])
            elif line["$ref"] not in seen:
                seen.add(line["$ref"])
                todo.append(resolve(catalog, line))
        for word in ("select", "inline"):
            if isinstance(line.get(word), dict):
                names += [key for key in inputs if key.startswith(line[word]["in"])]
        for name in names:
            if name in inputs and name not in seen:
                seen.add(name)
                todo.append(inputs[name])
        todo += [held for _, _, held in inner(line)]
    return seen


def without_a_place(catalog, texts, tabs):
    """(place, what is missing) of every line of the catalog; `tabs` holds the (kind, tab) pairs the editor shows. A kind that stands inside another one
    (the workflows of a model) is shown where the other one holds it."""
    inside = {str(resolve(catalog, line).get("$ref") or line.get("$ref")) for line in every(catalog["kinds"])}
    found, titles, choices = [], {}, {}

    def lines(line, at, name):
        if not isinstance(line, dict):
            return
        why = closed(catalog, line)
        if why:
            found.append((at, why))
        if name is not None:
            titles.setdefault(name, at)
            if not said(line.get("description")) and not said(resolve(catalog, line).get("description")):
                found.append((at, "no description"))
        for value in line.get("enum") or []:
            if isinstance(value, str) and re.search("[A-Za-z]", value):
                choices.setdefault((name, value), at)
        if said(line.get("asText")):
            return
        for step, inside, held in inner(line):
            lines(held, at + step, inside)

    for kind, whole in catalog["kinds"].items():
        for section, line in whole["properties"].items():
            tab = line.get("tab")
            if f"#/kinds/{kind}" not in inside and (kind, tab) not in tabs:
                found.append((f"{kind}/{section}", f"the editor shows no tab '{tab}' of a {kind}" if tab else "no tab"))
            lines(line, f"{kind}/{section}", section)
    for group in ("definitions", "inputs"):
        for key, line in catalog[group].items():
            lines(line, key, None)
    known = reached(catalog)
    found += [(key, "no part of a definition leads to it") for key, line in catalog["inputs"].items() if key not in known and not said(line.get("asText"))]

    def text(name):
        group, key = "texts", name   # a text two places share is written once, the other says where: "columns.status"
        for _ in range(4):
            value = (texts.get(group) or {}).get(key)
            if not isinstance(value, str):
                return said(value)
            group, _, key = value.partition(".")
        return False

    found += [(at, f"no title inputName.{name}") for name, at in titles.items() if not text("inputName." + name)]
    found += [(at, f"no title choiceName.{value}") for (name, value), at in choices.items()
              if not text(f"choiceName.{name}.{value}") and not text("choiceName." + value)]
    return found


def tabs_of(pages):
    """The (kind, tab) pairs of the shared piece that shows the sections of a tab."""
    pairs = set()

    def walk(node):
        if isinstance(node, dict):
            given = node.get("with")
            if node.get("use") == PIECE and isinstance(given, dict):
                pairs.add(((str(given.get("shown")).split(":") + [""])[1], given.get("tab")))   # "core:model:..."
            for held in node.values():
                walk(held)
        elif isinstance(node, list):
            for held in node:
                walk(held)

    for page in pages:
        walk(page)
    return pairs


def whole_line(catalog, line):
    """A line with the inputs of the entries it includes."""
    line = resolve(catalog, line)
    if not line.get("include"):
        return line
    names, inline = {}, line.get("inline")
    for other in line["include"]:
        held = whole_line(catalog, catalog["inputs"].get(other, {}))
        names.update(held.get("properties") or {})
        inline = inline or held.get("inline")
    return {**line, "properties": {**names, **(line.get("properties") or {})}, **({"inline": inline} if inline else {})}


def chosen_by(catalog, inline, value):
    """The inputs of what a part names (its handler, provider or component), else of what it is without a name; None when nobody declares them."""
    named = value.get(inline["by"]) or next((key for name, key in inline.get("when", {}).items() if name in value), None) or inline.get("else")
    return whole_line(catalog, catalog["inputs"][inline["in"] + named]) if named and inline["in"] + str(named) in catalog["inputs"] else None


def refused(catalog, given, value, at, depth=0):
    """What CatalogCheck of the program refuses in a value of a line; a shared piece in place of a value is left out."""
    line = whole_line(catalog, given)
    if value is None or depth > 24 or isinstance(value, dict) and ("use" in value or set(value) == {"each", "part"}) or isinstance(value, str) and re.fullmatch(r"\{\w+\}", value):
        return
    kind = {bool: "boolean", str: "string", int: "integer", float: "number", list: "array", dict: "object"}[type(value)]
    allowed = types(line)
    if kind == "string" and (line.get("short") or given.get("short")) and "object" in allowed:
        return   # a name that stands for the whole part
    if allowed and kind not in allowed and not (kind == "integer" and "number" in allowed):
        yield at, f"{kind} where {' or '.join(sorted(allowed))} is declared"
        return
    if line.get("enum") and value not in line["enum"]:
        yield at, f"'{value}' is none of its values"
    if isinstance(value, list) and isinstance(line.get("items"), dict):
        items = {"short": given.get("short") or line.get("short"), **line["items"]} if given.get("short") or line.get("short") else line["items"]
        for i, held in enumerate(value):
            yield from refused(catalog, items, held, f"{at}/{i}", depth + 1)
    if isinstance(value, dict) and (line.get("properties") is not None or isinstance(line.get("additionalProperties"), dict)):
        names, others = dict(line.get("properties") or {}), line.get("additionalProperties")
        if isinstance(line.get("inline"), dict):   # the inputs of what the part names stand on the part itself
            chosen = chosen_by(catalog, line["inline"], value)
            names = {**((chosen or {}).get("properties") or {}), **names}
            others = others if chosen else True
        for name, held in value.items():
            if held is None or name == "let":
                continue   # nothing is said, or a name for a piece of this place
            if isinstance((names.get(name) or {}).get("select"), dict):
                chosen = names[name]["select"]
                yield from refused(catalog, catalog["inputs"].get(chosen["in"] + str(value.get(chosen["by"])), {}), held, f"{at}/{name}", depth + 1)
            elif name in names:
                yield from refused(catalog, names[name], held, f"{at}/{name}", depth + 1)
            elif isinstance(others, dict):
                yield from refused(catalog, others, held, f"{at}/{name}", depth + 1)
            elif others is not True:
                yield f"{at}/{name}", "is not declared"


def shipped():
    for path in sorted(SHIPPED.rglob("*.json")):
        try:
            document = json.loads(path.read_text(encoding="utf-8-sig"))
        except ValueError:
            continue
        if isinstance(document, dict) and isinstance(document.get("payload"), dict):
            yield path.name, document


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--only", default="")
    parser.add_argument("--shipped", action="store_true")
    args = parser.parse_args()
    catalog = json.loads(CATALOG.read_text(encoding="utf-8-sig"))
    if args.shipped:
        found = [(name, f"{at}: {why}") for name, document in shipped() if document.get("kind") in catalog["kinds"]
                 for at, why in refused(catalog, catalog["kinds"][document["kind"]], document["payload"], "")]
    else:
        texts = json.loads(TEXTS.read_text(encoding="utf-8-sig"))
        found = without_a_place(catalog, texts, tabs_of(document for _, document in shipped()))
    found = [(at, why) for at, why in found if at.startswith(args.only)]
    for at, why in found:
        print(f"{at}: {why}")
    print(f"editor places: {len(found)} without")
    return 1 if found else 0


if __name__ == "__main__":
    sys.exit(main())
