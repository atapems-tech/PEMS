"""python -m unittest discover -s tools/definitions"""
import re
import unittest
from pathlib import Path

import where

PAGE = where.ROOT / "docs" / "how-to" / "find-your-way.md"


class WhereTests(unittest.TestCase):
    def test_every_word_has_to_fit_and_the_name_counts_most(self):
        self.assertEqual(0, where.rank("a/RowAccess.cs", "who sees a row", ["row", "price"]))
        named, told = where.rank("a/RowAccess.cs", "", ["row"]), where.rank("a/Grid.cs", "reads a row", ["row"])
        self.assertGreater(named, told)
        self.assertGreater(told, 0)
        self.assertGreater(named, where.rank("PEMS.Tests/RowAccess.cs", "", ["row"]))

    def test_the_key_of_an_action_leads_to_the_file_that_runs_it(self):
        self.assertIn("PEMS.Web/Definitions/RecordChangeActions.cs", where.handlers("record.save"))
        self.assertEqual([], where.handlers("no.such.key"))

    def test_the_graph_tells_only_links_of_files_that_did_not_change(self):
        nodes = [{"id": i, "label": label, "source_file": f"{i}.cs"} for i, label in (("a", "Grid.Read()"), ("b", "Rows"), ("c", "Page"), ("d", "Old"))]
        links = [{"source": s, "target": t, "relation": "calls", "source_file": f"{s}.cs"} for s, t in (("a", "b"), ("c", "a"), ("d", "a"))]
        self.assertEqual((["Rows"], ["Page"], 1), where.linked("Grid", {"nodes": nodes, "links": links}, {"d.cs"}))

    def test_the_page_names_only_files_that_exist(self):
        there = {Path(f).name for f in where.files()}
        named = set(re.findall(r"`([A-Z][\w.]+\.cs)`", PAGE.read_text(encoding="utf-8")))
        self.assertGreater(len(named), 15)
        self.assertEqual(set(), named - there)


if __name__ == "__main__":
    unittest.main()
