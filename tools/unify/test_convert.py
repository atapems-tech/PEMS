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
import model_sections as ms   # noqa: E402
import readable   # noqa: E402
import shorten   # noqa: E402

T = lambda en, fa: {"en": en, "fa": fa}   # noqa: E731


def doc(kind, key, payload, **env):
    d = {"kind": kind, "key": key, "appKey": "core", "version": 1, "title": T(key, "ع " + key)}
    d.update(env)
    d["payload"] = payload
    return d


def world():
    docs = [
        doc("module", "shop", {"enabled": True, "order": 5}),
        doc("record-type", "shop-order", {"titleField": "code", "fields": [{"name": "code", "type": "text", "title": T("Code", "کد"), "workflow": "shop-approval"}],
                                          "permissions": {"view": "Shop.View"}, "listPage": "/p/shop-orders", "unique": [["code"]],
                                          "rules": [{"when": "x", "message": T("m", "پ")}], "defaults": {"code": "A"}}),
        doc("model", "shop.line", {"titleField": "name", "fields": [{"slug": "name", "type": "text", "title": T("Name", "نام")}], "legacy": {"recordType": "shop-line-old"},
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
        doc("data-source", "shop-help", {"kind": "provider", "provider": "x"}),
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
        self.assertEqual(own[("data-source", "shop-help")], ("module", "shop"))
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
        placements = {"data-source/shop-help": {"container": "screen/shop.report", "reason": "test"}}
        docs, conv, out = self.run_world(placements=placements)
        self.assertEqual(conv.owner[("data-source", "shop-help")], ("screen", "shop.report"))
        self.assertIn("shop-help", out["screen/core/shop.report.json"]["payload"]["sources"])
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

    def test_a_module_area_takes_the_shared_members_into_a_headless_module(self):
        # SCRUM-1318 (W0-2): an area may be a module; a module with no module file is made without a head, with the area's title
        areas = {"module/misc": {"title": T("Miscellany", "متفرقه"), "prefixes": ["misc"]}}
        docs, conv, out = self.run_world(areas=areas)
        self.assertEqual(conv.owner[("action", "misc-thing")], ("module", "misc"))
        self.assertEqual(conv.owner[("form", "misc-form")], ("screen", "core.misc-page"))   # rule 3 still decides
        module = out["module/core/misc.json"]
        self.assertEqual(module["payload"]["module"], {"slug": "misc"})
        self.assertEqual(module["title"], T("Miscellany", "متفرقه"))
        self.assertEqual(set(module["description"]), {"en", "fa"})
        self.assertIn("misc-thing", module["payload"]["actions"])
        self.assertNotIn("actions", out["module/core/core.json"]["payload"])
        self.assertEqual([h for h in cv.unpack(module) if h["kind"] == "module"], [])   # no head: no module switch is added
        self.assertEqual(cv.self_check(docs, out), [])

    def test_a_module_with_a_module_file_takes_area_members_in_its_shared_sections(self):
        docs, conv, out = self.run_world(areas={"module/shop": {"title": T("Shop", "فروشگاه"), "prefixes": ["misc"]}})
        shop = out["module/core/shop.json"]
        self.assertIn("misc-thing", shop["payload"]["actions"])
        self.assertEqual(shop["payload"]["module"]["origin"]["kind"], "module")   # its head stays
        self.assertEqual(shop["title"], docs[("module", "shop")]["title"])
        self.assertEqual(cv.self_check(docs, out), [])

    def test_the_longest_area_prefix_wins_and_one_prefix_in_two_areas_is_refused(self):
        areas = {"module/misc": {"title": T("M", "م"), "prefixes": ["misc"]}, "module/things": {"title": T("T", "ت"), "prefixes": ["misc-thing"]}}
        docs, conv, out = self.run_world(areas=areas)
        self.assertEqual(conv.owner[("action", "misc-thing")], ("module", "things"))
        self.assertEqual(cv.self_check(docs, out), [])
        with self.assertRaises(cv.ConvertError):
            self.run_world(areas={"module/misc": {"title": T("M", "م"), "prefixes": ["misc"]}, "screen/core.shared-x": {"title": T("X", "ا"), "prefixes": ["misc"]}})

    def test_a_module_area_with_no_member_is_made_as_an_empty_home(self):
        _, conv, out = self.run_world(areas={"module/permits": {"title": T("Permits", "مجوزها"), "prefixes": []}})
        self.assertEqual(out["module/core/permits.json"]["payload"], {"module": {"slug": "permits"}})
        with self.assertRaises(cv.ConvertError):
            self.run_world(areas={"module/Bad Key": {"title": T("B", "ب"), "prefixes": []}})

    def files_of(self, out):
        return {path: cv.dump(doc) for path, doc in out.items()}

    def test_the_check_holds_after_a_container_is_edited(self):
        # SCRUM-1318 (W0-3): --check checks the containers as they are, not against a regeneration from the frozen source ref
        areas = {"module/misc": {"title": T("Misc", "متفرقه"), "prefixes": ["misc"]}}
        _, _, out = self.run_world(areas=areas)
        menus = cv.read_menus(MENUS_CS)
        self.assertEqual(cv.check_containers(self.files_of(out), menus), [])
        edited = copy.deepcopy(out)
        edited["module/core/misc.json"]["payload"]["actions"]["misc-thing"]["payload"]["parameters"]["x"] = 1   # a later wave's edit
        edited["module/core/misc.json"]["payload"]["actions"]["misc-new"] = {"version": 1, "title": T("N", "ن"), "payload": {"kind": "handler"}}
        self.assertEqual(cv.check_containers(self.files_of(edited), menus), [])

    def test_the_check_finds_a_key_held_twice_a_wrong_section_a_wrong_path_and_a_changed_menu(self):
        _, _, out = self.run_world(areas={"module/misc": {"title": T("Misc", "متفرقه"), "prefixes": ["misc"]}})
        menus = cv.read_menus(MENUS_CS)
        twice = copy.deepcopy(out)
        twice["module/core/shop.json"]["payload"]["actions"] = {"misc-thing": out["module/core/misc.json"]["payload"]["actions"]["misc-thing"]}
        self.assertTrue(any(p.startswith("action misc-thing: held by 2 containers") for p in cv.check_containers(self.files_of(twice), menus)))
        section = copy.deepcopy(out)
        section["module/core/misc.json"]["payload"]["widgets"] = {}
        self.assertTrue(any("['widgets']" in p for p in cv.check_containers(self.files_of(section), menus)))
        members = copy.deepcopy(out)
        members["module/core/misc.json"]["payload"]["actions"] = ["misc-thing"]
        self.assertTrue(any("section 'actions'" in p for p in cv.check_containers(self.files_of(members), menus)))
        files = self.files_of(out)
        files["module/core/elsewhere.json"] = files.pop("module/core/misc.json")
        self.assertTrue(any(p.startswith("module/core/elsewhere.json: not a container") for p in cv.check_containers(files, menus)))
        menu = copy.deepcopy(out)
        menu["module/core/shop.json"]["payload"]["menu"]["order"] = 99
        self.assertTrue(any(p.startswith("menu of shop") for p in cv.check_containers(self.files_of(menu), menus)))
        head = copy.deepcopy(out)
        head["model/core/shop.order.json"]["payload"]["model"]["origin"]["props"].append("gone")
        self.assertTrue(any("does not give back" in p for p in cv.check_containers(self.files_of(head), menus)))

    def test_the_check_wants_every_container_in_the_contents_of_one_module(self):   # SCRUM-1417
        _, _, out = self.run_world()
        menus = cv.read_menus(MENUS_CS)
        for change, wanted in ((lambda c: c["models"].remove("shop.order"), "model shop.order: in the contents of no module"),
                               (lambda c: c["models"].append("shop.order"), "model shop.order: in the contents of 2 modules"),
                               (lambda c: c["screens"].append("shop.gone"), "lists the screen shop.gone, which is not there")):
            bad = copy.deepcopy(out)
            change(bad["module/core/shop.json"]["payload"]["contents"])
            self.assertTrue(any(wanted in p for p in cv.check_containers(self.files_of(bad), menus)), wanted)

    def test_the_check_finds_a_menu_the_sidebar_cannot_read(self):
        # SCRUM-1250 (N1): the menu section is the source of its module's sidebar section now, so --check reads it as the engine does (no menu file)
        _, _, out = self.run_world()
        self.assertEqual(cv.check_containers(self.files_of(out)), [])
        bad = copy.deepcopy(out)
        menu = bad["module/core/shop.json"]["payload"]["menu"]
        menu["colour"] = "red"
        menu["items"][0]["badge2"] = 1
        menu["items"].append({"order": 9, "page": "nowhere"})
        menu["items"].append({"order": 10, "page": "shop-orders", "title": T("Again", "دوباره")})
        problems = cv.check_containers(self.files_of(bad))
        for text in ("menu.colour is not", "menu.items[0].badge2 is not", "menu.items[3] has no title", "menu.items[4] uses the key shop-orders-link twice"):
            self.assertTrue(any(text in p for p in problems), text)

    def test_the_check_reads_the_place_of_a_model_or_a_screen(self):
        # SCRUM-1387: a place names a submenu a module has, a page a container holds and a key of its own
        _, _, out = self.run_world()
        path = next(p for p in out if p.startswith("screen/") and len(out[p]["payload"].get("pages") or {}) == 1)
        place = {"in": "shop", "order": 5}
        out[path]["payload"]["menu"] = place
        self.assertEqual(cv.check_containers(self.files_of(out)), [])
        out[path]["payload"]["menu"] = {"links": [dict(place, colour="red"), {"in": "nowhere", "order": "x", "page": "gone"}, dict(place)]}
        found = "\n".join(cv.check_containers(self.files_of(out)))
        for text in ("links[0].colour is not", "no module has the submenu nowhere", "order is a whole number", "no container holds the page gone", "is already in"):
            self.assertIn(text, found)

    def test_flow_timers_and_model_singleton_reminders_and_search_have_their_sections_and_come_back(self):
        # SCRUM-1250 (N4): the rows of HEAD_MAP for them (and of DefinitionSections.Heads and chapter 14)
        docs = world()
        docs[("model", "shop.line")]["payload"].update({"singleton": True, "reminders": [{"field": "name"}], "search": {"fields": ["name"]}})
        docs[("workflow", "shop.line")]["payload"]["timers"] = [{"status": "open", "afterHours": 4, "notify": ["X"]}]
        docs, conv, out = self.run_world(docs)
        self.assertEqual(cv.self_check(docs, out), [])
        model = out["model/core/shop.line.json"]["payload"]
        self.assertEqual(model["model"]["singleton"], True)
        self.assertEqual(model["reminders"], [{"field": "name"}])
        self.assertEqual(model["search"], {"fields": ["name"]})
        self.assertEqual(out["flow/core/shop.line.json"]["payload"]["timers"], [{"status": "open", "afterHours": 4, "notify": ["X"]}])

    def test_the_check_applies_the_size_guard(self):
        _, _, out = self.run_world()
        files = self.files_of(out)
        files["module/core/core.json"] = files["module/core/core.json"].replace('"slug": "core"', '"slug": "core", "pad": "' + "x" * int(cv.MAX_BYTES * cv.MAX_SHARE) + '"')
        self.assertTrue(any("over 70%" in p for p in cv.check_containers(files, cv.read_menus(MENUS_CS))))

    def test_a_container_over_70_percent_of_the_store_limit_is_a_problem(self):
        limit = int(cv.MAX_BYTES * cv.MAX_SHARE)
        self.assertEqual(cv.oversize({"a.json": b"x" * limit}), [])
        self.assertEqual(len(cv.oversize({"a.json": b"x" * (limit + 1)})), 1)

    def test_the_sections_of_a_model_give_the_example_and_the_members_come_back_as_the_same_sections(self):   # SCRUM-1328
        example = json.loads((cv.ROOT / "PEMS.Tests/TestData/model-sections.json").read_text(encoding="utf-8"))
        model = example["model"]
        gives = {f"{s} {k}": {**d, "at": at} for s, k, d, at in ms.expand(model["key"], model)}
        self.assertEqual(gives, example["gives"])
        for container in example["short"]:   # SCRUM-1429: short members, a form that names the fields it fills, and the columns with the name of their field
            self.assertEqual({f"{s} {k}": {**d, "at": at} for s, k, d, at in ms.expand(container["key"], container)}, container["gives"])
            if "columns" in container:
                self.assertEqual(ms.whole_storage(container["payload"])["storage"]["adopt"]["columns"], container["columns"])
            if "fields" in container:   # SCRUM-1443: the titles the names and the values give
                self.assertEqual(ms.whole(container["payload"])["fields"], container["fields"])
            long = readable.lengthened({k: v for k, v in container.items() if k not in ("gives", "columns", "fields")})
            short = shorten.shorten(long, readable.users({"x": long}))
            self.assertEqual(ms.norm(readable.lengthened(short)), ms.norm(long), "shortened, it gives the same")
            self.assertLess(len(ms.norm(short["payload"])), len(ms.norm(long["payload"])))
            if "fields" in container:
                self.assertEqual({k: short["payload"][k] for k in ("fields", "views")}, {k: container["payload"][k] for k in ("fields", "views")}, "each label a default gives is out again")
        old = copy.deepcopy(model)
        old["payload"] = {k: v for k, v in old["payload"].items() if k not in ms.SECTIONS}
        for name, member in example["gives"].items():
            section, key = name.split(" ")
            old["payload"].setdefault(section, {})[key] = {k: v for k, v in member.items() if k != "at"}
        new, stays = readable.convert_model(old, readable.users({"model/core/shop.order.json": old}))
        self.assertEqual(sorted((k, a) for k, a in readable.given({"model/core/shop.order.json": new}).items() if k[0] != "container"),
                         sorted((k, a) for k, a in readable.given({"model/core/shop.order.json": old}).items() if k[0] != "container"), "the same definitions")
        self.assertEqual({s: sorted(new["payload"][s]) for s in ms.SECTIONS}, {s: sorted(k for k, e in model["payload"][s].items() if isinstance(e, dict)) for s in ms.SECTIONS})
        self.assertEqual(new["payload"]["list"]["shop-order"]["columns"], model["payload"]["list"]["shop-order"]["columns"])

    def test_a_label_is_left_out_only_where_a_default_gives_the_same(self):   # SCRUM-1443
        self.assertEqual([ms.standard(n) for n in ("status", "statusText", "project-id", "title-fa", "Id", "caliber", None)],
                         [ms.STANDARD["status"], ms.STANDARD["status"], ms.STANDARD["project"], ms.STANDARD["titleFa"], None, None, None])
        for field in ({"slug": "status", "title": T("State", "وضعیت")}, {"slug": "caliber", "title": T("Size", "اندازه")}, {"slug": "status", "title": None}):
            self.assertEqual(shorten.bare_field(field), field)
        self.assertEqual(shorten.bare_field({"slug": "status", "title": ms.STANDARD["status"], "choices": [{"slug": "a", "value": "A", "title": T("A", "A")}, {"slug": "b", "title": T("b", "b")}]}),
                         {"slug": "status", "choices": [{"slug": "a", "value": "A"}, {"slug": "b", "title": T("b", "b")}]})
        kept = {"key": "status", "type": "badge"}   # a column without a header stays as it is: the grid heads it
        self.assertEqual(shorten.short_column(ms.Model("shop.x", doc("screen", "shop.x", {})), kept, None), kept)

    def test_a_page_leaves_the_texts_of_its_container_out_and_gets_them_back(self):   # SCRUM-1443
        screen = doc("screen", "shop.lines", {"screen": {"module": "shop", "slug": "lines"}, "pages": {
            "same": {"title": T("Lines", "ردیف‌ها"), "description": T("All lines", "همه"), "layout": "x"}, "own": {"title": T("Mine", "من"), "layout": "x"},
            "described": {"title": T("Lines", "ردیف‌ها"), "layout": "x"}}, "sources": {"rows": {"title": T("Lines", "ردیف‌ها"), "kind": "grid", "provider": "x"}}})
        screen |= {"title": T("Lines", "ردیف‌ها"), "description": T("All lines", "همه")}
        short = shorten.untitled(screen)
        self.assertEqual({k: sorted(e) for s in ("pages", "sources") for k, e in short["payload"][s].items()},
                         {"same": ["layout"], "own": ["layout", "title"], "described": ["layout", "title"], "rows": ["kind", "provider"]}, "a page described by its title keeps it")
        self.assertEqual(ms.norm(cv.unpack(short)), ms.norm(cv.unpack(screen)))

    def test_a_table_beside_other_parts_goes_into_the_model_of_its_rows_and_the_page_names_it(self):   # SCRUM-1428
        model = doc("model", "shop.line", {"model": {"module": "shop", "slug": "line"}, "fields": [{"slug": "name", "type": "text", "title": T("Name", "نام")}]})
        grid = {"version": 1, "title": T("Rows", "ردیف‌ها"), "payload": {"kind": "grid", "provider": "record", "parameters": {"recordType": "shop.line"}}}
        table = {"id": "lines", "component": "data-grid", "tab": "rows", "settings": {"pageSize": 5, "variant": "embedded", "density": "compact"},
                 "inputs": {"id": "order-lines", "url": "/d/shop-lines?f.order=eq:{{params.id|url}}", "columns": [{"key": "name", "width": 90}]}}
        page = {"version": 1, "title": T("Order", "سفارش"), "payload": {"layout": "detail-page", "route": "shop-order-details", "regions": {"content": [{"id": "head", "component": "heading"}, table]}}}
        screen = doc("screen", "shop.order-details", {"screen": {"module": "shop", "slug": "order-details"}, "pages": {"shop-order-details": page}, "sources": {"shop-lines": grid}})
        docs = {"model/core/shop.line.json": model, "screen/core/shop.order-details.json": screen}
        before = readable.given(copy.deepcopy(docs))
        self.assertEqual(readable.bring_tables(docs, readable.record_names(docs), {"model/core/shop.line.json"}), {"screen/core/shop.order-details.json"})
        self.assertEqual(page["payload"]["regions"]["content"][1], {"id": "lines", "component": "def:shop-lines", "tab": "rows", "inputs": {"asked": "?f.order=eq:{{params.id|url}}"}})
        readable.bring_members(docs, readable.record_names(docs), {"model/core/shop.line.json"})
        docs["model/core/shop.line.json"], stays = readable.convert_model(model, readable.users(docs))
        entry = docs["model/core/shop.line.json"]["payload"]["list"]["shop-lines"]
        self.assertEqual((entry["table"], entry["settings"], entry["args"]), ("data-grid", {"pageSize": 5}, {"id": "order-lines"}))
        self.assertIn("rows", entry)
        self.assertEqual(readable.given(docs)[("page", "shop-order-details")], before[("page", "shop-order-details")], "the users see the same table")

    def test_a_screen_that_shows_one_model_moves_into_it_with_its_menu_place(self):   # SCRUM-1328
        model = doc("model", "shop.line", {"model": {"module": "shop", "slug": "line"}, "fields": [{"slug": "name", "type": "text", "title": T("Name", "نام")}], "menu": {"in": "shop", "order": 1}})
        page = {"version": 1, "title": T("Lines", "ردیف‌ها"), "payload": {"layout": "list-page", "route": "shop-lines", "args": {"url": "/d/shop-lines-grid"}}}
        grid = {"version": 1, "title": T("Rows", "ردیف‌ها"), "payload": {"kind": "grid", "provider": "record", "parameters": {"recordType": "shop.line"}}}
        screen = doc("screen", "shop.lines", {"screen": {"module": "shop", "slug": "lines", "origin": {"kind": "page", "key": "shop-lines"}}, "menu": {"in": "shop", "order": 2},
                                              "pages": {"shop-lines": page}, "sources": {"shop-lines-grid": grid}})
        docs = {"model/core/shop.line.json": model, "screen/core/shop.lines.json": screen}
        self.assertEqual(readable.model_of(screen, readable.record_names(docs), readable.sources_of(docs)), "model/core/shop.line.json")
        readable.move_screen(screen, model)
        self.assertEqual(model["payload"]["menu"], {"links": [{"in": "shop", "order": 1, "model": "shop.line"}, {"in": "shop", "order": 2, "page": "shop-lines"}]})
        self.assertEqual(model["payload"]["pages"], {"shop-lines": page})

    def test_a_page_with_a_filter_beside_its_list_goes_to_the_model_of_the_list(self):   # SCRUM-1423
        def grid(record):
            return {"version": 1, "title": T("Rows", "ردیف‌ها"), "payload": {"kind": "grid", "provider": "record", "parameters": {"recordType": record}}}
        def lines(url):
            return {"id": "lines", "component": "data-grid", "inputs": {"id": "lines", "url": url, "columns": [{"key": "name", "header": T("Name", "نام")}]}}
        def screen(*parts):
            page = {"version": 1, "title": T("Lines", "ردیف‌ها"), "payload": {"layout": "detail-page", "route": "shop-lines", "regions": {"content": [*parts]}}}
            return doc("screen", "shop.lines", {"screen": {"module": "shop", "slug": "lines", "origin": {"kind": "page", "key": "shop-lines"}}, "pages": {"shop-lines": page},
                                                "sources": {"lines-grid": grid("shop.line"), "units": grid("shop.unit")}})
        filters = {"id": "filters", "component": "page-filters", "bindings": {"filterOptions": [{"field": "unit", "source": "/d/units"}]}}
        models = {f"model/core/shop.{s}.json": doc("model", f"shop.{s}", {"model": {"module": "shop", "slug": s}, "fields": [{"slug": "name", "type": "text", "title": T("Name", "نام")}]}) for s in ("line", "unit")}

        def home(page):
            docs = {**models, "screen/core/shop.lines.json": page}
            return readable.model_of(page, readable.record_names(docs), readable.sources_of(docs))
        listed = screen(filters, lines("/d/lines-grid?f.unit={{params.unit|url}}"))
        self.assertEqual(home(listed), "model/core/shop.line.json")
        self.assertIsNone(home(screen(filters, lines("/d/lines-grid"), lines("/d/units"))), "two lists: no one's page")
        self.assertIsNone(home(screen(filters, lines("/d/lines-grid?f.unit={{params.id|url}}"))), "the lines of one unit")
        model = copy.deepcopy(models["model/core/shop.line.json"])
        readable.move_screen(listed, model)
        new, _ = readable.convert_model(model, readable.users({"model/core/shop.line.json": model}))
        entry = new["payload"]["list"]["shop-lines"]
        self.assertEqual((entry["columns"], entry["parts"]["content"][1]), (["name"], {"id": "lines", "list": "data-grid"}))
        hidden = copy.deepcopy(new)
        hidden["payload"]["list"]["shop-lines"] = {k: v for k, v in entry.items() if k not in ("columns", "args")} | {"parts": listed["payload"]["pages"]["shop-lines"]["payload"]["regions"]}
        readable.open_lists(hidden)
        self.assertEqual(readable.convert_model(hidden, readable.users({"model/core/shop.line.json": hidden}))[0]["payload"]["list"], new["payload"]["list"], "a list hidden in a part gets its columns")

    def test_a_form_goes_to_the_one_model_it_saves_and_leaves_the_text_beside_it(self):   # SCRUM-1423
        def saves(*records):
            return {"version": 1, "title": T("Save", "ذخیره"), "payload": {"kind": "handler", "handler": "action.steps",
                    "parameters": {"steps": [{"handler": "record.create", "parameters": {"recordType": r, "map": {"name": "name"}}} for r in records]}}}
        form = {"version": 1, "title": T("Line", "ردیف"), "payload": {"id": "f", "fields": [{"name": "name"}]}}
        forms = {k: {**form, "payload": {**form["payload"], "actionKey": k}} for k in ("line-new", "both-new")}
        module = doc("module", "shop", {"module": {"key": "shop"}, "forms": forms, "actions": {"line-new": saves("shop.line"), "both-new": saves("shop.line", "shop.unit")}})
        text = cv.dump(module)
        docs = {"module/core/shop.json": module, **{f"model/core/shop.{s}.json": doc("model", f"shop.{s}", {"model": {"module": "shop", "slug": s}, "fields": []}) for s in ("line", "unit")}}
        left = readable.bring_members(docs, readable.record_names(docs), {"model/core/shop.line.json"})
        self.assertEqual(left, {"module/core/shop.json": {("forms", "line-new"), ("actions", "line-new")}})
        self.assertEqual(list(docs["model/core/shop.line.json"]["payload"]["forms"]), ["line-new"])
        rest = readable.without_members(text, left["module/core/shop.json"])
        self.assertEqual(json.loads(rest), module)
        self.assertTrue(set(rest.splitlines()) <= {*text.splitlines(), *(line.rstrip(",") for line in text.splitlines())}, "no other line of the file changed")

    def test_the_users_of_a_member_are_found_by_every_form_of_address(self):   # SCRUM-1328
        action = {"version": 1, "title": T("A", "الف"), "payload": {"kind": "handler", "handler": "record.toggle"}}
        model = doc("model", "shop.line", {"actions": {k: action for k in ("goods-row-take", "tools-row-take", "other-row-take")}, "sources": {"line-label": action}})
        review = {"version": 1, "title": T("Review", "بازبینی"), "payload": {"url": "/a/{{params.import|url}}-row-take", "image": "/x/line-label?id={id}"}}
        start = {"version": 1, "title": T("Start", "شروع"), "payload": {"goods": "/p/review?id={id}&import=goods", "tools": "/p/review?import=tools"}}
        used = readable.users({"model/core/shop.line.json": model, "screen/core/shop.review.json": doc("screen", "shop.review", {"pages": {"review": review, "start": start}})})
        by = {("pages", "review")}
        self.assertEqual({k: v for k, v in used.items() if k[0] != "pages"}, {("actions", "goods-row-take"): by, ("actions", "tools-row-take"): by, ("sources", "line-label"): by})

    def test_output_is_stable(self):
        _, _, a = self.run_world()
        _, _, b = self.run_world()
        self.assertEqual({k: cv.dump(v) for k, v in a.items()}, {k: cv.dump(v) for k, v in b.items()})


if __name__ == "__main__":
    unittest.main(verbosity=1)
