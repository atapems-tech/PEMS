"""The starting rows as a table (the same cases as PEMS.Tests/Definitions/SeedRowsTests.cs)."""
import unittest

import seed_rows as sr

SHORT = {"list": "kinds", "addMissing": ["code"], "columns": ["code", "order", "links.classes"],
    "rows": [["PUMP", 10, ["ROTATING", "FLUID"]], ["FAN", None, None], ["GEAR", 30, None]]}
WHOLE = {"list": "kinds", "addMissing": ["code"], "rows": [
    {"key": "PUMP", "links": {"classes": ["ROTATING", "FLUID"]}, "values": {"code": "PUMP", "order": 10}},
    {"key": "FAN", "values": {"code": "FAN"}}, {"key": "GEAR", "values": {"code": "GEAR", "order": 30}}]}


class SeedRows(unittest.TestCase):
    def test_a_row_is_the_list_of_its_values(self):
        self.assertEqual(WHOLE, sr.whole_list(SHORT))
        self.assertEqual(WHOLE, sr.whole_list(WHOLE))
        self.assertEqual(SHORT, sr.short_list(WHOLE))

    def test_the_key_is_said_when_it_does_not_follow(self):
        for source, columns, row, key in (({}, ["key", "name"], ["a", "x"], "a"), ({"keyField": "name"}, ["name"], ["x"], "x"),
                ({"table": {"matchBy": ["b", "a"]}}, ["a", "b"], ["1", "2"], "2.1")):
            self.assertEqual(key, sr.whole_list({**source, "columns": columns, "rows": [row]})["rows"][0]["key"])

    def test_what_a_table_cannot_say_stays_as_it_is(self):
        rows = [{"key": k, "values": {"code": k, "note": None}} for k in "abc"]   # a null that is written is not a value that is left out
        self.assertEqual({"rows": rows}, sr.short_list({"rows": rows}))
        self.assertEqual([["a"]], sr.whole_list({"columns": ["a", "b"], "rows": [["a"]]})["rows"])   # of another length: refused by the check


if __name__ == "__main__":
    unittest.main()
