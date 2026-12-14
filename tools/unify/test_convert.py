#!/usr/bin/env python3
"""SCRUM-1313: the self-test of tools/unify/convert.py (standard library only).

    python tools/unify/test_convert.py
"""
from __future__ import annotations

import copy
import json
import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import convert as cv   # noqa: E402

T = lambda en, fa: {"en": en, "fa": fa}   # noqa: E731


def doc(kind, key, payload, **env):
    d = {"kind": kind, "key": key, "appKey": "core", "version": 1, "title": T(key, "ع " + key)}
    d.update(env)
    d["payload"] = payload
    return d


def world():
    docs = [
        doc("module", "shop", {"enabled": True, "order": 5}),
        doc("record-type", "shop-order", {"titleField": "code", "fields": [{"name": "code", "type": "text", "workflow": "shop-approval"}],
                                          "permissions": {"view": "Shop.View"}, "listPage": "/p/shop-orders", "unique": [["code"]],
                                          "rules": [{"when": "x", "message": T("m", "پ")}], "defaults": {"code": "A"}}),
        doc("model", "shop.line", {"titleField": "name", "fields": [{"slug": "name", "type": "text"}], "legacy": {"recordType": "shop-line-old"},
                                   "workflow": "line", "indexes": [["name"]], "rights": ["read"]}),
        doc("form", "shop-order", {"id": "shop-order", "columns": 2, "fields": [],
                                   "modes": {"create": {"actionKey": "shop-order-create"}, "edit": {"actionKey": "shop-order-edit"}}}),
        doc("data-source", "shop-order-grid", {"kind": "grid", "provider": "record", "parameters": {"recordType": "shop-order"}}),
        doc("page", "shop-orders", {"layout": "x", "route": "shop-orders", "regions": {"content": [
            {"inputs": {"url": "/d/shop-order-grid", "actions": [{"url": "/f/shop-order/{id}"}]}}]}}),
        doc("page", "shop-report", {"layout": "x", "route": "shop-report", "regions": {"content": [{"inputs": {"url": "/d/shop-report-src?x=1"}}]}}),
        doc("data-source", "shop-report-src", {"kind": "grid", "provider": "operation", "parameters": {"model": "X"}}),
        doc("page", "shop-board", {"layout": "x", "route": "shop-board", "regions": {"content": [{"inputs": {"url": "/d/shop-shared"}}]}}),
        doc("page", "shop-wall", {"layout": "x", "route": "shop-wall", "regions": {"content": [{"inputs": {"url": "/d/shop-shared"}}]}}),
        doc("data-source", "shop-shared", {"kind": "grid", "provider": "operation", "parameters": {}}),
        doc("action", "misc-thing", {"kind": "handler", "handler": "x", "parameters": {}}),
        doc("form", "misc-form", {"id": "misc-form", "columns": 1, "fields": [], "actionKey": "misc-save"}),
        doc("action", "misc-save", {"kind": "handler", "handler": "x", "redirect": "/f/misc-form", "parameters": {}}),
        doc("page", "misc-page", {"layout": "x", "route": "misc-page", "regions": {"content": [{"inputs": {"url": "/f/misc-form"}}]}}),
        doc("workflow", "shop-approval", {"module": "Shop", "context": "ShopOrder", "name": "Approval",
                                          "stages": [{"key": "check", "name": "Check", "nameFa": "بررسی"}],
                                          "transitions": [{"from": None, "to": "check", "action": "Start"}]}),
        doc("workflow", "shop.line", {"slug": "line", "model": "line", "statuses": [{"slug": "open", "title": T("Open", "باز"), "initial": True}],
                                      "transitions": [], "legacy": {"workflow": "shop-line", "recordType": "shop-line-old", "stages": {}}}),
        doc("workflow", "shop-line", {"module": "Shop", "context": "Line", "name": "Line", "stages": [], "transitions": []}),
        doc("screen", "shop.line.list", {"purpose": "list", "sort": "name"}),
        doc("reference-data", "shop-reference-data", {"lists": [{"key": "a", "list": "a", "recordType": "shop-order", "owner": "x", "rows": []}]}),
        doc("reference-data", "shop-mixed", {"lists": [{"key": "a", "recordType": "shop-order"}, {"key": "b", "recordType": "shop.line"}]}),
        doc("help-article", "shop-help", {"category": "c", "categoryTitle": T("C", "د"), "categoryIcon": "i", "articles": []}),
        doc("permission-set", "orders-access", {"module": "Shop", "permissions": ["Shop.View"]}),
        doc("route", "legacy-redirects", {"routes": [{"pattern": "p/old", "target": "/new"}]}),
    ]
    return {(d["kind"], d["key"]): d for d in docs}


