"""SCRUM-1467: the fields of a form that no step reads (the same cases as PEMS.Tests/Definitions/LostPartsTests.cs)."""
import unittest

import lost_parts


class LostParts(unittest.TestCase):
    ACTIONS = {"save": {"handler": "action.steps", "parameters": {"steps": [{"handler": "record.save", "parameters": {"fields": ["name"]}}]}},
        "run": {"handler": "action.run", "parameters": {"action": "save"}}, "own": {"handler": "shop.save", "parameters": {}},
        "all": {"handler": "record.save", "parameters": {}}}

    def lost(self, action, *fields, **form):
        return lost_parts.lost({"actionKey": action, "fields": [{"name": "name", "kind": "text"}, *fields], **form}, self.ACTIONS)

    def test_a_field_no_step_reads(self):
        note = {"name": "note", "kind": "text"}
        self.assertEqual(["note"], self.lost("save", note))
        self.assertEqual(["note"], self.lost("run", note))
        for action in ("own", "all", "elsewhere"):
            self.assertEqual([], self.lost(action, note))

    def test_a_field_that_is_shown_or_steers(self):
        for field in ({"name": "note", "readOnly": True}, {"name": "note", "hidden": True}, {"name": "sure", "kind": "checkbox", "required": True}):
            self.assertEqual([], self.lost("save", field))
        self.assertEqual([], self.lost("save", {"name": "note"}, {"name": "name", "visibleWhen": "values.note == 1"}))
        self.assertEqual(["note"], self.lost("save", {"name": "note"}, title={"en": "note", "fa": "note"}))


if __name__ == "__main__":
    unittest.main()
