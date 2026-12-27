#!/usr/bin/env python3
"""SCRUM-1420: the self-test of tools/unify/slugs.py (standard library only).

    python tools/unify/test_slugs.py
"""
from __future__ import annotations

import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import model_sections as ms   # noqa: E402
import slugs   # noqa: E402

T = lambda en, fa: {"en": en, "fa": fa}   # noqa: E731


def model(**more):
    payload = {
        "model": {"module": "shop", "slug": "order-line", "titleField": "code", "legacy": {"recordType": "shop-order-line"},
        "origin": {"kind": "record-type", "key": "shop-order-line"}},
        "fields": [{"name": "code", "type": "text", "title": T("Code", "کد"), "maxLength": 20, "searchable": True},
                   {"name": "partId", "type": "lookup", "title": T("Part", "قطعه"), "target": "shop-part"},
                   {"name": "unitPrice", "type": "decimal", "title": T("Price", "قیمت")},
                   {"name": "total", "type": "decimal", "title": T("Total", "جمع"), "compute": "values.unitPrice * settings.taxRate",
                   "settings": {"recordType": "shop-tax"}}],
        "access": {"permissions": {"read": "Shop.View", "create": "Shop.Admin", "edit": "Shop.Admin", "delete": "Shop.Admin"}},
        "defaults": {"unitPrice": 1},
        "list": {"page": "/p/shop-lines",
        "shop-lines": {"title": T("Lines", "ردیف‌ها"), "columns": ["code", "unitPrice"],
        "rows": {"fields": ["code", "unitPrice", "isActive"], "sort": ["-unitPrice"]}}}}
    return {"kind": "model", "key": "shop.order-line", "appKey": "core", "version": 1, "title": T("Line", "ردیف"), "payload": {**payload, **more}}


def names():
    tax = {"key": "shop.tax", "payload": {"model": {"origin": {"key": "shop-tax"}}, "fields": [{"name": "taxRate", "type": "decimal"}]}}
    return slugs.Names([model(), tax])


