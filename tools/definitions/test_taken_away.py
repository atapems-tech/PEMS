"""What taken_away.py tells, on small definitions."""
import json
import unittest

import taken_away


def page(**more) -> str:
    return json.dumps({"key": "a.b", "payload": {"list": {"columns": [{"key": "code"}, {"key": "name"}], "rowActions": [
        {"key": "close", "action": "b-close", "confirm": {"en": "Close it?"}}]}, "sources": {"rows": {"permission": "B.View"}}, **more}})


class TakenAwayTests(unittest.TestCase):
    def test_the_same_definition_loses_nothing(self):
        self.assertEqual({}, taken_away.taken([page()], [page()]))

    def test_every_kind_of_part_is_told_by_its_name(self):
        more = {"buttons": [{"id": "new", "href": "/f/b-add?x=1"}], "filters": [{"name": "status"}], "measures": [{"name": "open"}], "fields": [{"slug": "note"}]}
        self.assertEqual({"a.b": ["count open", "field note", "filter status", "link /f/b-add"]}, taken_away.taken([page(**more)], [page()]))

    def test_a_question_and_a_changed_right_are_told(self):
        new = page().replace(', "confirm": {"en": "Close it?"}', "").replace("B.View", "C.View")
        self.assertEqual({"a.b": ["question of close", "right B.View of rows"]}, taken_away.taken([page()], [new]))

    def test_a_part_that_moved_to_another_changed_definition_is_not_told(self):
        self.assertEqual({}, taken_away.taken([page(), ""], ["", page()]))

    def test_a_commit_says_what_is_wanted(self):
        self.assertEqual(["column a", "count *"], taken_away.said("SCRUM-1: x\n\nTaken away: column a, count * - the list shows it\nother"))


if __name__ == "__main__":
    unittest.main()
