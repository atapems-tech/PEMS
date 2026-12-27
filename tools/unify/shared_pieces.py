#!/usr/bin/env python3
"""What a container writes once and uses in several places, the same rules as PEMS.Application/Definitions/SharedPieces.cs.

    python tools/unify/shared_pieces.py --blocks 10 [text]                       # the largest blocks that stand in several places of one container (whose
    file name holds the text)
    python tools/unify/shared_pieces.py --share <file> <name> <pointer> [...]    # makes the block at the first pointer the piece <name>, and uses it at every
    pointer with what differs there
    python tools/unify/shared_pieces.py --module <module> <name> <file>:<pointer> [...]   # the same for blocks of several files: the piece goes into the module
    python tools/unify/shared_pieces.py --access <module> <group> <model> [...]  # the access of these models, equal in all, goes into the module

- `shared` gives a piece a name; `{ "use": "name" }` stands for it, a list goes into the list it is used in;
- what stands beside `use` differs: an object goes into the object of the piece, another value takes its place, null takes a line away;
- `"more": { "fields": [...] }` beside `use`: that list of the piece goes on with these entries, also deeper in it (`"more": { "save": { "steps": [...] } }`);
- `with` fills `{word}` in the piece; a text that is only `{word}` becomes the value itself;
- `{ "each": [...], "part": {...} }` in a list is the part once per entry, filled with the entry;
- `let` names an expression, read as `let.name` in the object that says it and in all it holds;
- `{ "use": "module.name" }` is the piece `name` of the section `shared` of that module, for all its containers. Inside it another piece is named with its
  module too;
- a model that writes no `access` has the one the section `access` of its module gives it: { "group": { "models": [keys], ...access } }.

In Git Bash write a pointer without its first slash. A block is shared only when the container gives the same definitions as before. Standard library only.
"""
from __future__ import annotations

import argparse
import copy
import functools
import json
import re
import sys
from collections import defaultdict
from pathlib import Path

SHARED, USE, WITH, EACH, PART, LET, MORE, ACCESS, MODELS = "shared", "use", "with", "each", "part", "let", "more", "access", "models"
LET_NAME = re.compile(r"\blet\.([A-Za-z][A-Za-z0-9-]*)")


def is_more(node) -> bool:
    """The text of a button called more is no list that goes on."""
    return isinstance(node, dict) and node != {} and all(isinstance(v, (dict, list)) for v in node.values())


def is_use(node) -> bool:
    return isinstance(node, dict) and isinstance(node.get(USE), str)


def is_repeat(node) -> bool:
    return isinstance(node, dict) and len(node) == 2 and isinstance(node.get(EACH), list) and isinstance(node.get(PART), dict)


def holds(node) -> bool:
    if isinstance(node, dict):
        return is_use(node) or is_repeat(node) or isinstance(node.get(LET), dict) or any(map(holds, node.values()))
    return isinstance(node, list) and any(map(holds, node))


def of_modules(containers) -> dict:
    """What the modules among the containers give: { "module.name": piece }, and { "access:module.model": access }."""
    out = {}
    for payload, key in ((c["payload"], c["key"]) for c in containers if c["kind"] == "module"):
        out |= {f"{key}.{name}": piece for name, piece in (payload.get(SHARED) or {}).items()}
        for group in (payload.get(ACCESS) or {}).values():
            for model in group[MODELS]:
                if not model.startswith(key + ".") and model not in payload["contents"][MODELS] or of(model) in out:
                    raise ValueError(f"{key}: access names '{model}', which is no model of the module or stands in two groups")
                out[of(model)] = {k: v for k, v in group.items() if k != MODELS}
    return out


def of(model: str) -> str:
    return f"access:{model}"


@functools.lru_cache(maxsize=1)
def on_disk() -> dict:
    folder = Path(__file__).resolve().parents[2] / "PEMS.Persistence/Definitions/System/module"
    return of_modules([json.loads(p.read_text(encoding="utf-8-sig")) for p in sorted(folder.glob("*/*.json"))])


