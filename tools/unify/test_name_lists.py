"""Names that only repeat each other are a list (the same cases as PEMS.Tests/Definitions/NameListsTests.cs)."""
import unittest

import adopted_columns as ac
import model_sections as ms
import name_lists as nl

OWN = "shop.order"
M = ms.Model(OWN, {"payload": {"model": {"module": "shop", "slug": "order"}, "fields": [{"slug": "issue-date", "type": "date"},
    {"slug": "supplier", "type": "lookup", "target": "shop.supplier"}, {"slug": "number", "type": "text"}]}})


class NameLists(unittest.TestCase):
    def test_a_source_reads_a_field_under_its_camel_name(self):
        for fields, read, second in [
            (["issueDate", "supplierId", "number", "isActive"], ["issue-date", "supplier", "number", "is-active"],
                {"issueDate": "issue-date", "supplierId": "supplier", "isActive": "is-active"}),
            (["id", {"name": "issueDate", "hidden": True}, "issue-date"], ["id", "issue-date"], {"issueDate": "issue-date"}),
            (["id", "issue-date"], ["id", "issue-date"], None),
        ]:
            with self.subTest(fields=fields):
                asked = ms.source(M, {"fields": fields})["parameters"]
                self.assertEqual((read, second), (asked["fields"], asked.get("as")))

    def test_a_source_that_lists_no_fields_names_them_in_as(self):
        self.assertEqual({"issueDate": "issue-date", "orderId": "id"}, ms.source(M, {"as": ["issueDate", {"orderId": "id"}]})["parameters"]["as"])

    def test_rows_of_another_model_name_their_lookup_in_full(self):
        self.assertEqual({"supplierId": "supplier-id"}, ms.source(M, {"recordType": "shop.invoice", "fields": ["supplierId"]})["parameters"]["as"])
        self.assertEqual(["issueDate"], ms.source(M, {"recordType": "shop-invoice", "fields": ["issueDate"]})["parameters"]["fields"])

    def test_a_join_and_a_union_take_columns_under_their_own_names(self):
        whole = [{"join": {"source": "b", "columns": {"code": "code", "id": "id", "itemName": "name"}}}, {"union": {"source": "c", "columns": {"id": "id"}}}]
        short = [{"join": {"source": "b", "columns": ["code", "id", {"itemName": "name"}]}}, {"union": {"source": "c", "columns": ["id"]}}]
        self.assertEqual(whole, ms.source(M, {"stages": short})["parameters"]["stages"])
        self.assertEqual(short, nl.short_source(M, {"stages": whole})["stages"])

    def test_a_stage_written_short_is_written_out(self):
        read = {"recordType": "shop.item", "as": {"itemCode": "code"}, "computed": [{"name": "text", "expression": "row.code"}]}
        for short, whole in (
            ({"select": ["id", "code", {"name": "title"}]}, {"select": {"id": "id", "code": "code", "name": "title"}}),
            ({"group": {"by": ["area"], "first": ["code"], "measures": {"all": {"calc": "count"}}}},
             {"group": {"by": ["area"], "measures": {"all": {"calc": "count"}, "code": {"calc": "first", "of": "code"}}}}),
            ({"join": {"read": read, "match": {"item": "key"}, "columns": ["itemCode", "text", {"itemPlace": "place"}]}},
             {"join": {"read": {**read, "fields": ["id", "code", "place", "key"]}, "match": {"item": "key"},
                "columns": {"itemCode": "itemCode", "text": "text", "itemPlace": "place"}}})):
            with self.subTest(short=short):
                self.assertEqual([whole], ms.source(M, {"stages": [short]})["parameters"]["stages"])
                self.assertEqual([short], nl.short_source(M, {"stages": [whole]})["stages"])
        said = {"union": {"read": {"recordType": "shop.item", "fields": ["id", "code", "more"]}, "columns": {"k": "code"}}}
        self.assertEqual([said], ms.source(M, {"stages": [said]})["parameters"]["stages"])

    def test_a_write_fills_the_fields_its_list_names(self):
        names, whole = ["issueDate", "number", {"from": "supplier"}], {"issueDate": "issue-date", "number": "number", "from": "supplier"}
        self.assertEqual(whole, ms.action(M, {"handler": "record.create", "map": names})["parameters"]["map"])
        self.assertEqual(names, nl.short_names(whole, lambda n: M.slug_of(n, OWN)))

    def test_one_name_beside_others_stays_an_object(self):
        whole = {"number": "number", "from": "supplier"}
        self.assertEqual(whole, nl.short_names(whole, str))

    def test_an_old_name_that_can_be_guessed_is_not_written(self):
        for said, whole in (
            ({"stages": ["planned"], "completed": "done"},
             {"recordType": "shop-order", "workflow": "shop-order", "stages": {"planned": "planned"}, "completed": "done"}),
            ({"stages": ["planned"], "objectTypes": ["Order"]}, {"stages": {"planned": "planned"}, "objectTypes": ["Order"]})):
            short, long = {"flow": {}, "legacy": said}, {"flow": {}, "legacy": whole}
            self.assertEqual(long, ac.whole_legacy(short, OWN))
            self.assertEqual(short, ac.short_legacy(long, OWN))

    def test_a_source_is_written_short(self):
        self.assertEqual({"fields": ["id", "issueDate", {"name": "supplierId", "hidden": True}], "as": {"orderId": "id"}},
            nl.short_source(M, {"fields": ["id", "issue-date", {"name": "supplier", "hidden": True}],
                "as": {"issueDate": "issue-date", "supplierId": "supplier", "orderId": "id"}}))
