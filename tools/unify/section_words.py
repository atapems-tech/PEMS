"""The words the entries of a model share: standard texts, options, sizes, and what stands over a default. Standard library only."""
from __future__ import annotations

import json
import re
from pathlib import Path

FORM = "form"
DETAILS = "-details"


BLOCKS, TILES = "blocks", "tiles"   # a part that names no component: its texts and links, or the figures of one source


LIST = "list"   # the property of a part that shows the list of its entry: the component it is shown with
LIST_PAGE = "def:entity-list"
TITLED = "def:related-table"
FILTERS = "page-filters"
TABLE = "table"   # the property of a list that is no page: the component it is shown with, where a page names it (`def:<key>`)
ROOT = Path(__file__).resolve().parents[2]
INPUTS = json.loads((ROOT / "PEMS.Application/Definitions/definition-catalog.json").read_text(encoding="utf-8-sig"))["inputs"]
# the texts a grid heads a known column with
DEFAULT_TEXTS = json.loads((ROOT / "PEMS.UI.Abstractions/default-texts.json").read_text(encoding="utf-8-sig"))
for texts in (group for name, group in DEFAULT_TEXTS.items() if isinstance(group, dict) and name not in ("rowActionIcons", "flowActs")):
    for same, place in [(key, text) for key, text in texts.items() if isinstance(text, str)]:   # a text of another key: "columns.tagNumber" (DefaultTexts.cs)
        group, _, key = place.partition(".")
        texts[same] = DEFAULT_TEXTS[group][key]
STANDARD, WORDS, STATES = DEFAULT_TEXTS["columns"], DEFAULT_TEXTS["texts"], DEFAULT_TEXTS["states"]
ENDINGS = re.compile("(?<=.)(Text|Name|Id|Label)$")   # what a name says beside the field it shows: statusText, projectId


def inputs(key: str) -> set[str]:
    """The names the definition catalog declares for a part, with those of the parts it includes (CatalogInputs.cs)."""
    return set(INPUTS[key]["properties"]).union(*(inputs(k) for k in INPUTS[key].get("include", [])))


FILTERED = "filtered"   # what a part says that follows the filters of its page
PART = inputs("page.instance") | {"if", "each", "as"}   # what a part of a page says itself, the last three in a template; the rest is what it is given


def standard(name: str | None) -> dict | None:
    """The standard text of a name (StandardTexts.cs): `order-no`, `orderNo` and `orderNoText` are one name; None when there is none."""
    key = re.sub("[-_](.)", lambda c: c[1].upper(), name or "")
    return STANDARD.get(key) or STANDARD.get(ENDINGS.sub("", key))


def as_value(choice, label: str):
    """A choice without a text shows the value it holds."""
    held = isinstance(choice, dict) and label not in choice and choice.get("value")
    return {**choice, label: {"en": held, "fa": held}} if isinstance(held, str) else choice


def as_state(line):
    """A status, step or choice without a title has the standard text of its slug, a choice else the value it holds (StandardTexts.cs)."""
    text = isinstance(line, dict) and "title" not in line and STATES.get(line.get("slug"))
    return {**line, "title": text} if text else as_value(line, "title")


def with_options(line: dict) -> dict:
    return {**line, "options": [as_value(o, "label") for o in line["options"]]} if isinstance(line.get("options"), list) else line


def unsaid(field: dict) -> dict:
    """What a field of a model is when it does not say it (StandardTexts.cs): a text, and a decimal of 18 digits with 2 after the point."""
    kind = field.get("type", "text")
    return {} if "slug" not in field else {"type": "text"} if kind == "text" else {"precision": 18, "scale": 2} if kind == "decimal" else {}


def whole_field(field: dict) -> dict:
    """A field with its title, type and size: without a title it has the standard text of its name."""
    out = {**unsaid(field), **field}
    out = {**out, "title": text} if "title" not in field and (text := standard(field.get("slug") or field.get("name"))) else out
    return {**out, "choices": [as_state(c) for c in out["choices"]]} if isinstance(out.get("choices"), list) else out


def norm(obj) -> str:
    """A document as one text; equal texts mean the same."""
    return json.dumps(told(obj), ensure_ascii=False, sort_keys=True, separators=(",", ":"))


def told(node):
    """The document without the posted values a new record is given by their own name: a step starts with every posted value (StepsAction.Run.cs)."""
    if isinstance(node, list):
        return [told(x) for x in node]
    if not isinstance(node, dict):
        return node
    if node.get("handler") == "record.create" and isinstance(node.get("values"), dict):
        values = {k: v for k, v in node["values"].items() if v != f"field:{k}"}
        node = {k: v for k, v in node.items() if k != "values"} | ({"values": values} if values else {})
    return {k: told(v) for k, v in node.items()}


def same(a, b) -> bool:
    return norm(a) == norm(b)


def size(node) -> int:
    """The number of values: a part, a list and a plain value count one each."""
    return 1 + sum(map(size, node.values() if isinstance(node, dict) else node)) if isinstance(node, (dict, list)) else 1


def over(default: dict, written: dict) -> dict:
    """What is written wins over the default, property by property; null takes a default away."""
    out = {**default, **written}
    return {k: v for k, v in out.items() if v is not None}


def details_of(key: str) -> str:
    return key[:-len(DETAILS)] if key.endswith(DETAILS) and len(key) > len(DETAILS) else key


def line(written, default_of, name: str) -> dict:
    """A line is a name alone, or an object with what differs from the default of that name."""
    return default_of(written) if isinstance(written, str) else own_choices(over(default_of(written.get(name)), written), written)


def own_choices(line: dict, written: dict) -> dict:
    """A line that says where its choices come from, or that offers none, leaves out the list its field gives; a multiSelect that searches keeps it."""
    kind = str(line.get("kind")).lower()
    own = (written.get("options") or written.get("optionsSource") or written.get("kind") and kind not in ("select", "radio", "multiselect")
           or written.get("searchSource") and kind != "multiselect")
    return {k: v for k, v in line.items() if k != "optionsFrom"} if own and "optionsFrom" not in written else line


def names_of(parameters: dict) -> dict:
    """The names a source gives besides the fields: the text of a lookup, a second name of a field."""
    names = {x.get("name"): x.get("field") for x in parameters.get("lookups") or [] if isinstance(x, dict)}
    if isinstance(parameters.get("as"), dict):
        names.update({k: v for k, v in parameters["as"].items() if isinstance(v, str)})
    return names


def provider_of(entry: dict) -> str:
    """The provider of a source as it is written: one that names none works its `stages` out, counts its `measures`, or gives the rows of a model."""
    given = entry.get("parameters") if isinstance(entry.get("parameters"), dict) else entry
    return (entry.get("provider")
        or ("rows-pipeline" if given.get("stages") is not None else "record-aggregate" if given.get("measures") is not None else "record"))


def parts_of(regions) -> list[dict]:
    """Every part of the regions of a page."""
    return [p for parts in regions.values() if isinstance(parts, list) for p in parts if isinstance(p, dict)] if isinstance(regions, dict) else []


def shown_columns(columns: list, place: dict) -> list:
    """`"buttonsShown": false` leaves out the column of the buttons, however it is written."""
    return [c for c in columns if not (isinstance(c, dict) and isinstance(c.get("actions"), list))] if place.get("buttonsShown") is False else columns