def uses_pieces(payload) -> bool:
    """Whether something in the payload is written with a piece or a value of its own."""
    if isinstance(payload, dict):
        return bool({SHARED, USE, LET} & payload.keys()) or any(map(uses_pieces, payload.values()))
    return isinstance(payload, list) and any(map(uses_pieces, payload))


def whole(container: dict, modules: dict | None = None) -> dict:
    """The container with every piece written out; the container itself when it uses none. `modules`: the pieces of the modules, else those on disk."""
    payload, modules = container["payload"], on_disk() if modules is None else modules
    given = modules.get(of(container["key"])) if container["kind"] == "model" and ACCESS not in payload else None
    if given is not None:
        payload = {**payload, ACCESS: given}
    elif SHARED not in payload and not holds(payload):
        return container
    pieces = {**modules, **(payload.get(SHARED) or {})}
    return {**container, "payload": {k: read(v, pieces, ()) for k, v in payload.items() if k != SHARED}}


def read(node, pieces: dict, within: tuple):
    if is_use(node):
        return read_use(node, pieces, within)
    if is_repeat(node):
        raise ValueError("each with part stands in a list")
    if isinstance(node, dict):
        return named(read_object(node, pieces, within), node.get(LET))
    if not isinstance(node, list):
        return node
    out = []
    for entry in node:
        made = [read(filled(entry[PART], words), pieces, within) for words in entry[EACH]] if is_repeat(entry) else [read(entry, pieces, within)]
        for one in made:
            out.extend(one) if isinstance(one, list) and (is_use(entry) or is_repeat(entry)) else out.append(one)
    return out


def read_object(node: dict, pieces: dict, within: tuple) -> dict:
    return {k: read(v, pieces, within) for k, v in node.items() if not (k == LET and isinstance(v, dict))}


def read_use(use: dict, pieces: dict, within: tuple):
    name = use[USE]
    if name not in pieces:
        raise ValueError(f"'{name}' is not a piece of shared, here or in the module it names")
    if name in within:
        raise ValueError(f"the piece '{name}' uses itself")
    within = (*within, name)
    said = filled(pieces[name], use.get(WITH) or {})
    more = use[MORE] if is_more(use.get(MORE)) else {}
    differs = {k: v for k, v in use.items() if k not in (USE, WITH) and not (more and k == MORE)}
    if not differs and not more:
        return read(said, pieces, within)
    if not isinstance(said, dict):
        raise ValueError(f"the piece '{name}' is no object, so nothing can differ from it")
    if is_use(said):
        said = read(said, pieces, within)
    let = over(said.get(LET) if isinstance(said.get(LET), dict) else {}, differs.get(LET) if isinstance(differs.get(LET), dict) else {})
    made = over(read_object(said, pieces, within), read_object(differs, pieces, within))
    return named(gone_on(made, read_object(more, pieces, within)), let)


def gone_on(made: dict, more: dict) -> dict:
    """The piece whose lists go on with what `more` says."""
    out = dict(made)
    for name, value in more.items():
        held = out.get(name)
        if held is None:
            out[name] = value
        elif isinstance(held, dict) and isinstance(value, dict):
            out[name] = gone_on(held, value)
        elif isinstance(held, list) and isinstance(value, list):
            out[name] = [*held, *value]
        else:
            raise ValueError(f"more goes on with a list, and '{name}' of the piece is none")
    return out


def named(node: dict, let) -> dict:
    if not isinstance(let, dict) or not let:
        return node

    def say(text: str, within: tuple = ()) -> str:   # a name may stand before or after the names it uses; one that means itself stays as it stands
        return LET_NAME.sub(lambda m: f"({say(let[m[1]], (*within, m[1]))})" if m[1] in let and m[1] not in within else m[0], text)
    return texts(node, say)


