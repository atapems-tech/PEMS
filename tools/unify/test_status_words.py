"""A condition asks for a status its model has. In the rows of a model whose status is kept by a workflow, `status` is the slug of a step."""
import re
import unittest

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


class StatusWordsTests(unittest.TestCase):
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
