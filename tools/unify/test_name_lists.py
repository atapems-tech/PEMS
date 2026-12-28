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

    def test_a_write_fills_the_fields_its_list_names(self):
        names, whole = ["issueDate", "number", {"from": "supplier"}], {"issueDate": "issue-date", "number": "number", "from": "supplier"}
        self.assertEqual(whole, ms.action(M, {"handler": "record.create", "map": names})["parameters"]["map"])
        self.assertEqual(names, nl.short_names(whole, lambda n: M.slug_of(n, OWN)))

    def test_one_name_beside_others_stays_an_object(self):
        whole = {"number": "number", "from": "supplier"}
        self.assertEqual(whole, nl.short_names(whole, str))

    def test_a_converted_model_names_only_the_old_names_that_are_not_the_camel_case_of_the_field(self):
        legacy = {"recordType": "shop-order", "choices": [{"column": "kindId", "field": "order-kind"}], "columns": {"no": "number"}}
        fields = [{"slug": "order-kind", "type": "choice"}, *M.payload["fields"]]
        whole = ac.whole_legacy({"model": {"slug": "order", "legacy": legacy}, "fields": fields}, OWN)
        self.assertEqual({"no": "number", "issueDate": "issue-date", "supplierId": "supplier"}, whole["model"]["legacy"]["columns"])
        self.assertEqual({k: v for k, v in legacy.items() if k != "recordType"}, ac.short_legacy(whole, OWN)["model"]["legacy"])

    def test_an_old_name_that_can_be_guessed_is_not_written(self):
        for payload, said, whole in (
            ({"model": {}}, True, {"recordType": "shop-order"}),
            ({"model": {}}, {"views": ["orders", {"key": "late", "columns": {"no": "number"}}]},
             {"recordType": "shop-order", "views": [{"key": "orders"}, {"key": "late", "columns": {"no": "number"}}]}),
            ({"flow": {}}, {"stages": ["planned"], "completed": "done"},
             {"recordType": "shop-order", "workflow": "shop-order", "stages": {"planned": "planned"}, "completed": "done"}),
            ({"flow": {}}, {"stages": ["planned"], "objectTypes": ["Order"]}, {"stages": {"planned": "planned"}, "objectTypes": ["Order"]})):
            short = {**payload, "legacy": said} if "flow" in payload else {"model": {"legacy": said}}
            long = {**payload, "legacy": whole} if "flow" in payload else {"model": {"legacy": whole}}
            self.assertEqual(long, ac.whole_legacy(short, OWN))
            self.assertEqual(short, ac.short_legacy(long, OWN))

    def test_a_source_is_written_short(self):
        self.assertEqual({"fields": ["id", "issueDate", {"name": "supplierId", "hidden": True}], "as": {"orderId": "id"}},
            nl.short_source(M, {"fields": ["id", "issue-date", {"name": "supplier", "hidden": True}],
                "as": {"issueDate": "issue-date", "supplierId": "supplier", "orderId": "id"}}))
