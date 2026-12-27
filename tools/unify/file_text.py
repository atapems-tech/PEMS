"""A definition as the text of its file: one layout, and a change that touches no other line. Standard library only."""
from __future__ import annotations

import json
import re

import convert as cv
import model_sections as ms

# ------------------------------------------------------------------------------------------------------------------------------ the files
def written(node, room: int = 170, indent: str = "") -> str:
    """JSON with one line for what fits in it, so a column, a field or a button reads as one line."""
    if not isinstance(node, (dict, list)) or not node:
        return json.dumps(node, ensure_ascii=False)
    pairs = isinstance(node, dict)
    if indent.count("  ") >= 2 or indent and pairs and {*node} <= {"fa", "en"}:   # the envelope and the sections are always open, a text is not
        items = ([f"{json.dumps(k, ensure_ascii=False)}: {written(v, 10**9, '    ')}" for k, v in node.items()] if pairs
            else [written(v, 10**9, "    ") for v in node])
        line = ", ".join(items)
        if len(indent) + len(line) + 4 <= room:
            return f"{{ {line} }}" if pairs else f"[{line}]"
    inner = indent + "  "
    items = [f"{json.dumps(k, ensure_ascii=False)}: {written(v, room, inner)}" for k, v in node.items()] if pairs else [written(v, room, inner) for v in node]
    return ("{" if pairs else "[") + "\n" + ",\n".join(inner + i for i in items) + "\n" + indent + ("}" if pairs else "]")


def as_before(text: str, doc: dict) -> str:
    """The document written the way its file is: one value on a line, or lines for what fits."""
    plain = json.dumps(json.loads(text), ensure_ascii=False, indent=2) == text.rstrip()
    return (json.dumps(doc, ensure_ascii=False, indent=2) if plain else written(doc)) + "\n"


def without_screens(text: str, keys: list[str]) -> str:
    """The file of a module whose `contents` no longer lists these screens; the rest of the text stays as it is."""
    doc = json.loads(text)
    doc["payload"]["contents"]["screens"] = [k for k in doc["payload"]["contents"]["screens"] if k not in keys]
    start = text.index('"screens"', text.index('"contents"'))
    end = text.index("]", start)
    part = text[start:end]
    for key in keys:
        part = re.sub(r'"%s"\s*,\s*|,\s*"%s"(?=\s*$)|"%s"' % ((re.escape(key),) * 3), "", part, count=1)
    text = text[:start] + part + text[end:]
    if not ms.same(json.loads(text), doc):
        raise cv.ConvertError(f"the screens {keys} could not be taken out of the module {doc['key']}")
    return text


def without_members(text: str, gone: set[tuple[str, str]]) -> str:
    """The file of a container without these members; the rest of the text stays as it is."""
    doc, decoder = json.loads(text), json.JSONDecoder()

    def cut(name: str, value) -> None:
        nonlocal text
        for hit in re.finditer(re.escape(json.dumps(name, ensure_ascii=False)) + r"\s*:\s*", text):
            found, end = decoder.raw_decode(text, hit.end())
            if found == value:
                rest, head = text[end:], text[:hit.start()].rstrip()
                text = (head + (re.sub(r"^\s*,", "", rest) if re.match(r"\s*,", rest) else rest) if not head.endswith(",") or re.match(r"\s*,", rest)
                    else head[:-1] + rest)
                return
        raise cv.ConvertError(f"{name} was not found in {doc['key']}")

    for section, key in sorted(gone):
        cut(key, doc["payload"][section].pop(key))
        if not doc["payload"][section]:
            cut(section, doc["payload"].pop(section))
    if not ms.same(json.loads(text), doc):
        raise cv.ConvertError(f"the members {sorted(gone)} could not be taken out of {doc['key']}")
    return text
