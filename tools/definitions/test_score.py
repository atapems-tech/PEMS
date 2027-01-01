"""score.py: nothing in the repository went backward, and the table tells the truth.

    python -m unittest discover -s tools/definitions -p "test_*.py"
"""
import json
import unittest
from unittest import mock

import score


class Score(unittest.TestCase):
    def test_no_count_of_the_repository_went_up(self):
        allowed = json.loads(score.STORE.read_text(encoding="utf-8"))["allowed"]
        places = {key: list(find()) for key, (*_, find) in score.CRITERIA.items()}
        worse = {key: found for key, found in places.items() if len(found) > allowed.get(key, 0)}
        self.assertEqual({}, worse, "going backward; see python tools/definitions/score.py --open")
        self.assertEqual(set(score.CRITERIA), set(allowed), "a new criterion is stored with score.py --update")

    def test_the_key_of_a_text_is_no_name_of_a_module(self):
        found = {"engine-names": ["A.cs :: entity Letter #1"], "loose-names": ["B.cs :: slug organization.assignmentExpired #1", "B.cs :: slug shop.order #1"]}
        with mock.patch.object(score.module_code, "snapshot", return_value=found):
            self.assertEqual(["A.cs :: entity Letter #1", "B.cs :: slug shop.order #1"], score.module_names())

    def test_a_count_above_the_stored_one_is_backward_a_lower_one_is_not(self):
        self.assertEqual(1, len(score.backward({"no-place": 2, "one-language": 3}, {"no-place": 1, "one-language": 5})))

    def test_what_a_person_found_counts_until_its_line_is_out(self):
        places = {key: [] for key in score.CRITERIA}
        hand = {"edits": {"column": "Easy to edit", "what": "edits", "open": ["the title of a field"]}}
        self.assertIn("| Easy to edit | 1 of 2 | 1 | 1 edits |", score.table(places, hand))
        hand["edits"]["open"] = []
        self.assertIn("| Easy to edit | 2 of 2 | 0 | nothing |", score.table(places, hand))


if __name__ == "__main__":
    unittest.main()