def texts(node, change):
    if isinstance(node, dict):
        return {k: texts(v, change) for k, v in node.items()}
    if isinstance(node, list):
        return [texts(v, change) for v in node]
    return change(node) if isinstance(node, str) else node


def over(base: dict, differs: dict) -> dict:
    out = dict(base)
    for name, value in differs.items():
        if value is None:
            out.pop(name, None)
        else:
            out[name] = over(out[name], value) if isinstance(value, dict) and isinstance(out.get(name), dict) else value
    return out


def filled(piece, words: dict):
    def say(text: str) -> str:
        for name, value in words.items():
            if not isinstance(value, (dict, list)) and value is not None:
                text = text.replace("{" + name + "}", json.dumps(value) if isinstance(value, (bool, int, float)) else value)
        return text
    if isinstance(piece, dict):
        return {say(k): filled(v, words) for k, v in piece.items()}
    if isinstance(piece, list):
        return [filled(v, words) for v in piece]
    if not isinstance(piece, str):
        return copy.deepcopy(piece)
    alone = piece[1:-1] if piece[:1] == "{" and piece[-1:] == "}" else None
    return copy.deepcopy(words[alone]) if alone in words else say(piece)


def kept(before: dict, now: dict) -> dict:
    """The container `now`, written out, with the pieces `before` shares where it used them: each piece says what now stands in its place."""
    shared, made = before["payload"].get(SHARED) or {}, {}

    def go(old, new):
        if is_use(old):
            name = old[USE]
            said = made.get(name) if name in shared else on_disk().get(name)
            if said is None and name in shared and set(old) == {USE}:
                said = made[name] = go(shared[name], new)
            differs = None if said is None else differing(read(said, {**on_disk(), **made}, ()), new)
            return new if differs is None else {USE: name, **differs}
        if isinstance(old, dict) and isinstance(new, dict):
            return {k: go(old[k], v) if k in old else v for k, v in new.items()}
        return [go(a, b) for a, b in zip(old, new)] if isinstance(old, list) and isinstance(new, list) and len(old) == len(new) else new
    payload = {k: go(before["payload"].get(k), v) for k, v in without_given(before, now)["payload"].items()}
    if made:
        head = next(iter(payload))
        payload = {head: payload.pop(head), SHARED: {k: made[k] for k in shared if k in made}, **payload}
    new = {**now, "payload": payload}
    if whole(new)["payload"] != now["payload"]:
        raise ValueError("the container would not say the same")
    return new


def without_given(written: dict, now: dict) -> dict:
    """The container `now` without the access its module gives it, when `written` leaves it to the module and nothing changed it."""
    if ACCESS in written["payload"] or now["payload"].get(ACCESS) != whole(written)["payload"].get(ACCESS):
        return now
    return {**now, "payload": {k: v for k, v in now["payload"].items() if k != ACCESS}}


def access_in_module(module: dict, models: list[dict], group: str) -> dict[str, dict]:
    """The models without their access, which is equal in all, and the module with it as `group`; by key."""
    said = whole(models[0])["payload"][ACCESS]
    if any(whole(m)["payload"].get(ACCESS) != said for m in models):
        raise ValueError("the models do not say the same access")
    payload = dict(module["payload"])
    groups = dict(payload.pop(ACCESS, {}))
    if group in groups and {k: v for k, v in groups[group].items() if k != MODELS} != said:
        raise ValueError(f"the module has another access '{group}' already")
    groups[group] = {MODELS: sorted({*(groups.get(group) or {}).get(MODELS, []), *(m["key"] for m in models)}), **said}
    payload = {k: v for name, part in payload.items() for k, v in ({name: part, ACCESS: groups} if name == "contents" else {name: part}).items()}
    made = {**module, "payload": {ACCESS: groups, **payload} if ACCESS not in payload else payload}
    given = of_modules([made])
    out = {m["key"]: {**m, "payload": {k: v for k, v in m["payload"].items() if k != ACCESS}} for m in models}
    for model in models:
        if whole(out[model["key"]], {**on_disk(), **given})["payload"] != whole(model)["payload"]:
            raise ValueError(f"{model['key']} would not say the same")
    return {**out, module["key"]: made}


