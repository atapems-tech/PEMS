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
        "model": {"module": "shop", "slug": "order-line", "titleField": "code", "legacy": {"recordType": "shop-order-line"}, "origin": {"kind": "record-type", "key": "shop-order-line"}},
        "fields": [{"name": "code", "type": "text", "title": T("Code", "کد"), "maxLength": 20, "searchable": True},
                   {"name": "partId", "type": "lookup", "title": T("Part", "قطعه"), "target": "shop-part"},
                   {"name": "unitPrice", "type": "decimal", "title": T("Price", "قیمت")},
                   {"name": "total", "type": "decimal", "title": T("Total", "جمع"), "compute": "values.unitPrice * settings.taxRate", "settings": {"recordType": "shop-tax"}}],
        "access": {"permissions": {"read": "Shop.View", "create": "Shop.Admin", "edit": "Shop.Admin", "delete": "Shop.Admin"}},
        "defaults": {"unitPrice": 1},
        "list": {"page": "/p/shop-lines", "shop-lines": {"title": T("Lines", "ردیف‌ها"), "columns": ["code", "unitPrice"], "rows": {"fields": ["code", "unitPrice", "isActive"], "sort": ["-unitPrice"]}}}}
    return {"kind": "model", "key": "shop.order-line", "appKey": "core", "version": 1, "title": T("Line", "ردیف"), "payload": {**payload, **more}}


def names():
    tax = {"key": "shop.tax", "payload": {"model": {"origin": {"key": "shop-tax"}}, "fields": [{"name": "taxRate", "type": "decimal"}]}}
    return slugs.Names([model(), tax])


class SlugsTests(unittest.TestCase):
    def test_a_lookup_drops_its_id_unless_the_name_is_taken(self):
        fields = [{"name": "vendorId", "type": "lookup"}, {"name": "partId", "type": "lookup"}, {"name": "part", "type": "text"}, {"name": "externalId", "type": "text"}]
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
        self.assertEqual((rows["sort"], rows["as"]), (["-unit-price"], {"unitPrice": "unit-price", "isActive": "is-active"}))   # the pages and the saved views still ask unitPrice

    def test_what_the_script_does_not_know_is_refused_with_its_place(self):
        with self.assertRaisesRegex(slugs.Unknown, "reminders"):
            slugs.convert(names(), model(reminders={}), {})
        with self.assertRaisesRegex(slugs.Unknown, "'gone' is not a field"):
            names().field("shop-order-line", "gone")

    def test_the_rows_of_a_seed_keep_their_keys(self):
        seed = {"key": "lines", "list": "lines", "recordType": "shop-order-line", "rows": [{"key": "a", "values": {"unitPrice": 2}}]}
        self.assertEqual(slugs.seeds(names(), {"seed": [seed]})["seed"][0],
                         {"key": "lines", "list": "lines", "recordType": "shop.order-line", "keyField": "record-key", "rows": [{"key": "a", "values": {"unit-price": 2}}]})

    def test_a_field_with_choices_is_a_select_of_them(self):   # as ModelFieldLines.FormField
        m = ms.Model("shop.order-line", {"payload": {"model": {"module": "shop", "slug": "order-line"}, "fields": [
            {"slug": "kind", "type": "text", "title": T("Kind", "نوع"), "choices": [{"slug": "a", "title": T("A", "الف")}]}]}})
        line = m.form_field("kind")
        self.assertEqual((line["kind"], line["optionsFrom"]), ("select", "shop.order-line.kind.options"))


if __name__ == "__main__":
    unittest.main(verbosity=1)
