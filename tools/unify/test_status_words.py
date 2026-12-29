"""A condition asks for a word its model has: a status that is a step of the workflow, a choice that is one of the field (the engine refuses another, so
the page that asks would show an error)."""
import re
import unittest

import convert
import readable

ASKED = re.compile(r"\brow\.status\s*(?:==|!=)\s*'([^']*)'|\brow\.status\s+(?:not\s+)?in\s*\[([^\]]*)\]")


def expressions(node):
    if isinstance(node, dict):
        for value in node.values():
            yield from expressions(value)
    elif isinstance(node, list):
        for value in node:
            yield from expressions(value)
    elif isinstance(node, str) and "row.status" in node:
        yield node


def unknown(payload, steps):
    """The words the conditions of a model ask for that are none of its steps."""
    for text in expressions(payload):
        for one, several in ASKED.findall(text):
            yield from (word for word in ([one] if one else re.findall(r"'([^']*)'", several)) if word not in steps)


def choices(payload):
    """The words of each field with a closed list of choices."""
    lists = {f["slug"]: f["choices"] for f in payload.get("fields", []) if isinstance(f.get("choices"), list)}
    return {slug: {word for c in lines for word in (c["slug"], c.get("value"))} for slug, lines in lists.items() if lines and all("slug" in c for c in lines)}


def words(asked):
    if isinstance(asked, dict):
        asked = [w for name in ("in", "notIn", "not") for w in ([asked[name]] if isinstance(asked.get(name), str) else asked.get(name) or [])]
    return [w for w in (asked if isinstance(asked, list) else [asked]) if isinstance(w, str) and w and not re.match(r"[$a-z]+:|[${]", w)]


def strange(node, models, model=None):
    """The words a filter (`where`) compares a choice with that are none of its choices, as (model, field, word)."""
    if isinstance(node, dict):
        model = node["model"] if isinstance(node.get("model"), str) else model
        where = node.get("where")
        for field, asked in (where.items() if isinstance(where, dict) else ()):
            known = models.get(model, {}).get(field)
            yield from ((model, field, word) for word in words(asked) if known and word not in known)
    for inner in node.values() if isinstance(node, dict) else node if isinstance(node, list) else ():
        yield from strange(inner, models, model)


class StatusWordsTests(unittest.TestCase):
    def test_a_filter_with_a_word_that_is_no_choice_is_found(self):
        models = {"shop.order": choices({"fields": [{"slug": "kind", "choices": [{"slug": "small", "value": "Small"}]}]})}
        source = {"model": "shop.order", "measures": [{"where": {"kind": "Small"}}, {"where": {"kind": {"in": ["small", "Large"]}}}, {"where": {"kind": "param:kind?"}}]}
        self.assertEqual([("shop.order", "kind", "Large")], list(strange(source, models)))

    def test_the_shipped_filters_ask_for_choices_of_the_field(self):
        docs = readable.load().values()
        models = {doc["key"]: choices(doc["payload"]) for doc in docs if doc["kind"] == "model"}
        self.assertEqual([], [(part["key"], *word) for doc in docs for part in convert.unpack(doc) for word in strange(part["payload"], models)])

    def test_a_word_that_is_no_step_is_found(self):
        page = {"computed": [{"expression": "row.status in ['draft', 'Requested'] or row.status == 'open'"}]}
        self.assertEqual(["Requested"], list(unknown(page, {"draft", "open"})))

    def test_the_shipped_conditions_ask_for_steps_of_the_workflow(self):
        found = {(doc["kind"], doc["key"]): doc["payload"] for doc in readable.files().values()}
        checked = 0
        for (kind, key), payload in found.items():
            flow = found.get(("flow", key))
            if kind != "model" or not flow or not any(f.get("slug") == "status" and f.get("type") == "status" for f in payload.get("fields", [])):
                continue
            checked += 1
            self.assertEqual([], sorted(set(unknown(payload, {s["slug"] for s in flow["statuses"] if "slug" in s}))), key)
        self.assertGreater(checked, 10)


if __name__ == "__main__":
    unittest.main()
