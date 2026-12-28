"""What a form, a page and a source say once (the same cases as PEMS.Tests/Definitions/AskedFieldsTests.cs)."""
import unittest

import model_sections as ms
import step_shapes as ss

OWN, X = "shop.order", {"title": {"en": "X", "fa": "X"}}
FIELDS = [{"slug": "code", "type": "text"}, {"slug": "due-date", "type": "date"}, {"slug": "supplier", "type": "lookup", "target": "shop.supplier"},
    {"slug": "is-late", "type": "bool"}]
LINES = ["code", {"field": "due-date"}, {"field": "supplier"}, {"name": "note"}]


def given(name: str, **sections) -> dict:
    doc = {"kind": "model", "key": OWN, "payload": {"model": {"module": "shop", "slug": "order"}, **{"fields": FIELDS, **sections}}}
    return next(d["payload"] for s, k, d, _ in ms.expand(OWN, ss.whole(doc)) if f"{s} {k}" == name)


class AskedFields(unittest.TestCase):
    def test_a_write_without_a_map_saves_what_the_form_asks(self):
        for save, names in (({"handler": "record.create"}, {"code": "code", "dueDate": "due-date", "supplierId": "supplier"}),
                ({"handler": "record.update", "map": ["*", "isLate", {"dueDate": None, "reason": "code"}]},
                 {"code": "code", "supplierId": "supplier", "isLate": "is-late", "reason": "code"}),
                ({"handler": "record.save", "map": ["code"]}, {"code": "code"})):
            self.assertEqual(names, given("actions x", form={"x": {**X, "save": save, "fields": LINES}})["parameters"]["map"])

    def test_a_way_of_the_form_saves_the_fields_it_asks_and_an_update_none_that_is_only_shown(self):
        for mode, handler, names in (("edit", "record.update", {"supplierId": "supplier"}),
                ("create", "record.create", {"code": "code", "supplierId": "supplier"})):
            way = {"fields": {"code": {"readOnly": True}, "dueDate": None}, "save": {"handler": handler}}
            self.assertEqual(names, given(f"actions x-{mode}", form={"x": {**X, "fields": LINES, mode: way}})["parameters"]["map"])

    def test_a_step_has_the_posted_values_without_naming_them_and_a_step_on_another_model_says_its_own(self):
        steps = given("actions x", form={"x": {**X, "fields": LINES, "save": {"steps": [
            {"handler": "record.create", "map": ["*", {"dueDate": None}], "values": {"code": "step:n.code"}},
            {"handler": "record.create", "recordType": "shop.note", "map": {"note": "text"}, "values": {"field": ["note"]}}]}}})["parameters"]["steps"]
        self.assertEqual({"code": "code", "supplierId": "supplier"}, steps[0]["parameters"]["map"])
        self.assertEqual({"code": "step:n.code"}, steps[0]["values"])
        self.assertEqual(({"note": "text"}, {"note": "field:note"}), (steps[1]["parameters"]["map"], steps[1]["values"]))

    def test_the_values_of_one_source_are_a_list_and_back(self):
        short = {"field": ["reason", "why"], "step:v": ["note", "code"], "a": "literal:1", "who": "context:who"}
        whole = {"reason": "field:reason", "why": "field:why", "note": "step:v.note", "code": "step:v.code", "a": "literal:1", "who": "context:who"}
        self.assertEqual(whole, ss.whole_values(short))
        self.assertEqual(short, ss.short_values(whole))
        self.assertEqual(whole, ss.whole_values({**{k: v for k, v in short.items() if k != "who"}, "context": ["who"]}))

    def test_a_line_nothing_names_has_the_title_of_the_field_of_the_model(self):
        fields = [{"slug": "code", "type": "text"}, {"slug": "awarded-bid", "type": "text", "title": X["title"]}]
        parts = {"content": [{"id": "t", "component": "def:related-table", "inputs": {"url": "/d/other", "columns": ["awardedBid", "nothing"]}},
            {"id": "f", "component": "page-filters", "inputs": {"fields": ["awardedBid"]}}]}
        content = given("pages o", detail={"o": {**X, "parts": parts}}, fields=fields)["regions"]["content"]
        self.assertEqual([{"key": "awardedBid", "header": X["title"]}, {"key": "nothing"}], content[0]["inputs"]["columns"])
        self.assertEqual(X["title"], content[1]["inputs"]["fields"][0]["label"])

    def test_a_source_that_opens_its_rows_says_the_permission_once(self):
        source = given("sources rows", sources={"rows": {"permission": "Shop.View", "opensRows": True, "fields": ["code"]}})
        self.assertEqual(("Shop.View", "Shop.View", False), (source["permission"], source["parameters"]["permission"], "opensRows" in source))

    def test_a_record_names_a_field_by_the_second_name_its_rows_give_it(self):
        part = {"id": "r", "component": "record-view", "inputs": {"id": "r", "fields": ["dueDate"]},
            "bindings": {"record": {"source": "/d/head", "idField": "id", "id": "1"}}}
        page = given("pages o", detail={"o": {**X, "parts": {"content": [part]}, "reads": {"head": {"fields": ["dueDate"]}}}})
        line = page["regions"]["content"][0]["inputs"]["fields"][0]
        self.assertEqual(("dueDate", "date"), (line["key"], line["type"]))


if __name__ == "__main__":
    unittest.main()
