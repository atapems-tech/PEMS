"""The choices a page or a form names by a field (PEMS.Web/Definitions/ParameterTexts.cs): `"labels": "shop.order.kind"` of a column, `"options": { "of":
"shop.order.state", "only": [...], "any": texts, "also": [...] }` of a filter or a form field.

`python tools/unify/named_choices.py [--write] [<module>...]` lists (writes) the maps and lists that repeat a field of their own model.
"""
from __future__ import annotations

import sys

OPTIONS, LABELS = "options", "labels"
Choice = tuple[str, str, dict, bool]   # slug, the word the table keeps, title, a status


def choices(docs: dict) -> dict[str, list[Choice]]:
    """What each field of the models may hold, by module.model.field: its choices, or the statuses of the flow in use."""
    flows, found = {d["key"]: d["payload"] for d in docs.values() if d["kind"] == "flow"}, {}
    for model in (d for d in docs.values() if d["kind"] == "model"):
        adopt = (model["payload"].get("storage") or {}).get("adopt")
        columns = (adopt.get("columns") if isinstance(adopt, dict) else None) or {}
        for f in model["payload"].get("fields") or []:
            slug, column = f.get("slug"), columns.get(f.get("slug")) if isinstance(columns, dict) else None
            words = (column.get("values") if isinstance(column, dict) else None) or {}
            held = f.get("choices") if f.get("type") != "status" else (flows.get(model["key"]) or {}).get("statuses")
            if isinstance(held, list):
                found[f"{model['key']}.{slug}"] = [(c["slug"], c.get("value") or words.get(c["slug"], c["slug"]), titled(c), f.get("type") == "status")
                    for c in held if isinstance(c, dict) and "slug" in c and not c.get("retired")]
    return found


def titled(choice: dict) -> dict:
    said, value = choice.get("title") or {}, choice.get("value") or choice["slug"]
    return {"en": said.get("en") or value, "fa": said.get("fa") or said.get("en") or value}


def named_by(choice: Choice) -> dict[str, dict]:
    """The words of a row the title stands for: the one the table keeps, and the slug of a status."""
    slug, word, title, status = choice
    return {word: title, slug: title} if status else {word: title}


def whole(node, held: dict[str, list[Choice]]):
    """The node with the named labels and options written out."""
    if isinstance(node, list):
        return [whole(x, held) for x in node]
    if not isinstance(node, dict):
        return node
    node = {k: whole(v, held) for k, v in node.items()}
    if isinstance(node.get(LABELS), str) and node[LABELS] in held:
        node[LABELS] = {word: t for c in held[node[LABELS]] for word, t in named_by(c).items()}
    asked = node.get(OPTIONS)
    if isinstance(asked, dict) and asked.get("of") in held:
        of = held[asked["of"]]
        shown = [next(c for c in of if o in c[:2]) for o in asked["only"]] if "only" in asked else of
        any_of = [{"value": "", "label": asked["any"]}] if "any" in asked else []
        node[OPTIONS] = [*any_of, *({"value": s if asked.get("by") == "slug" else w, "label": t} for s, w, t, _ in shown), *asked.get("also", [])]
    return node


def short(node, own: str, held: dict[str, list[Choice]]):
    """The node with the maps and lists that repeat a field of the model `own` named by it."""
    if isinstance(node, list):
        return [short(x, own, held) for x in node]
    if not isinstance(node, dict):
        return node
    node = {k: short(v, own, held) for k, v in node.items()}
    mine = {n: of for n, of in held.items() if n.startswith(own + ".")}
    labels, options = node.get(LABELS), node.get(OPTIONS)
    if isinstance(labels, dict) and labels:
        # every value of the field has the text it had, or the map did not know the value
        words = {n: {word: t for c in of for word, t in named_by(c).items()} for n, of in mine.items()}
        node[LABELS] = next((n for n, of in words.items() if labels.items() <= of.items() and {c[1] for c in mine[n]} <= set(labels)), labels)
    if isinstance(options, list) and len(options) > 1 and all(isinstance(o, dict) and set(o) == {"value", "label"} for o in options):
        first = options[0]["value"] == ""
        for name, of in mine.items():
            only = [next((s for s, w, *_ in of if w == o["value"]), None) for o in options[first:]]
            asked = {"of": name, "only": only, **({"any": options[0]["label"]} if first else {})}
            if asked["only"] == [s for s, *_ in of]:
                asked.pop("only")
            if None not in asked.get("only", []) and whole({OPTIONS: asked}, held)[OPTIONS] == options:
                node[OPTIONS] = asked
                break
    return node


def main(args: list[str]) -> int:
    sys.stdout.reconfigure(encoding="utf-8")
    import convert as cv
    import readable as rd
    only, held, count = [a for a in args if not a.startswith("--")], choices(rd.load()), 0
    for path, doc in rd.files().items():
        if doc["kind"] != "model" or only and doc["key"].split(".")[0] not in only:
            continue
        payload = {k: short(v, doc["key"], held) if k in ("list", "detail", "views", "form", "forms", "pages") else v for k, v in doc["payload"].items()}
        if payload != doc["payload"]:
            count += 1
            print(path)
            if "--write" in args:
                at = cv.ROOT / cv.DEFS / path
                at.write_text(rd.as_before(at.read_text(encoding="utf-8-sig"), {**doc, "payload": payload}), encoding="utf-8", newline="\n")
    print(f"{count} containers {'written' if '--write' in args else 'repeat the choices of a field'}")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
