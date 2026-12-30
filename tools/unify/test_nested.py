import json
import unittest

import convert as cv
import nested


class NestedTests(unittest.TestCase):
    def test_a_definition_put_back_as_it_was_read_changes_nothing(self):
        held = 0
        for path, text in cv.read_containers(cv.ROOT).items():
            holder = json.loads(text)
            parts = nested.apart({path: holder})
            for doc in parts.values() if len(parts) > 1 else []:
                held += 1
                self.assertEqual(json.dumps(nested.put(holder, doc)), json.dumps(holder), f"{path}: {doc['key']}")
        self.assertGreater(held, 100)

    def test_a_change_of_a_held_one_leaves_what_stands_beside_it(self):
        flow = {"title": {"en": "Life"}, "payload": {"statuses": []}}
        holder = {"kind": "model", "key": "shop.order", "payload": {"fields": [], "workflows": {"shop.order": flow, "shop.check": flow}}}
        life = nested.apart({"model/core/shop.order.json": holder})["flow/core/shop.order.json"]
        self.assertEqual(life["payload"]["flow"], {"model": "order"})
        put = nested.put(holder, {**life, "payload": {**life["payload"], "statuses": [1]}})["payload"]
        self.assertEqual(put, {"fields": [], "workflows": {"shop.order": {**flow, "payload": {"statuses": [1]}}, "shop.check": flow}})


if __name__ == "__main__":
    unittest.main()