def differing(base, now):
    """What stands beside `use` so that the piece `base` becomes `now`; None when nothing short says it."""
    if base == now:
        return {}
    if not (isinstance(base, dict) and isinstance(now, dict)):
        return None
    if any(v is None for v in now.values()) or USE in now or WITH in now:
        return None
    out, more = {k: None for k in base if k not in now}, {}
    for name, value in now.items():
        if name not in base:
            out[name] = value
        elif base[name] != value:
            if isinstance(value, list) and base[name] and isinstance(base[name], list) and value[:len(base[name])] == base[name]:
                more[name] = value[len(base[name]):]
                continue
            inner = differing(base[name], value) if isinstance(value, dict) and isinstance(base[name], dict) else None
            if inner and MORE in inner:
                more[name] = inner.pop(MORE)
                if not inner:
                    continue
            out[name] = value if inner is None else inner
    if gone_on(over(base, out), more) != now or more and MORE in now:
        return None
    return {**out, MORE: more} if more else out


def at(node, pointer: str):
    """The node that holds the end of a pointer, and the name or place of the end in it."""
    parts = [p.replace("~1", "/").replace("~0", "~") for p in pointer.strip("/").split("/")]
    for part in parts[:-1]:
        node = node[int(part) if isinstance(node, list) else part]
    return node, int(parts[-1]) if isinstance(node, list) else parts[-1]


def share(container: dict, name: str, pointers: list[str]) -> dict:
    """The container with the block at the first pointer as the piece `name`, used at every pointer."""
    made = copy.deepcopy(container)
    payload = made["payload"]
    if name in (payload.get(SHARED) or {}):
        raise ValueError(f"shared has a piece '{name}' already")
    holder, end = at(payload, pointers[0])
    piece = copy.deepcopy(holder[end])
    for pointer in pointers:
        holder, end = at(payload, pointer)
        differs = differing(piece, holder[end])
        if differs is None:
            raise ValueError(f"{pointer} is too different from {pointers[0]}")
        holder[end] = {USE: name, **differs}
    head = next(iter(payload))
    payload = {head: payload.pop(head), SHARED: {**payload.pop(SHARED, {}), name: piece}, **payload}
    made["payload"] = payload
    if whole(made)["payload"] != whole(container)["payload"]:
        raise ValueError("the container would not say the same")
    return made


def share_in_module(module: dict, containers: dict[str, dict], name: str, places: list[tuple[str, str]]) -> dict[str, dict]:
    """The containers with the block at the first place as the piece `name` of the module, used at every place (file, pointer); the module is under its key."""
    if name in (module["payload"].get(SHARED) or {}):
        raise ValueError(f"the module has a piece '{name}' already")
    made = copy.deepcopy(containers)
    known = on_disk()
    ends = [at(made[file]["payload"], pointer) for file, pointer in places]
    piece = read(copy.deepcopy(ends[0][0][ends[0][1]]), {**known, **(containers[places[0][0]]["payload"].get(SHARED) or {})}, ())
    for (holder, end), (file, pointer) in zip(ends, places):
        differs = differing(piece, read(holder[end], {**known, **(containers[file]["payload"].get(SHARED) or {})}, ()))
        if differs is None:
            raise ValueError(f"{file}:{pointer} is too different from the first")
        holder[end] = {USE: f"{module['key']}.{name}", **differs}
    known = {**known, f"{module['key']}.{name}": piece}
    for file, container in made.items():
        if whole(container, known)["payload"] != whole(containers[file])["payload"]:
            raise ValueError(f"{file} would not say the same")
    payload = dict(module["payload"])
    head = next(iter(payload))
    payload = {head: payload.pop(head), SHARED: {**payload.pop(SHARED, {}), name: piece}, **payload}
    return {**made, module["key"]: {**module, "payload": payload}}


