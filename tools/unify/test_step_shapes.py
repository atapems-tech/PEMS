"""The short steps (the same cases as PEMS.Tests/Definitions/StepShapesTests.cs)."""
import unittest

import set_shapes
import step_shapes as ss

OWN = "shop.order"


class StepShapes(unittest.TestCase):
    def test_a_short_step_is_written_out(self):
        for written, expected in [
            ({"handler": "values.compute", "compute": {"b": "1 + 1"}, "values": {"a": "field:a"}},
            {"handler": "values.compute", "parameters": {"values": {"b": "1 + 1"}}, "values": {"a": "field:a"}}),
            ({"handler": "record.read", "recordType": "shop.line", "match": {"order": "id"}},
            {"handler": "record.read", "parameters": {"recordType": "shop.line", "match": {"order": "id"}}}),
            ({"handler": "workflow.transition", "values": {"actionType": "literal:close"}},
             {"handler": "workflow.transition", "parameters": {"recordType": OWN}, "values": {"id": "field:id", "actionType": "literal:close"}}),
            ({"handler": "record.read", "recordType": "shop.line", "id": "step:made.id"},
            {"handler": "record.read", "parameters": {"recordType": "shop.line"}, "values": {"id": "step:made.id"}}),
            ({"handler": "record.attach", "id": "made"}, {"handler": "record.attach", "parameters": {"id": "made"}}),
            ({"handler": "rows.read", "source": "lines", "first": ["code", "at", {"text": "name"}]},
            {"handler": "rows.read", "parameters": {"source": "lines", "first": {"code": "code", "at": "at", "text": "name"}}}),
            ({"handler": "record.create", "map": {"a": "a"}, "parameters": {"map": {"b": "b"}}},
            {"handler": "record.create", "parameters": {"recordType": OWN, "map": {"b": "b", "a": "a"}}}),
        ]:
            with self.subTest(written=written):
                self.assertEqual(expected, ss.whole_step(written, OWN))
                self.assertEqual(expected, ss.whole_step(expected, OWN))

    def test_a_name_the_handler_does_not_read_stays_on_the_step(self):
        for step in ({"handler": "values.compute", "other": 1}, {"handler": "shop.unknown", "compute": {"a": "1"}},
                {"handler": "record.read", "parameters": "x"}):
            self.assertEqual(step, ss.whole_step(step, OWN))

    def test_a_step_is_written_short_and_gives_itself_back(self):
        full = {"as": "x", "handler": "record.update", "parameters": {"recordType": OWN, "map": {"a": "b"}}, "values": {"id": "field:id", "a": "literal:1"}}
        self.assertEqual({"as": "x", "handler": "record.update", "map": {"a": "b"}, "values": {"a": "literal:1"}}, ss.short_step(full, OWN))
        self.assertEqual({"handler": "values.compute", "parameters": {"other": 1}},
            ss.short_step({"handler": "values.compute", "parameters": {"other": 1}}, OWN))

    def test_names_that_read_as_languages_are_not_written_as_compute(self):
        full = {"handler": "values.compute", "parameters": {"values": {"id": "values.made"}}}
        self.assertEqual(full, ss.short_step(full, OWN))
        self.assertEqual({"handler": "values.compute", "compute": {"id": "1", "made": "2"}},
            ss.short_step({"handler": "values.compute", "parameters": {"values": {"id": "1", "made": "2"}}}, OWN))

    def test_a_short_row_set_is_written_out_and_back(self):
        whole = { "model": "shop.order", "fields": { "id": "id", "workOrder": "work-order", "size": "quantity" },
            "join": { "stock": { "set": "stocks", "on": { "item": "row.item", "store": "row.store" } }, "unit": { "set": "units", "on": "row.unit" } },
            "by": { "field": "order", "set": "orders", "column": "id" },
            "codes": { "blocking": [{ "list": "row.issues" }, { "code": "Missing", "when": "isEmpty(stock)" }, { "code": "Late", "when": "row.late" },
                { "code": "list", "when": "row.held" }] },
            "group": { "by": ["item"], "measures": { "gross": { "fn": "sum", "expr": "row.gross" }, "lines": { "fn": "count", "expr": "1" },
            "wrong": { "fn": "count", "expr": "1", "when": "row.wrong" }, "net": { "fn": "sum", "expr": "row.gross - 1" } } } }
        short = { "model": "shop.order", "fields": ["id", "workOrder", { "size": "quantity" }],
            "join": { "stock": { "set": "stocks", "on": ["item", "store"] }, "unit": { "set": "units", "on": "row.unit" } },
            "by": { "order": "orders" },
            "codes": { "blocking": ["row.issues", { "Missing": "isEmpty(stock)", "Late": "row.late" }, { "code": "list", "when": "row.held" }] },
            "group": { "by": ["item"], "measures": {
                "gross": "sum", "lines": "count", "wrong": { "fn": "count", "when": "row.wrong" }, "net": { "fn": "sum", "expr": "row.gross - 1" } } } }
        doc = {"sources": {"a": {"sets": {"lines": short}}}}
        self.assertEqual(whole, set_shapes.whole(doc)["sources"]["a"]["sets"]["lines"])
        self.assertEqual(whole, set_shapes.whole_set(whole))
        self.assertEqual({**short, "fields": whole["fields"]}, {**set_shapes.short_set(whole), "fields": whole["fields"]})

    def test_an_order_by_the_id_is_written_in_full(self):
        full = {"by": {"field": "id", "set": "demand", "column": "item"}}   # {"id": "demand.item"} reads as a text by language
        self.assertEqual(full, ss.set_shapes.short_set({"by": {"id": "demand.item"}}))

    def test_the_steps_of_a_form_are_short_too(self):
        save = {"steps": [{"handler": "record.create", "parameters": {"recordType": OWN, "map": {"a": "a"}}},
            {"handler": "workflow.cancel", "parameters": {"recordType": OWN, "flow": "shop.pay"}}]}
        doc = {"kind": "model", "key": OWN, "payload": {"model": {"module": "shop", "slug": "order"}, "fields": [], "form": {"order-new": {"save": save}}}}
        short = ss.short(doc)
        self.assertEqual([{"handler": "record.create", "map": {"a": "a"}}, {"handler": "workflow.cancel", "flow": "shop.pay"}],
            short["payload"]["form"]["order-new"]["save"]["steps"])
        self.assertEqual(short, ss.short(short))


if __name__ == "__main__":
    unittest.main()
