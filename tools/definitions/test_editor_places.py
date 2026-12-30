"""editor_places.py on a small made-up catalog.

    python -m unittest discover -s tools/definitions -p "test_*.py"
"""
import copy
import unittest

import editor_places as places


def said(en, **more):
    return {"description": {"en": en, "fa": "؟" + en}, **more}


CATALOG = {
    "definitions": {}, "documents": {},
    "kinds": {"model": said("A model.", type="object", properties={
        "fields": said("The fields.", type="array", tab="fields", items={"$ref": "#/inputs/field"})})},
    "inputs": {"field": said("A field.", type="object", properties={"code": said("Its code.", type="string")})},
}
TEXTS = {"texts": {"inputName.fields": {"en": "Fields", "fa": "فیلدها"}, "inputName.code": "columns.code"}, "columns": {"code": {"en": "Code", "fa": "کد"}}}
TABS = {("model", "fields")}


class EditorPlaces(unittest.TestCase):
    def missing(self, change=lambda catalog: None, tabs=TABS):
        catalog = copy.deepcopy(CATALOG)
        change(catalog)
        return [str(line) for line in places.without_a_place(catalog, TEXTS, tabs)]

    def test_a_catalog_whose_inputs_all_have_a_place_is_quiet(self):
        self.assertEqual([], self.missing())

    def test_a_section_of_a_tab_the_editor_does_not_show_is_named(self):
        self.assertTrue(any("fields" in line for line in self.missing(tabs=set())))

    def test_an_input_without_a_title_is_named(self):
        def add(catalog):
            catalog["inputs"]["field"]["properties"]["strange"] = said("Something new.", type="string")
        self.assertTrue(any("strange" in line for line in self.missing(add)))

    def test_an_input_nothing_is_known_about_is_named_until_it_has_a_reason(self):
        def add(catalog, **more):
            catalog["inputs"]["field"]["properties"]["code"] = said("Anything.", type="object", **more)
        self.assertTrue(self.missing(add))
        self.assertEqual([], self.missing(lambda catalog: add(catalog, asText={"en": "Written by a tool.", "fa": "ابزار می‌نویسد."})))


if __name__ == "__main__":
    unittest.main()
