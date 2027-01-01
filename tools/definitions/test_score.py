"""score.py: nothing in the repository went backward, the table calculates right, and the chapter explains every criterion.

    python -m unittest discover -s tools/definitions -p "test_*.py"
"""
import json
import re
import subprocess
import unittest
from pathlib import Path
from unittest import mock

import score

STORE = json.loads(score.STORE.read_text(encoding="utf-8"))
CHAPTER = (score.ROOT / "docs/guidelines/16-criteria-and-checks.md").read_text(encoding="utf-8")


def row(open_, start, tokens=1, category="Works"):
    return {"category": category, "what": "things", "open": open_, "left": min(score.BULK, open_) * tokens, "whole": min(score.BULK, max(open_, start)) * tokens}


class Score(unittest.TestCase):
    def test_no_count_of_the_repository_went_up(self):
        places, gone = score.kept_out(score.found_now(), STORE["kept"])
        worse = {key: found for key, found in places.items() if len(found) > STORE["allowed"].get(key, 0)}
        self.assertEqual(({}, []), (worse, gone), "going backward; see python tools/definitions/score.py --open")

    def test_every_criterion_is_stored_and_stands_in_the_chapter_and_no_other(self):
        self.assertEqual(set(score.CRITERIA), set(STORE["allowed"]), "a new criterion is stored with score.py --update")
        self.assertEqual({*score.CRITERIA, *STORE["byHand"]}, set(re.findall(r"^\| `([a-z-]+)` ", CHAPTER, re.M)))
        self.assertEqual(set(score.CATEGORIES), {c[0] for c in score.CRITERIA.values()} | {h["category"] for h in STORE["byHand"].values()})

    def test_what_a_person_found_is_never_more_than_was_ever_found(self):
        self.assertEqual([], [key for key, h in STORE["byHand"].items() if len(h["open"]) > h["found"]])

    def test_the_percentage_is_the_part_of_the_work_that_is_done(self):
        self.assertEqual(75, score.percent([row(1, 4)]))
        self.assertEqual(50, score.percent([row(1, 1, tokens=10), row(0, 10)]), "a place that costs more weighs more")
        self.assertEqual(99, score.percent([row(1, 50), row(0, 900, tokens=10)]), "100 only when nothing is open")
        self.assertEqual(100, score.percent([row(0, 0)]))

    def test_a_count_above_the_stored_one_is_backward_a_lower_one_is_not(self):
        self.assertEqual(1, len(score.backward({"no-place": 2, "one-language": 3}, {"no-place": 1, "one-language": 5})))

    def test_a_touched_file_is_finished_with_the_change(self):
        changed = subprocess.run(["git", "diff", "--name-only", "HEAD~1", "HEAD", "--", "*.cs"], cwd=score.ROOT, capture_output=True, text=True).stdout.split()
        name = Path(changed[0]).name if changed else None
        places = {"reads-in-loops": [f"PEMS.Web/{name}:3: one query", "PEMS.Web/NotTouched.cs:3: one query"], "large-definitions": [f"{name}: 3000 lines"]}
        self.assertEqual([f"TOUCHED reads-in-loops: PEMS.Web/{name}:3: one query"] if name else [], score.left_open(places, "HEAD~1"))

    def test_a_place_kept_with_a_reason_does_not_count_and_is_named_when_it_is_gone(self):
        places, gone = score.kept_out({"no-place": ["a.json/x: one", "a.json/y: two"]}, {"no-place": {"a term": ["a.json/x", "b.json/z"]}})
        self.assertEqual(({"no-place": ["a.json/y: two"]}, 1), (places, len(gone)))

    def test_the_key_of_a_text_is_no_name_of_a_module(self):
        found = {"engine-names": ["A.cs :: entity Letter #1"], "loose-names": ["B.cs :: slug organization.assignmentExpired #1", "B.cs :: slug shop.order #1"]}
        with mock.patch.object(score.module_code, "snapshot", return_value=found):
            self.assertEqual(["A.cs :: entity Letter #1", "B.cs :: slug shop.order #1"], score.module_names())

    def test_the_name_of_an_entity_counts_only_where_the_file_reaches_the_entities(self):
        found = {"engine-names": ["A.cs :: entity Letter #1", "B.cs :: entity Letter #1"], "loose-names": []}
        files = {"A.cs": "using PEMS.Domain.Entities;\nvar one = new Letter();", "B.cs": "var size = PageSizes.Letter;"}
        with mock.patch.object(score.module_code, "snapshot", return_value=found), mock.patch.object(score, "tree", return_value=files):
            self.assertEqual(["A.cs :: entity Letter #1"], score.module_names())


if __name__ == "__main__":
    unittest.main()