MENUS_CS = '''
    private static readonly Section[] Sections =
    [
        new("shop", "Perm:Shop.View", 10, """{"en":"Shop","fa":"فروشگاه"}""", "bi-cart", """{"en":"Shop menu","fa":"منوی فروشگاه"}""", Hidden: true, LinkSuffix: "-link", Items:
        [   // a comment
            new(1, Page: "shop-orders"),
            new(2, Kind: "subheading", Key: "shop-sub", Title: """{"en":"Sub","fa":"زیر"}"""),
            new(3, Key: "shop-x", Url: "/shop/x", Rule: "Perm:shop.x.read", Hidden: false),
        ]),
    ];
'''


class ConvertTests(unittest.TestCase):
    def run_world(self, docs=None, placements=None, areas=None):
        docs = docs or world()
        conv = cv.convert(docs, cv.read_menus(MENUS_CS), placements or {}, areas or {})
        return docs, conv, conv.build()

    def test_every_old_file_comes_back_once_and_unchanged(self):
        docs, conv, out = self.run_world()
        self.assertEqual(cv.self_check(docs, out), [])
        self.assertEqual(conv.exceptions, [])

    def test_record_type_becomes_a_model_with_sections(self):
        _, _, out = self.run_world()
        m = out["model/core/shop.order.json"]
        self.assertEqual(m["kind"], "model")
        p = m["payload"]
        self.assertEqual(p["model"]["module"], "shop")
        self.assertEqual(p["model"]["slug"], "order")
        self.assertEqual(p["model"]["titleField"], "code")
        self.assertEqual(p["model"]["legacy"], {"recordType": "shop-order"})
        self.assertEqual(p["access"]["permissions"], {"view": "Shop.View"})
        self.assertEqual(p["list"], {"page": "/p/shop-orders"})
        self.assertEqual(p["rules"]["unique"], [["code"]])
        self.assertEqual(p["rules"]["validation"][0]["when"], "x")
        self.assertEqual(p["defaults"], {"code": "A"})
        self.assertEqual(list(p)[0], "model")

    def test_model_is_reshaped_into_sections(self):
        _, _, out = self.run_world()
        p = out["model/core/shop.line.json"]["payload"]
        self.assertEqual(p["model"]["legacy"], {"recordType": "shop-line-old"})
        self.assertEqual(p["model"]["workflow"], "line")
        self.assertEqual(p["storage"], {"indexes": [["name"]]})
        self.assertEqual(p["access"], {"rights": ["read"]})

    def test_ownership_rules(self):
        _, conv, _ = self.run_world()
        own = conv.owner
        self.assertEqual(own[("form", "shop-order")], ("model", "shop.order"))          # rule 1, through the derived action shop-order-create
        self.assertEqual(own[("data-source", "shop-order-grid")], ("model", "shop.order"))   # rule 1, recordType
        self.assertEqual(own[("page", "shop-orders")], ("model", "shop.order"))          # rule 2
        self.assertEqual(own[("page", "shop-report")], ("screen", "shop.report"))        # a page of no model heads a screen
        self.assertEqual(own[("data-source", "shop-report-src")], ("screen", "shop.report"))   # rule 3
        self.assertEqual(own[("data-source", "shop-shared")], ("module", "shop"))        # rule 4: two screens use it, key prefix
        self.assertEqual(own[("action", "misc-thing")], ("module", "core"))              # rule 4: appKey
        self.assertEqual(own[("form", "misc-form")], ("screen", "core.misc-page"))       # rule 3
        self.assertEqual(own[("action", "misc-save")], ("screen", "core.misc-page"))     # rule 3, the form/action cycle
        self.assertEqual(own[("reference-data", "shop-reference-data")], ("model", "shop.order"))   # one target: the model's seed
        self.assertEqual(own[("reference-data", "shop-mixed")], ("module", "shop"))      # several targets: the module's seed
        self.assertEqual(own[("help-article", "shop-help")], ("module", "shop"))
        self.assertEqual(own[("permission-set", "orders-access")], ("module", "shop"))   # its module name
        self.assertEqual(own[("route", "legacy-redirects")], ("module", "core"))

    def test_member_sections_keep_the_old_document_by_old_key(self):
        docs, _, out = self.run_world()
        member = out["model/core/shop.order.json"]["payload"]["forms"]["shop-order"]
        self.assertEqual(member["payload"], docs[("form", "shop-order")]["payload"])
        self.assertEqual(member["title"], docs[("form", "shop-order")]["title"])
        self.assertNotIn("appKey", member)
        screen = out["screen/core/shop.report.json"]["payload"]
        self.assertEqual(screen["screen"]["origin"], {"kind": "page", "key": "shop-report"})
        self.assertIn("shop-report", screen["pages"])

    def test_workflow_becomes_a_flow_with_legacy(self):
        _, _, out = self.run_world()
        old = out["flow/core/shop.approval.json"]["payload"]
        self.assertEqual(old["flow"]["context"], "ShopOrder")
        self.assertEqual(old["statuses"], [{"key": "check", "name": "Check", "nameFa": "بررسی"}])
        self.assertEqual(old["legacy"], {"workflow": "shop-approval", "recordType": "shop-order", "stages": {"check": "check"}})
        r1 = out["flow/core/shop.line.json"]["payload"]
        self.assertEqual(r1["flow"]["slug"], "line")
        self.assertEqual(r1["legacy"]["workflow"], "shop-line")
        # the old workflow an R1 flow replaced keeps its own container; its default key is taken
        self.assertIn("flow/core/shop.shop-line.json", out)

    def test_module_has_contents_and_menu(self):
        _, _, out = self.run_world()
        p = out["module/core/shop.json"]["payload"]
        self.assertEqual(p["module"]["slug"], "shop")
        self.assertEqual(p["module"]["enabled"], True)
        self.assertIn("shop.order", p["contents"]["models"])
        self.assertIn("shop.approval", p["contents"]["flows"])
        self.assertIn("shop.report", p["contents"]["screens"])
        menu = p["menu"]
        self.assertEqual(menu["rule"], "Perm:Shop.View")
        self.assertEqual(menu["title"], T("Shop", "فروشگاه"))
        self.assertEqual(menu["linkSuffix"], "-link")
        self.assertEqual(menu["items"][0], {"order": 1, "page": "shop-orders"})
        self.assertEqual(menu["items"][1]["kind"], "subheading")
        self.assertEqual(menu["items"][2]["hidden"], False)
        core = out["module/core/core.json"]
        self.assertEqual(set(core["title"]), {"en", "fa"})

    def test_payload_changes_are_caught(self):
        docs, _, out = self.run_world()
        broken = copy.deepcopy(out)
        broken["model/core/shop.order.json"]["payload"]["forms"]["shop-order"]["payload"]["columns"] = 3
        self.assertTrue(any("form shop-order: changed" in p for p in cv.self_check(docs, broken)))
        broken = copy.deepcopy(out)
        broken["model/core/shop.order.json"]["payload"]["access"]["permissions"]["view"] = "Shop.Read"
        self.assertTrue(any("record-type shop-order: changed" in p for p in cv.self_check(docs, broken)))
        broken = copy.deepcopy(out)
        del broken["module/core/core.json"]["payload"]["actions"]["misc-thing"]
        self.assertTrue(any("action misc-thing: in 0 containers" in p for p in cv.self_check(docs, broken)))
        broken = copy.deepcopy(out)
        broken["module/core/shop.json"]["payload"]["actions"] = {"misc-thing": out["module/core/core.json"]["payload"]["actions"]["misc-thing"]}
        self.assertTrue(any("action misc-thing: in 2 containers" in p for p in cv.self_check(docs, broken)))

    def test_an_unknown_payload_property_stops_the_run(self):
        docs = world()
        docs[("record-type", "shop-order")]["payload"]["colour"] = "red"
        with self.assertRaises(cv.ConvertError):
            self.run_world(docs)

    def test_a_container_is_refused_as_input(self):
        _, _, out = self.run_world()
        files = {"model/core/shop.order.json": cv.dump(out["model/core/shop.order.json"])}
        with self.assertRaises(cv.ConvertError):
            cv.parse_docs(files)

    def test_placements_by_hand_win(self):
        placements = {"help-article/shop-help": {"container": "screen/shop.report", "reason": "test"}}
        docs, conv, out = self.run_world(placements=placements)
        self.assertEqual(conv.owner[("help-article", "shop-help")], ("screen", "shop.report"))
        self.assertIn("shop-help", out["screen/core/shop.report.json"]["payload"]["help"])
        self.assertEqual(cv.self_check(docs, out), [])
        self.assertIn("test", cv.write_exceptions(conv, placements))

    def test_a_container_over_the_store_limit_is_an_exception(self):
        docs = world()
        docs[("action", "misc-thing")]["payload"]["parameters"]["big"] = "x" * (cv.MAX_BYTES + 10)
        _, conv, _ = self.run_world(docs)
        self.assertTrue(any("module/core/core.json" in e for e in conv.exceptions))

    def test_an_area_takes_the_shared_members_of_the_module_core_by_key_prefix(self):
        # SCRUM-1316: what rule 4 put in the module core goes to the headless screen of its area; what another rule placed stays
        areas = {"screen/core.shared-misc": {"title": T("Shared: misc", "مشترک: متفرقه"), "prefixes": ["misc"]}}
        docs, conv, out = self.run_world(areas=areas)
        self.assertEqual(conv.owner[("action", "misc-thing")], ("screen", "core.shared-misc"))
        self.assertEqual(conv.owner[("form", "misc-form")], ("screen", "core.misc-page"))   # rule 3 still decides
        area = out["screen/core/core.shared-misc.json"]
        self.assertEqual(area["payload"]["screen"], {"module": "core", "slug": "shared-misc"})
        self.assertIn("misc-thing", area["payload"]["actions"])
        self.assertEqual(set(area["title"]), {"en", "fa"})
        self.assertEqual(set(area["description"]), {"en", "fa"})
        self.assertNotIn("actions", out["module/core/core.json"]["payload"])
        self.assertIn("core.shared-misc", out["module/core/core.json"]["payload"]["contents"]["screens"])
        self.assertEqual(cv.self_check(docs, out), [])
        self.assertEqual([h for h in cv.unpack(area) if h["kind"] == "screen"], [])   # no head: it only holds members

    def test_an_area_may_not_take_the_key_of_another_container(self):
        with self.assertRaises(cv.ConvertError):
            self.run_world(areas={"screen/core.misc-page": {"title": T("x", "ی"), "prefixes": ["misc"]}})

    def test_a_container_over_70_percent_of_the_store_limit_is_a_problem(self):
        limit = int(cv.MAX_BYTES * cv.MAX_SHARE)
        self.assertEqual(cv.oversize({"a.json": b"x" * limit}), [])
        self.assertEqual(len(cv.oversize({"a.json": b"x" * (limit + 1)})), 1)

    def test_output_is_stable(self):
        _, _, a = self.run_world()
        _, _, b = self.run_world()
        self.assertEqual({k: cv.dump(v) for k, v in a.items()}, {k: cv.dump(v) for k, v in b.items()})


if __name__ == "__main__":
    unittest.main(verbosity=1)