class SlugsTests(unittest.TestCase):
    def test_a_lookup_drops_its_id_unless_the_name_is_taken(self):
        fields = [{"name": "vendorId", "type": "lookup"}, {"name": "partId", "type": "lookup"}, {"name": "part", "type": "text"},
            {"name": "externalId", "type": "text"}]
        self.assertEqual(slugs.slugs_of(fields), {"vendorId": "vendor", "partId": "part-id", "part": "part", "externalId": "external-id"})

    def test_the_model_keeps_its_old_names_for_everything_outside_it(self):
        p = slugs.convert(names(), model(), {})["payload"]
        self.assertEqual(p["model"]["legacy"], {"recordType": "shop-order-line", "columns": {"partId": "part", "unitPrice": "unit-price"}})
        self.assertEqual([f["slug"] for f in p["fields"]], ["code", "part", "unit-price", "total"])
        self.assertEqual(p["fields"][3]["formula"], "values['unit-price'] * settings['tax-rate']")
        self.assertEqual(p["fields"][3]["settings"], {"recordType": "shop.tax"})
        self.assertEqual((p["fields"][2]["default"], "defaults" in p), (1, False))
        self.assertEqual(p["access"]["permissions"]["read"], "Shop.View")
        rows = p["list"]["shop-lines"]["rows"]
        # the pages and the saved views still ask unitPrice
        self.assertEqual((rows["sort"], rows["as"]), (["-unit-price"], {"unitPrice": "unit-price", "isActive": "is-active"}))

    def test_what_the_script_does_not_know_is_refused_with_its_place(self):
        with self.assertRaisesRegex(slugs.Unknown, "indexes"):
            slugs.convert(names(), model(indexes=[]), {})
        with self.assertRaisesRegex(slugs.Unknown, "where"):
            names().where({"$or": []}, "shop-order-line")
        with self.assertRaisesRegex(slugs.Unknown, "'gone' is not a field"):
            names().field("shop-order-line", "gone")

    def test_the_rows_of_a_seed_keep_their_keys(self):
        seed = {"key": "lines", "list": "lines", "recordType": "shop-order-line", "rows": [{"key": "a", "values": {"unitPrice": 2}}]}
        self.assertEqual(slugs.seeds(names(), {"seed": [seed]})["seed"][0],
                         {"key": "lines", "list": "lines", "recordType": "shop.order-line", "keyField": "record-key",
                         "rows": [{"key": "a", "values": {"unit-price": 2}}]})

    def test_a_field_with_choices_is_a_select_of_them(self):   # as ModelFieldLines.FormField
        m = ms.Model("shop.order-line", {"payload": {"model": {"module": "shop", "slug": "order-line"}, "fields": [
            {"slug": "kind", "type": "text", "title": T("Kind", "نوع"), "choices": [{"slug": "a", "title": T("A", "الف")}]}]}})
        line = m.form_field("kind")
        self.assertEqual((line["kind"], line["optionsFrom"]), ("select", "shop.order-line.kind.options"))

    def test_rules_search_reminders_and_the_access_to_rows_name_slugs(self):
        text = T("A text", "یک متن")
        given = model(rules={"unique": [{"fields": ["code", "partId"], "message": text}],
                             "validation": [{"when": "values.unitPrice > 0 && lookups.of.recordKey != 'A'", "field": "unitPrice", "lookups": {"of": "partId"},
                             "message": text}]},
                      search={"fields": ["code"], "label": "code", "subLabel": "partId", "where": {"unitPrice": 1}, "url": "/p/x?id={id}", "title": text},
                      reminders=[{"name": "late", "when": "values.unitPrice > 1", "to": ["partId"], "title": T("{unitPrice}", "{unitPrice}"), "message": text,
                      "url": "/p/x?id={partId}"}],
                      access={"permissions": {}, "rowAccess": {"default": "all", "rules": [{"roles": ["A"], "where": {"partId": "$userDepartment"}}]}})
        part = {"key": "shop.part", "payload": {"model": {"origin": {"key": "shop-part"}}, "fields": [{"name": "code", "type": "text"}]}}
        tax = {"key": "shop.tax", "payload": {"model": {"origin": {"key": "shop-tax"}}, "fields": [{"name": "taxRate", "type": "decimal"}]}}
        p = slugs.convert(slugs.Names([given, part, tax]), given, {})["payload"]
        self.assertEqual(p["rules"]["unique"][0]["fields"], ["code", "part"])
        rule = p["rules"]["validation"][0]
        self.assertEqual((rule["when"], rule["field"], rule["lookups"]),
            ("values['unit-price'] > 0 && lookups.of['record-key'] != 'A'", "unit-price", {"of": "part"}))
        self.assertEqual((p["search"]["subLabel"], p["search"]["where"]), ("part", {"unit-price": 1}))
        self.assertEqual((p["reminders"][0]["to"], p["reminders"][0]["title"]["en"], p["reminders"][0]["url"]), (["part"], "{unit-price}", "/p/x?id={part}"))
        self.assertEqual(p["access"]["rowAccess"]["rules"][0]["where"], {"part": "$userDepartment"})

    def test_a_total_keeps_the_names_a_page_shows(self):
        asked = slugs.asked(names(), "shop-order-line", {"groupBy": ["partId", "code"], "filterable": ["partId"], "where": {"isActive": True},
                            "measures": [{"name": "tax", "fn": "expr", "expr": "settings.taxRate * measures.sum", "settings": "shop-tax"}]}, "here")
        self.assertEqual((asked["groupBy"], asked["filterable"], asked["as"]), (["part", "code"], ["part"], {"partId": "part"}))
        self.assertEqual(asked["measures"][0], {"name": "tax", "fn": "expr", "expr": "settings['tax-rate'] * measures.sum", "settings": "shop.tax"})

    def test_a_grid_that_stands_as_a_document_names_all_its_fields_and_options_have_no_second_names(self):
        grid = slugs.document(names(), "shop-order-line",
            {"provider": "record", "parameters": {"recordType": "shop-order-line", "fields": ["code", "partId", "unitPrice", "total", "isActive"]}}, "here")
        self.assertEqual((grid["fields"], grid["as"]["unitPrice"]), (["code", "part", "unit-price", "total", "is-active"], "unit-price"))
        self.assertNotIn("as",
            slugs.document(names(), "shop-order-line", {"provider": "record-options", "parameters": {"recordType": "shop-order-line", "label": "code"}},
            "here"))

    def test_a_create_that_says_more_than_its_convention_stays_written_out(self):
        create = {"handler": "record.create", "as": "row",
            "parameters": {"recordType": "shop-order-line", "map": {"code": "code", "partId": "partId"}, "unique": []}}
        page, title = "/p/shop-lines", T("Line", "ردیف")
        self.assertEqual(slugs.saved(names(), "shop-order-line", {"steps": [create], "redirect": page}, page, title, "here"), {})
        rows = {"handler": "record.createFrom", "as": "rows", "values": {"parentId": "step:row.id"},
            "parameters": {"recordType": "shop-order-line", "map": {"taxRate": "unitPrice"}, "parent": "partId", "limit": 5,
                "source": {"recordType": "shop-tax", "where": {"isActive": True}, "order": "taxRate"}}}
        create["parameters"]["required"] = []
        kept = slugs.saved(names(), "shop-order-line", {"steps": [create, rows]}, page, title, "here")["steps"]
        self.assertEqual(kept[0]["parameters"]["map"], {"code": "code", "part": "part"})
        self.assertEqual(kept[1]["parameters"],
            {"recordType": "shop.order-line", "map": {"tax-rate": "unit-price"}, "parent": "part", "limit": 5,
            "source": {"recordType": "shop.tax", "where": {"is-active": True}, "order": "tax-rate"}})
        with self.assertRaisesRegex(slugs.Unknown, "a unique rule"):
            slugs.saved(names(), "shop-order-line", {"steps": [{**create, "parameters": {**create["parameters"], "unique": [{"fields": ["code"]}]}}]}, page,
                title, "here")

    def test_a_choice_keeps_its_value_list_and_a_line_the_choices_that_are_written_out(self):
        levels = {"key": "shop.level",
            "payload": {"model": {"origin": {"key": "shop-level"}}, "fields": [{"name": "code", "type": "text"}], "sources": {"shop-level-options": {}}}}
        line = model(fields=[{"name": "code", "type": "text"}, {"name": "levelId", "type": "lookup", "target": "shop-level"},
            {"name": "state", "type": "choice", "list": "shop-state"}], defaults={}, list={},
                     form={"shop-line": {"fields": ["code", "levelId", {"name": "state", "visible": "values.levelId > 0"}]}})
        p = slugs.convert(slugs.Names([line, levels]), line, {})["payload"]
        self.assertEqual(p["fields"][2], {"slug": "state", "type": "choice", "list": "shop-state"})
        self.assertEqual(p["form"]["shop-line"]["fields"],
            ["code", {"name": "level", "optionsFrom": "shop-level-options"}, {"name": "state", "visible": "values.level > 0"}])


if __name__ == "__main__":
    unittest.main(verbosity=1)
