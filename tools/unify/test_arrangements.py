"""The screens a model gives (arrangements.py). PEMS.Tests/TestData/model-arrangements.json is read by ModelArrangementsTests.cs too, so both
rules stay one."""
import copy
import json
import unittest

import arrangements as ar
import convert as cv
import model_sections as ms
import readable

EXAMPLE = json.loads((cv.ROOT / "PEMS.Tests/TestData/model-arrangements.json").read_text(encoding="utf-8"))


def model():
    return copy.deepcopy(EXAMPLE["model"])


def as_files(doc: dict) -> dict[str, dict]:
    """The model without its entries, and each screen as the file it was."""
    gives, docs = {(k, key): d for k, key, d, at in ar.expand(doc)}, {}
    owner = {key: at.split("/")[-1] for k, key, d, at in ar.expand(doc)}
    for (kind, key), member in gives.items():
        if kind == "screen":
            slug = key.split(".", 1)[1]
            held = {k: d for (of, k), d in gives.items() if of == "actions" and owner[k] == key}
            head = {"module": "shop", "slug": slug, **member["payload"]}
            docs[f"screen/core/{key}.json"] = {"kind": "screen", "key": key, "appKey": "core", **{k: v for k, v in member.items() if k != "payload"},
                                              "payload": {"screen": head, **({"actions": held} if held else {})}}
    bare = copy.deepcopy(doc)
    bare["payload"] = {k: v for k, v in bare["payload"].items() if k not in ar.PURPOSES}
    return {"model/core/shop.order.json": bare, **docs}


class ArrangementTests(unittest.TestCase):
    def test_the_entries_give_the_example(self):
        self.assertEqual({f"{k} {key}": {**d, "at": at} for k, key, d, at in ar.expand(model())}, EXAMPLE["gives"])

    def test_an_entry_without_a_title_has_that_of_the_model(self):
        doc = model()
        for name in ("title", "description"):
            doc["payload"]["list"]["shop.order.list"].pop(name, None)
        given = {key: d for _, key, d, _ in ar.expand(doc)}["shop.order.list"]
        self.assertEqual((doc["title"], doc["title"]), (given["title"], given["description"]))

    def test_a_screen_comes_back_from_the_entry_the_converter_writes(self):
        docs = as_files(model())
        before, home = ar.served(docs), "model/core/shop.order.json"
        for path, doc in list(docs.items()):
            if doc["kind"] == "screen" and "lines" not in doc["payload"]["screen"]:   # `lines` is written by an entry only
                self.assertEqual(ar.moves(doc, docs), home)
                section, entry = ar.fold(docs[home], doc)
                docs[home]["payload"].setdefault(section, {})[doc["key"]] = entry
                del docs[path]
        self.assertEqual(ar.served(docs), before)
        now, was = docs[home]["payload"], model()["payload"]
        self.assertEqual(now["form"]["shop.order.form"], was["form"]["shop.order.form"], "written as short as by hand")
        self.assertEqual(now["list"]["shop.order.list"], was["list"]["shop.order.list"])
        self.assertEqual(now["detail"], was["detail"])

    def test_a_dashboard_and_a_screen_of_another_key_stay(self):
        docs = {"model/core/shop.order.json": model()}

        def screen(key, purpose):
            return {"kind": "screen", "key": key, "payload": {"screen": {"purpose": purpose}}}
        self.assertIsNone(ar.moves(screen("shop.order.board", "dashboard"), docs))
        self.assertIsNone(ar.moves(screen("shop.report", "list"), docs))
        self.assertEqual(ar.moves(screen("shop.order.closed", "list"), docs), "model/core/shop.order.json")

    def test_a_header_the_grid_gives_itself_is_no_difference_but_another_is(self):
        def of(column):
            return ar.settled({"title": {}, "payload": {"purpose": "list", "page": {"args": {"columns": [column]}}}})
        self.assertTrue(ms.same(of({"key": "status"}), of({"key": "status", "header": ar.HEADERS["status"]})))
        self.assertFalse(ms.same(of({"key": "status"}), of({"key": "status", "header": {"fa": "حالت", "en": "State"}})))

    def test_the_shipped_models_give_every_screen_once(self):
        docs = readable.load()
        served = ar.served(docs)   # refuses a key that stands twice
        self.assertGreater(sum(1 for kind, _ in served if kind == "screen"), 100)
        for path, doc in docs.items():
            if doc["kind"] == "model":
                own = {key for kind, key, _, _ in ar.expand(doc) if kind == "actions"}
                self.assertFalse(own & set(doc["payload"].get("actions") or {}), path)


if __name__ == "__main__":
    unittest.main()