def blocks(container: dict, least: int = 8):
    """The blocks of at least `least` values that stand in several places: their size and their pointers, without the ones inside a larger one."""
    places = defaultdict(list)

    def count(node, pointer: str) -> int:
        inner = node.items() if isinstance(node, dict) else enumerate(node) if isinstance(node, list) else ()
        size = 1 + sum(count(v, f"{pointer}/{str(k).replace('~', '~0').replace('/', '~1')}") for k, v in inner)
        if size >= least and isinstance(node, (dict, list)):
            places[json.dumps(node, sort_keys=True, ensure_ascii=False)].append((size, pointer))
        return size
    for section, node in container["payload"].items():
        if section != SHARED:
            count(node, "/" + section)
    found = sorted(((p[0][0], [x[1] for x in p]) for p in places.values() if len(p) > 1), key=lambda f: -f[0] * (len(f[1]) - 1))
    seen: list[str] = []
    for size, pointers in found:
        if not all(any(p.startswith(s + "/") for s in seen) for p in pointers):
            seen += pointers
            yield size, pointers


def main() -> int:
    import convert as cv
    import readable as rd
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--blocks", type=int)
    parser.add_argument("--share", action="store_true")
    parser.add_argument("--module", action="store_true")
    parser.add_argument("--access", action="store_true")
    parser.add_argument("words", nargs="*")
    given = parser.parse_args()
    folder = cv.ROOT / "PEMS.Persistence/Definitions/System"

    def file_of(name: str) -> Path:
        return next(p for p in folder.glob("*/core/*.json") if p.as_posix().endswith("/" + name + ("" if name.endswith(".json") else ".json")))

    def write(path: Path, made: dict) -> None:
        path.write_text(rd.as_before(path.read_text(encoding="utf-8-sig"), made), encoding="utf-8", newline="\n")
    if given.access:
        key, group, *models = given.words
        paths = {key: file_of("module/core/" + key), **{m: file_of("model/core/" + m) for m in models}}
        docs = {name: json.loads(path.read_text(encoding="utf-8-sig")) for name, path in paths.items()}
        for name, made in access_in_module(docs[key], [docs[m] for m in models], group).items():
            write(paths[name], made)
        print(f"{key}: access {group} of {len(models)} models")
        return 0
    if given.module:
        key, name, *places = given.words
        places = [tuple(p.split(":", 1)) for p in places]
        paths = {file: file_of(file) for file, _ in places}
        paths[key] = file_of("module/core/" + key)
        docs = {file: json.loads(path.read_text(encoding="utf-8-sig")) for file, path in paths.items()}
        module = docs.pop(key)
        for file, made in share_in_module(module, docs, name, places).items():
            write(paths[file], made)
        print(f"{key}.{name} in {len(places)} places of {len(docs)} files")
        return 0
    if given.share:
        file, name, *pointers = given.words
        path = next(p for p in folder.glob("*/core/*.json") if p.as_posix().endswith(file if file.endswith(".json") else file + ".json"))
        made = share(json.loads(path.read_text(encoding="utf-8-sig")), name, pointers)
        write(path, made)
        print(f"{path.name}: {name} in {len(pointers)} places")
        return 0
    found = [(size * (len(p) - 1), size, path.name, p) for path in folder.glob("*/core/*.json") if not given.words or given.words[0] in path.name
             for size, p in blocks(json.loads(path.read_text(encoding="utf-8-sig")))]
    for _, size, name, pointers in sorted(found, reverse=True)[:given.blocks or 10]:
        print(f"{size} values, {len(pointers)} times, {name}: {' '.join(pointers)}")
    return 0


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    sys.exit(main())
