"""SCRUM-1446: a source that is like another one (the same cases as PEMS.Tests/Definitions/SourceLikesTests.cs)."""
import unittest

import model_sections as ms
import source_likes as sl

ALL = {"title": {"en": "Orders", "fa": "سفارش‌ها"}, "permission": "Shop.View", "fields": ["id", "code", "shop", "state", "note", "owner", "closed-at"], "lookups": {"shop": "shop.title"}, "where": {"state": "any"}, "sort": ["code"]}
OPEN = {"title": {"en": "Open", "fa": "باز"}, "permission": "Shop.View", "fields": ["id", "code", "shop", "state", "note", "owner", "closed-at"], "lookups": {"shop": "shop.title"}, "where": {"state": "open"}}
SHORT = {"title": {"en": "Open", "fa": "باز"}, "like": "order-all", "where": {"state": "open"}, "sort": None}


class SourceLikes(unittest.TestCase):
    def test_a_source_takes_what_it_does_not_write_itself(self):
        self.assertEqual(OPEN, sl.whole_source(SHORT, {"order-all": ALL}))
        self.assertEqual({"like": "order-all", "description": None} | {k: v for k, v in ALL.items() if k != "title"} | {"like": 0},
                         sl.whole_source({"like": "order-all", "description": None}, {"order-all": ALL}) | {"like": 0})

    def test_what_a_source_says_names_its_provider(self):
        for written, provider in (({"stages": []}, "rows-pipeline"), ({"measures": []}, "record-aggregate"), ({"parameters": {"measures": []}}, "record-aggregate"),
                                  ({"stages": [], "provider": "rows-union"}, "rows-union"), ({"fields": ["id"]}, "record")):
            self.assertEqual(provider, ms.provider_of(written))
        doc = {"kind": "model", "key": "shop.order", "payload": {"sources": {"a": {"provider": "record-aggregate", "measures": []}, "b": {"provider": "rows-union", "stages": []}}}}
        self.assertEqual({"a": {"measures": []}, "b": {"provider": "rows-union", "stages": []}}, sl.short(doc)["payload"]["sources"])

    def test_a_source_like_none_or_like_a_third_is_refused(self):
        for other in ({}, {"order-all": {"like": "order-more"}}):
            with self.assertRaises(ValueError):
                sl.whole_source(SHORT, other)

    def test_a_container_is_written_short_and_stays_so(self):
        doc = {"kind": "model", "key": "shop.order", "payload": {"sources": {"order-all": ALL, "order-open": OPEN, "order-count": {"title": ALL["title"], "provider": "record-aggregate"}}}}
        new = sl.short(doc)
        self.assertEqual({"order-all": ALL, "order-open": SHORT, "order-count": doc["payload"]["sources"]["order-count"]}, new["payload"]["sources"])
        self.assertEqual(new, sl.short(new))


if __name__ == "__main__":
    unittest.main()
