"""SCRUM-1446: spare.py takes out what the engine takes anyway, and nothing else."""
import unittest

import convert as cv
import readable as rd
import spare

T = {"en": "Order", "fa": "سفارش"}


def screen(*parts, **head) -> dict:
    page = {"version": 1, "title": T, "payload": {"layout": "dashboard-page", "regions": {"content": list(parts)}}}
    return {"kind": "screen", "key": "shop.report", "appKey": "core", "version": 1, "title": T,
            "payload": {"screen": {"module": "shop", "slug": "report", "origin": {"kind": "page", "key": "shop-report"}, **head},
            "pages": {"shop-report": page}}}


def parts(doc: dict) -> list[dict]:
    return doc["payload"]["pages"]["shop-report"]["payload"]["regions"]["content"]


class SpareTests(unittest.TestCase):
    def test_a_property_goes_when_the_engine_takes_the_same_without_it(self):
        grid = {"id": "rows", "component": "data-grid", "inputs": {"id": "rows", "url": "/d/rows", "idField": "id", "columns": [
            {"key": "status", "width": 140, "type": "text", "header": {"en": "Status", "fa": "وضعیت"}},
            {"key": "code", "width": 90, "header": {"en": "Order code", "fa": "کد سفارش"}},
            {"key": "projectText", "header": {"en": "Project", "fa": "پروژه"}},
            {"key": "_actions", "type": "actions",
            "actions": [{"key": "open", "url": "/p/x", "method": "get"}, {"key": "stop", "url": "/a/x", "method": "post"}]}]}}
        new, saved = spare.without_spare(screen(grid))
        self.assertNotIn("origin", new["payload"]["screen"])
        inputs = parts(new)[0]["inputs"]
        self.assertNotIn("idField", inputs)
        self.assertEqual(inputs["columns"], [{"key": "status"}, {"key": "code", "width": 90, "header": {"en": "Order code", "fa": "کد سفارش"}},
                                             # the grid knows a column by its whole key only
                                             {"key": "projectText", "header": {"en": "Project", "fa": "پروژه"}},
                                             {"key": "_actions", "type": "actions",
                                             "actions": [{"key": "open", "url": "/p/x"}, {"key": "stop", "url": "/a/x", "method": "post"}]}])
        self.assertEqual(sum(saved.values()), 3 + 1 + 1 + 1 + 3 + 1)
        self.assertEqual(spare.without_spare(new), (new, {}))

    def test_a_block_is_what_it_holds(self):
        blocks = [{"type": "link", "href": "/p/x", "text": T}, {"type": "heading", "level": 6, "text": T}, {"type": "text", "text": T},
            {"type": "heading", "text": T}, {"type": "alert", "text": T}]
        new, _ = spare.without_spare(screen({"id": "top", "component": "content-blocks", "inputs": {"id": "top", "blocks": blocks}}))
        self.assertEqual([b.get("type") for b in parts(new)[0]["inputs"]["blocks"]], [None, None, None, "heading", "alert"])

    def test_the_default_of_a_template_is_the_one_its_parameter_declares(self):
        self.assertEqual((spare.TEMPLATES["related-table"]["pageSize"], spare.TEMPLATES["entity-list"]["idField"]), (10, "id"))
        table = {"id": "rows", "component": "def:related-table",
            "inputs": {"id": "rows", "url": "/d/rows", "pageSize": 10, "height": 300, "columns": [{"key": "a", "sortable": False}]}}
        new, _ = spare.without_spare(screen(table))
        self.assertEqual(parts(new)[0]["inputs"], {"id": "rows", "url": "/d/rows", "height": 300, "columns": [{"key": "a", "sortable": False}]})

    def test_a_line_that_would_take_the_width_of_its_list_keeps_its_own(self):
        model = {"kind": "model", "key": "shop.order", "appKey": "core", "version": 1, "title": T, "payload": {
            "model": {"module": "shop", "slug": "order"}, "fields": [{"slug": "code", "title": T}, {"slug": "note", "title": T}],
            "list": {"orders": {"title": T, "width": 200, "columns": [{"field": "code", "width": 140}, "note"]}}}}
        new, saved = spare.without_spare(model)
        self.assertEqual((new, saved), (model, {}))
        model["payload"]["list"]["orders"] |= {"width": 140, "columns": ["code", "note"], "args": {"idField": "id", "pageSize": 25}}
        new, _ = spare.without_spare(model)
        self.assertEqual(new["payload"]["list"]["orders"], {"title": T, "columns": ["code", "note"], "args": {"pageSize": 25}})

    def test_a_tab_says_what_it_is_on_its_first_part(self):
        tab = {"key": "files", "label": T, "icon": "bi-file"}
        new, _ = spare.without_spare(screen(*({"id": i, "component": "alert", "tab": {**tab, **more}, "inputs": {}}
            for i, more in (("a", {}), ("b", {"countInTab": False}), ("c", {"label": {"en": "Other", "fa": "دیگر"}})))))
        self.assertEqual([p["tab"] for p in parts(new)], [tab, {"key": "files", "countInTab": False}, {"key": "files", "label": {"en": "Other", "fa": "دیگر"}}])

    def test_a_grid_writes_only_the_texts_that_are_its_own(self):
        own, usual = {"en": "No order yet", "fa": "هنوز سفارشی نیست"}, dict(list(spare.GRID_TEXTS.items())[:3])
        grids = ({"id": i, "component": "data-grid", "inputs": {"id": i, "url": "/d/rows", "columns": [], "texts": texts}}
            for i, texts in (("a", {**usual, "empty": own}), ("b", usual)))
        new, _ = spare.without_spare(screen(*grids))
        self.assertEqual([p["inputs"].get("texts") for p in parts(new)], [{"empty": own}, None])

    def test_a_list_other_containers_show_keeps_what_it_says(self):
        model = {"kind": "model", "key": "shop.order", "appKey": "core", "version": 1, "title": T, "payload": {
            "model": {"module": "shop", "slug": "order"}, "fields": [{"slug": "code", "title": T}],
            "list": {"shop-orders": {"title": T, "table": "data-grid", "width": 200, "columns": [{"key": "code", "width": 140}],
            "buttons": [{"key": "toggle", "url": "/f/x?id={id}", "method": "get"}]}}}}
        self.assertEqual([d["kind"] for d in cv.unpack(rd.lengthened(model)) if d["key"] == "shop-orders"], ["component"])
        self.assertEqual(spare.without_spare(model), (model, {}))

    def test_an_origin_stays_when_the_head_would_be_another_document(self):
        self.assertTrue(cv.origin_is_spare(screen()))
        self.assertFalse(cv.origin_is_spare(screen(purpose="list")))   # without its origin it would be a screen of its own
        record = {"kind": "model", "key": "shop.order",
            "payload": {"model": {"module": "shop", "slug": "order", "origin": {"kind": "record-type", "key": "shop-order", "props": ["fields"]}},
            "fields": []}}
        self.assertFalse(cv.origin_is_spare(record))
        flow = {"kind": "flow", "key": "shop.approval",
            "payload": {"flow": {"name": "Approval", "origin": {"kind": "workflow", "key": "shop.approval", "props": ["name", "stages"]}},
            "statuses": [{"slug": "a"}]}}
        self.assertTrue(cv.origin_is_spare(flow))
        # the stage map of a record workflow is not part of the old document
        self.assertFalse(cv.origin_is_spare({**flow, "payload": {**flow["payload"], "legacy": {"a": 1}}}))

    def test_the_shipped_containers_say_nothing_spare(self):
        for path, doc in list(rd.files().items())[::40]:
            self.assertFalse(spare.without_spare(doc)[1], path)


if __name__ == "__main__":
    unittest.main()
