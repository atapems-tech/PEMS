"""python -m unittest discover -s tools/definitions"""
import unittest

import outline


class OutlineTests(unittest.TestCase):
    def test_code_gives_its_members_with_their_line_and_meaning(self):
        rows = outline.of_code("/// <summary>Rows.</summary>\npublic static class A\n{\n    /// <summary>One <c>row</c>.</summary>\n    public static int Of(int x) => x;\n    // no\n}\n")
        self.assertEqual(["    2 public static class A - Rows.", "    5     public static int Of(int x) - One row ."], rows)

    def test_a_definition_gives_its_sections_and_their_names(self):
        rows = outline.of_definition('{\n  "payload": {\n    "form": {\n      "a": {\n        "x": 1\n      },\n      "b": {}\n    }\n  }\n}')
        self.assertEqual(["    3 form  a@4  b@7"], rows)

    def test_every_shipped_definition_has_an_outline(self):
        shipped = outline.git("ls-files", "--", "PEMS.Persistence/Definitions/System")
        empty = [f for f in shipped if not outline.of_definition((outline.ROOT / f).read_text(encoding="utf-8-sig"))]
        self.assertEqual([], empty)


if __name__ == "__main__":
    unittest.main()
