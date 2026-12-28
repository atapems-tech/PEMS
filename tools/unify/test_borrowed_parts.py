"""The rules of borrowed_parts.py; PEMS.Tests/Definitions/BorrowedModelPartsTests.cs asks the engine the same."""
import unittest

import borrowed_parts as bp

ACCESS = {"everyone": ["read"], "rowAccess": {"default": "none", "rules": [{"permission": "Shop.View"}]}}
CHOICES = [{"slug": s} for s in ("low", "middle", "high")]


def docs(line: dict, order: dict | None = None) -> dict:
    order = order or {"access": ACCESS, "fields": [{"slug": "priority", "choices": CHOICES}]}
    return {"o": {"kind": "model", "key": "shop.order", "payload": order}, "p": {"kind": "model", "key": "shop.parcel", "payload": line}}


class BorrowedParts(unittest.TestCase):
    def test_access_and_choices_come_from_the_named_model(self):
        whole = bp.whole(docs({"access": {"of": "shop.order"}, "fields": [{"slug": "urgency", "choices": "shop.order.priority"}]}))["p"]["payload"]
        self.assertEqual({"access": ACCESS, "fields": [{"slug": "urgency", "choices": CHOICES}]}, whole)

    def test_a_status_field_gives_the_statuses_of_its_flow(self):
        order = {"fields": [{"slug": "state", "type": "status"}], "storage": {"adopt": {"columns": {"state": {"values": {"open": "Open"}}}}}}
        flow = {"kind": "flow", "key": "shop.order", "payload": {"statuses": [{"slug": "open", "title": "Open"}, {"slug": "closed", "title": "Closed"}]}}
        line = {"fields": [{"slug": "old", "choices": "shop.order.state"}, {"slug": "word", "choices": "used"}]}
        fields = bp.whole({**docs(line, order), "f": flow})["p"]["payload"]["fields"]
        self.assertEqual([("open", "Open"), ("closed", "closed")], [(c["slug"], c["value"]) for c in fields[0]["choices"]])
        self.assertEqual("used", fields[1]["choices"])

    def test_what_the_model_says_itself_comes_first(self):
        self.assertEqual({**ACCESS, "everyone": []}, bp.whole(docs({"access": {"of": "shop.order", "everyone": []}}))["p"]["payload"]["access"])

    def test_access_of_a_model_that_does_not_say_it_is_no_access(self):
        for owner, order in (("shop.gone", None), ("shop.order", {"access": {"of": "shop.other"}})):
            self.assertEqual({"rowAccess": bp.CLOSED}, bp.whole(docs({"access": {"of": owner, "everyone": ["edit"]}}, order))["p"]["payload"]["access"])

    def test_the_short_form_says_the_same(self):
        written = docs({"access": ACCESS, "fields": [{"slug": "urgency", "choices": CHOICES}]})
        made = bp.short(written, ["shop"])
        self.assertEqual({"access": {"of": "shop.order"}, "fields": [{"slug": "urgency", "choices": "shop.order.priority"}]}, made["p"]["payload"])
        self.assertEqual(written, bp.whole(made))
        self.assertEqual(written, bp.short(written, ["other"]))


if __name__ == "__main__":
    unittest.main()
