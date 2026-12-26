"""SCRUM-1446: the short parts (the same cases as PEMS.Tests/Definitions/PartShapesTests.cs)."""
import unittest

import part_shapes as ps


class PartShapes(unittest.TestCase):
    CASES = [
        ({"id": "lines", "table": "/d/lines", "columns": ["code"], "tab": {"key": "lines"}},
         {"id": "lines", "component": "def:related-table", "tab": {"key": "lines"}, "inputs": {"id": "lines", "url": "/d/lines", "idField": "id", "density": "compact", "columns": ["code"]}}),
        ({"id": "lines", "table": "/d/lines", "inputs": {"id": "order-lines"}, "idField": "lineId", "columns": []},
         {"id": "lines", "component": "def:related-table", "inputs": {"id": "order-lines", "url": "/d/lines", "idField": "lineId", "density": "compact", "columns": []}}),
        ({"id": "open", "grid": "/d/open", "settings": {"height": 320}, "columns": ["code"]},
         {"id": "open", "component": "data-grid", "settings": {"variant": "embedded", "density": "compact", "height": 320}, "inputs": {"id": "open", "url": "/d/open", "columns": ["code"]}}),
        ({"id": "head", "record": "/d/head", "fields": ["code"]},
         {"id": "head", "component": "record-view", "inputs": {"id": "head", "fields": ["code"]}, "bindings": {"record": {"source": "/d/head", "idField": "id", "id": "{{params.id}}"}}}),
        ({"id": "find", "resetUrl": "/p/orders", "filters": [{"name": "q", "kind": "text"}, {"name": "state", "kind": "select", "source": "/d/order-states"},
                                                             {"name": "shop", "value": "1", "source": "/d/shops", "valueField": "id", "labelField": "name"}]},
         {"id": "find", "component": "page-filters", "inputs": {"id": "find", "resetUrl": "/p/orders", "fields": [
             {"name": "q", "kind": "text", "value": "{{params.q}}"}, {"name": "state", "kind": "select", "value": "{{params.state}}"}, {"name": "shop", "value": "1"}]},
          "bindings": {"filterOptions": [{"field": "state", "source": "/d/order-states", "valueField": "value"}, {"field": "shop", "source": "/d/shops", "valueField": "id", "labelField": "name"}]}}),
        ({"id": "lines", "table": "/d/lines", "columns": ["code"], "buttons": [{"key": "edit", "url": "/f/line/{id}"}, {"key": "close", "url": "/a/line-close"},
                                                                              {"key": "print", "url": "/a/line-print", "method": "get"}], "buttonsWidth": 140},
         {"id": "lines", "component": "def:related-table", "inputs": {"id": "lines", "url": "/d/lines", "idField": "id", "density": "compact", "columns": ["code", {
             "key": "_actions", "type": "actions", "width": 140, "sortable": False, "filterable": False, "actions": [
                 {"key": "edit", "url": "/f/line/{id}", "method": "get"}, {"key": "close", "url": "/a/line-close", "method": "post"}, {"key": "print", "url": "/a/line-print", "method": "get"}]}]}}),
    ]

    def test_a_part_is_written_out_and_short_again(self):
        for written, expected in self.CASES:
            with self.subTest(written=written):
                self.assertEqual(expected, ps.whole_part(written))
                self.assertEqual(expected, ps.whole_part(expected))
                self.assertEqual(written, ps.short_part(expected))
                self.assertEqual(written, ps.short_part(written))

    def test_a_part_like_another_takes_what_it_does_not_write_itself(self):
        open_ = {"id": "open", "table": "/d/open", "title": "Open", "columns": [{"key": "code", "width": 90}, {"key": "name", "width": 90}, "state", "shop", "note"], "tab": {"key": "a"}}
        closed = {"id": "closed", "table": "/d/closed", "columns": open_["columns"]}
        short = {"content": [open_, {"id": "closed", "like": "open", "table": "/d/closed"}]}
        self.assertEqual({"content": [open_, closed]}, ps.whole_likes(short))
        self.assertEqual(short, ps.short_likes({"content": [open_, closed]}))
        for like in ("gone", "closed"):
            with self.assertRaises(ValueError):
                ps.whole_likes({"content": [open_, {"id": "closed", "like": like}]})

    def test_null_takes_a_default_away(self):
        self.assertEqual({"id": "a", "component": "def:related-table", "inputs": {"id": "a", "url": "/d/a", "idField": "id"}}, ps.whole_part({"id": "a", "table": "/d/a", "density": None}))

    def test_any_other_part_stays_as_it_is(self):
        for part in ({"id": "a", "component": "button", "inputs": {"href": "/p/a"}}, {"id": "a", "list": "def:entity-list"}, {"id": "a", "table": 1}, {"id": "a", "table": "/d/a", "inputs": "x"}):
            self.assertEqual(part, ps.whole_part(part))
            self.assertEqual(part, ps.short_part(part))


if __name__ == "__main__":
    unittest.main()
