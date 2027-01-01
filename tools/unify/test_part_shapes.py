"""The short parts (the same cases as PEMS.Tests/Definitions/PartShapesTests.cs)."""
import unittest

import model_sections as ms
import part_shapes as ps


class PartShapes(unittest.TestCase):
    CASES = [
        ({"id": "lines", "table": "/d/lines", "columns": ["code"], "tab": {"key": "lines"}},
         {"id": "lines", "component": "def:related-table", "tab": {"key": "lines"},
         "inputs": {"id": "lines", "url": "/d/lines", "idField": "id", "columns": ["code"]}}),
        ({"id": "lines", "table": "/d/lines", "inputId": "order-lines", "idField": "lineId", "columns": []},
         {"id": "lines", "component": "def:related-table",
         "inputs": {"id": "order-lines", "url": "/d/lines", "idField": "lineId", "columns": []}}),
        ({"id": "open", "grid": "/d/open", "settings": {"height": 320}, "columns": ["code"]},
         {"id": "open", "component": "data-grid", "settings": {"height": 320},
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
         "inputs": {"id": "lines", "url": "/d/lines", "idField": "id", "columns": ["code", {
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

    def test_the_column_of_the_buttons_is_shown_unless_the_part_says_no(self):
        part = {"id": "a", "table": "/d/a", "columns": ["code"], "buttons": [{"key": "edit", "url": "/f/a/{id}"}]}
        for said, columns in (({}, 2), ({"buttonsShown": True}, 2), ({"buttonsShown": False}, 1)):
            self.assertEqual(columns, len(ps.whole_part({**part, **said})["inputs"]["columns"]))

    def test_what_a_source_says_names_its_provider(self):
        for written, provider in (({"stages": []}, "rows-pipeline"), ({"measures": []}, "record-aggregate"),
                ({"parameters": {"measures": []}}, "record-aggregate"),
                                  ({"stages": [], "provider": "rows-union"}, "rows-union"), ({"fields": ["id"]}, "record")):
            self.assertEqual(provider, ms.provider_of(written))

    def test_null_takes_a_default_away(self):
        self.assertEqual({"id": "a", "component": "def:related-table", "inputs": {"id": "a", "url": "/d/a"}},
            ps.whole_part({"id": "a", "table": "/d/a", "idField": None}))

    def test_the_parts_of_a_component_and_of_the_page_of_a_screen(self):
        long, short = {"id": "a", "component": "data-grid", "inputs": {"id": "a", "url": "/d/a"}}, {"id": "a", "grid": "/d/a"}
        for written in (lambda p: {"screen": {"page": {"regions": {"main": [p]}}}}, lambda p: {"components": {"c": {"payload": {"instances": [p]}}}}):
            self.assertEqual(written(long), ps.whole({"payload": written(short)})["payload"])
            self.assertEqual(written(short), ps.short({"payload": written(long)})["payload"])

    def test_a_part_that_follows_the_filters_keeps_saying_so(self):
        self.assertEqual({"id": "a", "grid": "/d/a", "filtered": True}, ps.short_part({"id": "a", "filtered": True, "component": "data-grid",
            "inputs": {"id": "a", "url": "/d/a"}}))

    def test_what_a_part_says_beside_its_own_words_is_what_its_component_is_given(self):
        for short, long in (
                ({"id": "a", "component": "button", "if": "${url}", "href": "/p/a"}, {"id": "a", "component": "button", "if": "${url}", "inputs": {"href": "/p/a"}}),
                ({"id": "a", "chart": "/d/a", "kind": "donut"}, {"id": "a", "component": "def:entity-chart", "inputs": {"url": "/d/a", "kind": "donut"}}),
                ({"id": "a", "component": "data-grid", "inputs": {"columns": "${columns}"}, "url": "/d/a"},
                    {"id": "a", "component": "data-grid", "inputs": {"id": None, "columns": "${columns}", "url": "/d/a"}})):
            self.assertEqual([{**long, "inputs": {k: v for k, v in long["inputs"].items() if v is not None}}], ps.written_parts(short))
        self.assertEqual([{"id": "a", "component": "button", "href": "/p/a"}], ps.short_parts([{"id": "a", "component": "button", "inputs": {"href": "/p/a"}}]))

    def test_figures_that_stand_together_are_one_row(self):
        tile = lambda key, source: {"id": key, "component": "kpi-tile", "col": {"sm": 6}, "inputs": {"label": key},
            "bindings": {"record": {"source": source, "first": True, "map": {"value": "n"}}}}
        long = [tile("a", "/d/x"), tile("b", "/d/x"), tile("c", "/d/y")]
        row = {"source": "/d/x", "col": {"sm": 6}, "tiles": [{"id": "a", "value": "n", "label": "a"}, {"id": "b", "value": "n", "label": "b"},
            {"id": "c", "source": "/d/y", "value": "n", "label": "c"}]}
        self.assertEqual([row], ps.short_parts(long))
        self.assertEqual(long, ps.written_parts(row))

    def test_any_other_part_stays_as_it_is(self):
        for part in ({"id": "a", "component": "button", "inputs": {"settings": {}}}, {"id": "a", "list": "def:entity-list"}, {"id": "a", "table": 1},
                {"id": "a", "table": "/d/a", "inputs": "x"}):
            self.assertEqual(part, ps.whole_part(part))
            self.assertEqual(part, ps.short_part(part))


if __name__ == "__main__":
    unittest.main()
