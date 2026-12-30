#!/usr/bin/env python3
"""What a definition or a component can be given, read from the catalog the editor shows.

    python tools/definitions/inputs.py action:record.save     # one entry: its inputs, types, defaults, texts and a shipped example
    python tools/definitions/inputs.py record.save            # the same; the group in front may be left out
    python tools/definitions/inputs.py postpone               # a word: every entry, input or text that holds it
    python tools/definitions/inputs.py badge                  # a component of PEMS.UI
    python tools/definitions/inputs.py                        # every key

Inputs of definitions come from PEMS.Application/Definitions/definition-catalog.json, inputs of components from the snapshots in PEMS.UI.Tests/Manifests.
Standard library only.
"""
from __future__ import annotations

import json
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parents[2]
CATALOG = ROOT / "PEMS.Application" / "Definitions" / "definition-catalog.json"
SHIPPED = ROOT / "PEMS.Persistence" / "Definitions" / "System"
MANIFESTS = ROOT / "PEMS.UI.Tests" / "Manifests"
UI_KEYS = ROOT / "PEMS.UI" / "Rendering" / "UiKeys.cs"
REF = "#/inputs/"
LONGEST_EXAMPLE = 1200


def load(path: pathlib.Path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def text(part: dict) -> str:
    return (part.get("description") or {}).get("en", "")


def inputs_of(catalog: dict, key: str) -> dict:
    """The inputs of an entry with those of the entries it includes; its own win."""
    entry, found = catalog.get(key, {}), {}
    shared = entry.get("include", [])
    for other in [shared] if isinstance(shared, str) else shared:
        found.update(inputs_of(catalog, other))
    return {**found, **entry.get("properties", {})}


def named(keys, word: str) -> list[str]:
    """The key itself, or the keys that are it with a group in front (action:, source:)."""
    return [k for k in keys if k == word] or [k for k in keys if k.split(":", 1)[-1] == word]


def holding(catalog: dict, word: str) -> list[str]:
    word, lines = word.lower(), []
    for key, entry in catalog.items():
        if word in key.lower() or word in text(entry).lower():
            lines.append(f"{key}: {text(entry)}")
        lines += [f"{key} > {name}: {text(part)}" for name, part in entry.get("properties", {}).items() if word in name.lower() or word in text(part).lower()]
    return lines


def type_of(part: dict) -> str:
    kind = part.get("type") or ""
    kind = "|".join(kind) if isinstance(kind, list) else kind
    ref = part.get("$ref") or (part.get("items") or {}).get("$ref") or ""
    if ref.startswith(REF):
        return f"{'list of ' if kind == 'array' else ''}{ref[len(REF):]}"
    if "enum" in part:
        return "one of " + ", ".join(str(v) for v in part["enum"])
    return kind or ", ".join(k for k in ("oneOf", "anyOf") if k in part) or "any"


def line(name: str, part: dict, required: bool) -> str:
    marks = ["required"] if required else []
    marks += [f"default {json.dumps(part['default'], ensure_ascii=False)}"] if "default" in part else []
    marks += [f"{word} {part[word]}" for word in ("minimum", "maximum") if word in part]
    return f"  {name} ({'; '.join([type_of(part), *marks])}) {text(part)}".rstrip()


def objects(node, under: str = ""):
    """Every object of a definition with the name it stands under; the entries of a list stand under the name of the list."""
    if isinstance(node, dict):
        yield under, node
        for name, child in node.items():
            yield from objects(child, name)
    elif isinstance(node, list):
        for child in node:
            yield from objects(child, under)


def example(catalog: dict, key: str, documents) -> tuple[str, dict] | None:
    """A shipped use of the entry, the one with the most inputs that is still short."""
    group, _, word = key.partition(":")
    known = set(inputs_of(catalog, key))
    owner = {"action": "handler", "source": "provider"}.get(group) if word else None
    names = {name for entry in catalog.values() for name, part in entry.get("properties", {}).items() if type_of(part).removeprefix("list of ") == key}
    best = None
    for where, document in documents:
        for under, node in objects(document):
            fits = node.get(owner) == word if owner else under in names and node and set(node) <= known
            if fits and len(json.dumps(node, ensure_ascii=False)) <= LONGEST_EXAMPLE and (best is None or len(node) > len(best[1])):
                best = where, node
    return best


def shipped():
    for path in sorted(SHIPPED.rglob("*.json")):
        yield path.relative_to(SHIPPED).as_posix(), load(path)


def entry_lines(catalog: dict, key: str, documents) -> list[str]:
    lines = [f"{key}: {text(catalog[key])}"]
    lines += [line(name, part, part.get("required") is True) for name, part in inputs_of(catalog, key).items()]
    found = example(catalog, key, documents)
    return lines + ([f"  example, {found[0]}:", json.dumps(found[1], ensure_ascii=False, indent=2)] if found else ["  no short example is shipped"])


def component_lines(manifest: dict) -> list[str]:
    options = manifest.get("options") or {}
    lines = [f"component {manifest['key']} ({manifest.get('category', '')})"]
    lines += [line(name, part, name in options.get("required", [])) for name, part in options.get("properties", {}).items()]
    return lines + [f"  {p['name']} ({p['type']}, {p['kind']})" for p in manifest.get("parameters", []) if p.get("kind") != "option"]


def main(words: list[str]) -> int:
    sys.stdout.reconfigure(encoding="utf-8")
    catalog = load(CATALOG)["inputs"]
    components = re.findall(r'const string \w+ = "([^"]+)"', UI_KEYS.read_text(encoding="utf-8-sig"))
    if not words:
        print("\n".join([*catalog, *(f"component {key}" for key in components)]))
        return 0
    word, answer = " ".join(words), []
    for key in named(catalog, word):
        answer += entry_lines(catalog, key, shipped())
    if word in components:
        manifest = MANIFESTS / f"{word}.json"
        answer += component_lines(load(manifest)) if manifest.exists() else \
            [f"component {word}: it has no snapshot; its inputs are the public properties of its options in PEMS.UI, and the editor lists them (/p/definition-studio)"]
    answer = answer or holding(catalog, word)
    print("\n".join(answer) if answer else f"nothing holds '{word}'; without a word every key is listed")
    return 0 if answer else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
