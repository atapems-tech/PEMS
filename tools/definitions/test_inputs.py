"""The look-up of inputs.py on a small made-up catalog.

    python -m unittest discover -s tools/definitions -p "test_*.py"
"""
import unittest

import inputs


def said(en, **more):
    return {"description": {"en": en, "fa": en}, **more}


CATALOG = {
    "shared": said("Shared inputs.", properties={"model": said("The model.", type="string"), "note": said("Why.", type="string")}),
    "action:shop.save": said("Saves an order.", include=["shared"], properties={
        "note": said("Its own words.", type="string"),
        "tries": said("How often.", type="integer", default=5, maximum=10),
        "line": said("One line.", **{"$ref": "#/inputs/shop.line"})}),
    "shop.line": said("A line of an order.", properties={"code": said("Its code.", type="string", required=True), "count": said("How many.", type="integer")}),
}
DOCUMENTS = [
    ("model/a.json", {"steps": [{"handler": "shop.save"}, {"handler": "shop.save", "line": {"code": "A"}}]}),
    ("model/b.json", {"line": {"code": "B", "count": 2}, "other": {"line": {"code": "C", "strange": 1, "more": 2}}}),
]


class Inputs(unittest.TestCase):
    def test_a_key_is_found_with_and_without_its_group(self):
        self.assertEqual(["action:shop.save"], inputs.named(CATALOG, "action:shop.save"))
        self.assertEqual(["action:shop.save"], inputs.named(CATALOG, "shop.save"))
        self.assertEqual([], inputs.named(CATALOG, "save"))

    def test_included_inputs_come_along_and_the_own_ones_win(self):
        found = inputs.inputs_of(CATALOG, "action:shop.save")
        self.assertEqual({"model", "note", "tries", "line"}, set(found))
        self.assertEqual("Its own words.", inputs.text(found["note"]))

    def test_a_word_is_found_in_names_and_texts(self):
        self.assertEqual(["action:shop.save > tries: How often."], inputs.holding(CATALOG, "often"))
        self.assertEqual(["shop.line > count: How many."], inputs.holding(CATALOG, "COUNT"))

    def test_a_line_says_type_default_and_limit(self):
        found = inputs.inputs_of(CATALOG, "action:shop.save")
        self.assertEqual("  tries (integer; default 5; maximum 10) How often.", inputs.line("tries", found["tries"], False))
        self.assertEqual("  line (shop.line; required) One line.", inputs.line("line", found["line"], True))

    def test_the_example_is_the_fullest_use_that_only_holds_known_inputs(self):
        self.assertEqual(("model/a.json", {"handler": "shop.save", "line": {"code": "A"}}), inputs.example(CATALOG, "action:shop.save", DOCUMENTS))
        self.assertEqual(("model/b.json", {"code": "B", "count": 2}), inputs.example(CATALOG, "shop.line", DOCUMENTS))
        self.assertIsNone(inputs.example(CATALOG, "shared", DOCUMENTS))

    def test_the_real_catalog_and_every_snapshot_can_be_read(self):
        catalog = inputs.load(inputs.CATALOG)["inputs"]
        for key in catalog:
            self.assertGreater(len(inputs.entry_lines(catalog, key, [])), 1, key)
        for path in inputs.MANIFESTS.glob("*.json"):
            self.assertTrue(inputs.component_lines(inputs.load(path)), path.name)


if __name__ == "__main__":
    unittest.main()
