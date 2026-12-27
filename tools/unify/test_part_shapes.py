"""SCRUM-1446: the short parts (the same cases as PEMS.Tests/Definitions/PartShapesTests.cs)."""
import unittest

import model_sections as ms
import part_shapes as ps
import shorten


class PartShapes(unittest.TestCase):
    CASES = [
        ({"id": "lines", "table": "/d/lines", "columns": ["code"], "tab": {"key": "lines"}},
         {"id": "lines", "component": "def:related-table", "tab": {"key": "lines"},
         "inputs": {"id": "lines", "url": "/d/lines", "idField": "id", "density": "compact", "columns": ["code"]}}),
        ({"id": "lines", "table": "/d/lines", "inputId": "order-lines", "idField": "lineId", "columns": []},
         {"id": "lines", "component": "def:related-table",
         "inputs": {"id": "order-lines", "url": "/d/lines", "idField": "lineId", "density": "compact", "columns": []}}),
        ({"id": "open", "grid": "/d/open", "settings": {"height": 320}, "columns": ["code"]},
         {"id": "open", "component": "data-grid", "settings": {"variant": "embedded", "density": "compact", "height": 320},
         "inputs": {"id": "open", "url": "/d/open", "columns": ["code"]}}),
        ({"id": "head", "record": "/d/head", "fields": ["code"]},
         {"id": "head", "component": "record-view", "inputs": {"id": "head", "fields": ["code"]},
         "bindings": {"record": {"source": "/d/head", "idField": "id", "id": "{{params.id}}"}}}),
        ({"id": "find", "resetUrl": "/p/orders", "filters": [{"name": "q", "kind": "text"}, {"name": "state", "kind": "select", "source": "/d/order-states"},
                                                             {"name": "shop", "value": "1", "source": "/d/shops", "valueField": "id", "labelField": "name"}]},
         {"id": "find", "component": "page-filters", "inputs": {"id": "find", "resetUrl": "/p/orders", "fields": [
             {"name": "q", "kind": "text", "value": "{{params.q}}"}, {"name": "state", "kind": "select", "value": "{{params.state}}"},
             {"name": "shop", "value": "1"}]},
          "bindings": {"filterOptions": [{"field": "state", "source": "/d/order-states", "valueField": "value"},
          {"field": "shop", "source": "/d/shops", "valueField": "id", "labelField": "name"}]}}),
        ({"id": "lines", "table": "/d/lines", "columns": ["code"], "buttons": [{"key": "edit", "url": "/f/line/{id}"}, {"key": "close", "url": "/a/line-close"},
                                                                              {"key": "print", "url": "/a/line-print", "method": "get"}], "buttonsWidth": 140},
         {"id": "lines", "component": "def:related-table",
         "inputs": {"id": "lines", "url": "/d/lines", "idField": "id", "density": "compact", "columns": ["code", {
             "key": "_actions", "type": "actions", "width": 140, "sortable": False, "filterable": False, "actions": [
                 {"key": "edit", "url": "/f/line/{id}", "method": "get"}, {"key": "close", "url": "/a/line-close", "method": "post"},
                 {"key": "print", "url": "/a/line-print", "method": "get"}]}]}}),
    ]

    def test_a_part_is_written_out_and_short_again(self):
        for written, expected in self.CASES:
            with self.subTest(written=written):
                self.assertEqual(expected, ps.whole_part(written))
                self.assertEqual(expected, ps.whole_part(expected))
                self.assertEqual(written, ps.short_part(expected))
                self.assertEqual(written, ps.short_part(written))

    def test_what_a_source_says_names_its_provider(self):
        for written, provider in (({"stages": []}, "rows-pipeline"), ({"measures": []}, "record-aggregate"),
                ({"parameters": {"measures": []}}, "record-aggregate"),
                                  ({"stages": [], "provider": "rows-union"}, "rows-union"), ({"fields": ["id"]}, "record")):
            self.assertEqual(provider, ms.provider_of(written))
        doc = {"kind": "model", "key": "shop.order",
            "payload": {"sources": {"a": {"provider": "record-aggregate", "measures": []}, "b": {"provider": "rows-union", "stages": []}}}}
        self.assertEqual({"a": {"measures": []}, "b": {"provider": "rows-union", "stages": []}}, shorten.without_provider(doc)["payload"]["sources"])

    def test_null_takes_a_default_away(self):
        self.assertEqual({"id": "a", "component": "def:related-table", "inputs": {"id": "a", "url": "/d/a", "idField": "id"}},
            ps.whole_part({"id": "a", "table": "/d/a", "density": None}))

    def test_the_parts_of_a_component_and_of_the_page_of_a_screen(self):
        long, short = {"id": "a", "component": "data-grid", "settings": ms.LOOK["data-grid"], "inputs": {"id": "a", "url": "/d/a"}}, {"id": "a", "grid": "/d/a"}
        for written in (lambda p: {"screen": {"page": {"regions": {"main": [p]}}}}, lambda p: {"components": {"c": {"payload": {"instances": [p]}}}}):
            self.assertEqual(written(long), ps.whole({"payload": written(short)})["payload"])
            self.assertEqual(written(short), ps.short({"payload": written(long)})["payload"])

    def test_a_part_that_follows_the_filters_keeps_saying_so(self):
        self.assertEqual({"id": "a", "grid": "/d/a", "filtered": True}, ps.short_part({"id": "a", "filtered": True, "component": "data-grid",
            "settings": ms.LOOK["data-grid"], "inputs": {"id": "a", "url": "/d/a"}}))

    def test_any_other_part_stays_as_it_is(self):
        for part in ({"id": "a", "component": "button", "inputs": {"href": "/p/a"}}, {"id": "a", "list": "def:entity-list"}, {"id": "a", "table": 1},
                {"id": "a", "table": "/d/a", "inputs": "x"}):
            self.assertEqual(part, ps.whole_part(part))
            self.assertEqual(part, ps.short_part(part))


if __name__ == "__main__":
    unittest.main()
