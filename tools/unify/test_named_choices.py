"""The choices a page or a form names by a field (the same cases as PEMS.Tests/Definitions/ParameterTextsTests.cs)."""
import unittest

import named_choices as nc

BOTH = {"cold-work": {"en": "Cold work", "fa": "کار سرد"}, "open": {"en": "Open", "fa": "باز"},
    "old": {"en": "Old", "fa": "قدیمی"}, "shut": {"en": "Shut", "fa": "بسته"}}
DOCS = {
    "m": {"kind": "model", "key": "shop.order", "payload": {
        "storage": {"adopt": {"columns": {"state": {"column": "Status", "values": {"open": "IsOpen"}}}}}, "fields": [
        {"slug": "kind", "type": "text", "choices": [{"slug": "cold-work", "value": "Cold Work", "title": BOTH["cold-work"]}]},
        {"slug": "state", "type": "status"}]}},
    "f": {"kind": "flow", "key": "shop.order", "payload": {"statuses": [
        {"slug": s, "title": BOTH[s], **({"retired": True} if s == "old" else {})} for s in ("open", "old", "shut")]}}}


class NamedChoices(unittest.TestCase):
    held = nc.choices(DOCS)

    def test_labels_and_options_name_a_field_and_back(self):
        lists = {"columns": [{"key": "kind", "labels": {"Cold Work": BOTH["cold-work"]}}], "fields": [
            {"name": "state", "options": [{"value": "", "label": {"en": "All", "fa": "همه"}},
                {"value": "shut", "label": BOTH["shut"]}, {"value": "IsOpen", "label": BOTH["open"]}]}]}
        named = {"columns": [{"key": "kind", "labels": "shop.order.kind"}],
            "fields": [{"name": "state", "options": {"of": "shop.order.state", "only": ["shut", "open"], "any": {"en": "All", "fa": "همه"}}}]}
        self.assertEqual(named, nc.short(lists, "shop.order", self.held))
        self.assertEqual(lists, nc.whole(named, self.held))

    def test_all_the_choices_need_no_list_and_another_text_stays(self):
        self.assertEqual(["IsOpen", "shut"], [o["value"] for o in nc.whole({"options": {"of": "shop.order.state"}}, self.held)["options"]])
        late = {"value": "late", "label": {"en": "Late", "fa": "دیر"}}
        self.assertEqual(["shut", "late"],
            [o["value"] for o in nc.whole({"options": {"of": "shop.order.state", "only": ["shut"], "also": [late]}}, self.held)["options"]])
        own = {"options": [{"value": "IsOpen", "label": {"en": "Running", "fa": "جاری"}}, {"value": "shut", "label": BOTH["shut"]}]}
        self.assertEqual(own, nc.short(own, "shop.order", self.held))


if __name__ == "__main__":
    unittest.main()
