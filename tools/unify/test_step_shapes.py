"""SCRUM-1444: the short steps (the same cases as PEMS.Tests/Definitions/StepShapesTests.cs)."""
import unittest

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
        self.assertEqual({"as": "x", "handler": "record.update", "parameters": {"map": {"a": "b"}}, "values": {"a": "literal:1"}},
            ss.short_step(full, OWN, flat=False))
        self.assertEqual({"handler": "values.compute", "parameters": {"other": 1}},
            ss.short_step({"handler": "values.compute", "parameters": {"other": 1}}, OWN))

    def test_names_that_read_as_languages_are_not_written_as_compute(self):
        full = {"handler": "values.compute", "parameters": {"values": {"id": "values.made"}}}
        self.assertEqual(full, ss.short_step(full, OWN))
        self.assertEqual({"handler": "values.compute", "compute": {"id": "1", "made": "2"}},
            ss.short_step({"handler": "values.compute", "parameters": {"values": {"id": "1", "made": "2"}}}, OWN))

    def test_the_steps_of_a_form_keep_what_the_designer_reads(self):
        save = {"steps": [{"handler": "record.create", "parameters": {"recordType": OWN, "map": {"a": "a"}}},
            {"handler": "workflow.cancel", "parameters": {"recordType": OWN, "flow": "shop.pay"}}]}
        doc = {"kind": "model", "key": OWN, "payload": {"model": {"module": "shop", "slug": "order"}, "fields": [], "form": {"order-new": {"save": save}}}}
        short = ss.short(doc)
        self.assertEqual([{"handler": "record.create", "parameters": {"map": {"a": "a"}}}, {"handler": "workflow.cancel", "flow": "shop.pay"}],
            short["payload"]["form"]["order-new"]["save"]["steps"])
        self.assertEqual(short, ss.short(short))


if __name__ == "__main__":
    unittest.main()
