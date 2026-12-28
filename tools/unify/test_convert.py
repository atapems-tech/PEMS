#!/usr/bin/env python3
"""The self-test of tools/unify/convert.py (standard library only).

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
import short_labels   # noqa: E402
import shorten   # noqa: E402

T = lambda en, fa: {"en": en, "fa": fa}   # noqa: E731


def doc(kind, key, payload, **env):
    d = {"kind": kind, "key": key, "appKey": "core", "version": 1, "title": T(key, "ع " + key)}
    d.update(env)
    d["payload"] = payload
    return d


def containers():
    """A small world of containers: two models, a flow of each kind, screens, forms, lists and two modules."""
    return json.loads(Path(__file__).with_name("test_containers.json").read_text(encoding="utf-8"))


class ConvertTests(unittest.TestCase):
    def files_of(self, out):
        return {path: cv.dump(doc) for path, doc in out.items()}

    def test_the_check_holds_after_a_container_is_edited(self):
        # --check checks the containers as they are, not against a regeneration from the frozen source ref
        out = containers()
        self.assertEqual(cv.check_containers(self.files_of(out)), [])
        edited = copy.deepcopy(out)
        edited["module/core/misc.json"]["payload"]["actions"]["misc-thing"]["payload"]["parameters"]["x"] = 1   # a later wave's edit
        edited["module/core/misc.json"]["payload"]["actions"]["misc-new"] = {"version": 1, "title": T("N", "ن"), "payload": {"kind": "handler"}}
        self.assertEqual(cv.check_containers(self.files_of(edited)), [])

    def test_the_check_finds_a_key_held_twice_a_wrong_section_and_a_wrong_path(self):
        out = containers()
        twice = copy.deepcopy(out)
        twice["module/core/shop.json"]["payload"]["actions"] = {"misc-thing": out["module/core/misc.json"]["payload"]["actions"]["misc-thing"]}
        self.assertTrue(any(p.startswith("action misc-thing: held by 2 containers") for p in cv.check_containers(self.files_of(twice))))
        section = copy.deepcopy(out)
        section["module/core/misc.json"]["payload"]["widgets"] = {}
        self.assertTrue(any("['widgets']" in p for p in cv.check_containers(self.files_of(section))))
        members = copy.deepcopy(out)
        members["module/core/misc.json"]["payload"]["actions"] = ["misc-thing"]
        self.assertTrue(any("section 'actions'" in p for p in cv.check_containers(self.files_of(members))))
        files = self.files_of(out)
        files["module/core/elsewhere.json"] = files.pop("module/core/misc.json")
        self.assertTrue(any(p.startswith("module/core/elsewhere.json: not a container") for p in cv.check_containers(files)))
        head = copy.deepcopy(out)
        head["model/core/shop.order.json"]["payload"]["storage"] = "gone"
        self.assertTrue(any("does not give what it holds" in p for p in cv.check_containers(self.files_of(head))))

    def test_the_check_finds_what_is_said_twice(self):
        out = containers()
        for path, section, value, wanted in (("model/core/shop.order.json", "model", {"module": "shop", "slug": "line"}, "model.slug is not what the key says"),
                                             ("model/core/shop.order.json", "model", {"workflow": "approval"}, "model.workflow is read by nothing"),
                                             ("model/core/shop.order.json", "seed", {"orders": {}}, "the starting rows stand in the module"),
                                             ("screen/core/shop.board.json", "pages", {}, "a screen is a page")):
            bad = copy.deepcopy(out)
            bad[path]["payload"][section] = value
            self.assertTrue(any(wanted in p for p in cv.check_containers(self.files_of(bad))), wanted)

    def test_the_check_wants_every_container_in_one_module(self):
        out = containers()
        self.assertEqual(cv.check_containers(self.files_of(out)), [])
        for module, contents, wanted in (("shop", {"models": ["shop.order"]}, "module shop: lists its own model shop.order"),
                                         ("misc", {"screens": ["shop.gone"]}, "lists the screen shop.gone, which is not there")):
            bad = copy.deepcopy(out)
            bad[f"module/core/{module}.json"]["payload"]["contents"] = contents
            self.assertTrue(any(wanted in p for p in cv.check_containers(self.files_of(bad))), wanted)
        twice = copy.deepcopy(out)
        for module in ("misc", "core"):
            twice[f"module/core/{module}.json"]["payload"]["contents"] = {"models": ["shop.order"]}
        self.assertTrue(any("model shop.order: in the contents of 2 modules" in p for p in cv.check_containers(self.files_of(twice))))
        gone = {path: doc for path, doc in out.items() if path != "module/core/shop.json"}
        self.assertTrue(any("model shop.order: of no module" in p for p in cv.check_containers(self.files_of(gone))))

    def test_the_check_finds_a_menu_the_sidebar_cannot_read(self):
        # the menu section is the source of its module's sidebar section now, so --check reads it as the engine does (no menu file)
        out = containers()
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
        # a place names a submenu a module has, a page a container holds and a key of its own
        out = containers()
        path = next(p for p in out if p.startswith("screen/") and len(out[p]["payload"].get("pages") or {}) == 1)
        place = {"in": "shop", "order": 5}
        out[path]["payload"]["menu"] = place
        self.assertEqual(cv.check_containers(self.files_of(out)), [])
        out[path]["payload"]["menu"] = {"links": [dict(place, colour="red"), {"in": "nowhere", "order": "x", "page": "gone"}, dict(place)]}
        found = "\n".join(cv.check_containers(self.files_of(out)))
        for text in ("links[0].colour is not", "no module has the submenu nowhere", "order is a whole number", "no container holds the page gone",
                "is already in"):
            self.assertIn(text, found)

    def test_the_check_finds_a_region_its_layout_does_not_draw_and_an_unknown_input_of_a_button(self):
        page = {"key": "shop", "payload": {"layout": "dashboard-page", "regions": {"main": [{}], "content": [{}], "actions": []}}}
        self.assertEqual(cv.region_problems("x", page), ["x: page shop fills ['content'], which the layout dashboard-page does not have"])
        rows = {"orders": {"buttons": ["open", {"key": "send", "url": "/a/send", "colour": "red"}]}}
        self.assertEqual(cv.button_problems("x", rows), ["x: button send has the unknown inputs ['colour']"])

    def test_the_check_applies_the_size_guard(self):
        out = containers()
        files = self.files_of(out)
        files["module/core/misc.json"] = files["module/core/misc.json"].replace('"slug": "misc"',
            '"slug": "misc", "pad": "' + "x" * int(cv.MAX_BYTES * cv.MAX_SHARE) + '"')
        self.assertTrue(any("over 70%" in p for p in cv.check_containers(files)))

    def test_a_container_over_70_percent_of_the_store_limit_is_a_problem(self):
        limit = int(cv.MAX_BYTES * cv.MAX_SHARE)
        self.assertEqual(cv.oversize({"a.json": b"x" * limit}), [])
        self.assertEqual(len(cv.oversize({"a.json": b"x" * (limit + 1)})), 1)

    def test_the_sections_of_a_model_give_the_example_and_the_members_come_back_as_the_same_sections(self):
        example = json.loads((cv.ROOT / "PEMS.Tests/TestData/model-sections.json").read_text(encoding="utf-8"))
        model = example["model"]
        gives = {f"{s} {k}": {**d, "at": at} for s, k, d, at in ms.expand(model["key"], model)}
        self.assertEqual(gives, example["gives"])
        for container in example["short"]:   # short members, a form that names the fields it fills, and the columns with the name of their field
            self.assertEqual({f"{s} {k}": {**d, "at": at} for s, k, d, at in ms.expand(container["key"], container)}, container["gives"])
            if "columns" in container:
                self.assertEqual(ms.whole_storage(container["payload"])["storage"]["adopt"]["columns"], container["columns"])
            if "fields" in container:   # the titles the names and the values give
                self.assertEqual(ms.whole(container["payload"], container["key"])["fields"], container["fields"])
            long = readable.lengthened({k: v for k, v in container.items() if k not in ("gives", "columns", "fields")})
            short = shorten.shorten(long, readable.users({"x": long}))
            self.assertTrue(shorten.same_documents(long, short), "shortened, it gives the same")
            self.assertLess(len(ms.norm(short["payload"])), len(ms.norm(long["payload"])))
            if "fields" in container:
                self.assertEqual({k: short["payload"][k] for k in ("fields", "views")}, {k: container["payload"][k] for k in ("fields", "views")},
                    "each label a default gives is out again")
        old = copy.deepcopy(model)
        old["payload"] = {k: v for k, v in old["payload"].items() if k not in ms.SECTIONS}
        for name, member in example["gives"].items():
            section, key = name.split(" ")
            old["payload"].setdefault(section, {})[key] = {k: v for k, v in member.items() if k != "at"}
        new, stays = readable.convert_model(old, readable.users({"model/core/shop.order.json": old}))
        self.assertEqual(sorted((k, a) for k, a in readable.given({"model/core/shop.order.json": new}).items() if k[0] != "container"),
                         sorted((k, a) for k, a in readable.given({"model/core/shop.order.json": old}).items() if k[0] != "container"), "the same definitions")
        self.assertEqual({s: sorted(new["payload"][s]) for s in ms.SECTIONS},
            {s: sorted(k for k, e in model["payload"][s].items() if isinstance(e, dict)) for s in ms.SECTIONS})
        self.assertEqual(new["payload"]["list"]["shop-order"]["columns"], model["payload"]["list"]["shop-order"]["columns"])

    def test_a_label_is_left_out_only_where_a_default_gives_the_same(self):
        self.assertEqual([ms.standard(n) for n in ("status", "statusText", "project-id", "title-fa", "Id", "caliber", None)],
                         [ms.STANDARD["status"], ms.STANDARD["status"], ms.STANDARD["project"], ms.STANDARD["titleFa"], None, None, None])
        for field in ({"slug": "status", "title": T("State", "وضعیت")}, {"slug": "caliber", "title": T("Size", "اندازه")}, {"slug": "status", "title": None}):
            self.assertEqual(short_labels.bare_field(field), field)
        self.assertEqual(short_labels.bare_field({"slug": "status", "title": ms.STANDARD["status"],
            "choices": [{"slug": "a", "value": "A", "title": T("A", "A")}, {"slug": "b", "title": T("b", "b")}]}),
                         {"slug": "status", "choices": [{"slug": "a", "value": "A"}, {"slug": "b", "title": T("b", "b")}]})
        kept = {"key": "status", "type": "badge"}   # a column without a header stays as it is: the grid heads it
        self.assertEqual(short_labels.short_column(ms.Model("shop.x", doc("screen", "shop.x", {})), kept, None), kept)

    def test_a_page_leaves_the_texts_of_its_container_out_and_gets_them_back(self):
        screen = doc("screen", "shop.lines", {"screen": {"module": "shop", "slug": "lines"}, "pages": {
            "same": {"title": T("Lines", "ردیف‌ها"), "description": T("All lines", "همه"), "layout": "x"}, "own": {"title": T("Mine", "من"), "layout": "x"},
            "described": {"title": T("Lines", "ردیف‌ها"), "layout": "x"}},
            "sources": {"rows": {"title": T("Lines", "ردیف‌ها"), "kind": "grid", "provider": "x"}}})
        screen |= {"title": T("Lines", "ردیف‌ها"), "description": T("All lines", "همه")}
        short = shorten.untitled(screen)
        self.assertEqual({k: sorted(e) for s in ("pages", "sources") for k, e in short["payload"][s].items()},
                         {"same": ["layout"], "own": ["layout", "title"], "described": ["layout", "title"], "rows": ["kind", "provider"]},
                         "a page described by its title keeps it")
        self.assertEqual(ms.norm(cv.unpack(short)), ms.norm(cv.unpack(screen)))

    def test_a_table_beside_other_parts_goes_into_the_model_of_its_rows_and_the_page_names_it(self):
        model = doc("model", "shop.line",
            {"model": {"module": "shop", "slug": "line"}, "fields": [{"slug": "name", "type": "text", "title": T("Name", "نام")}]})
        grid = {"version": 1, "title": T("Rows", "ردیف‌ها"), "payload": {"kind": "grid", "provider": "record", "parameters": {"recordType": "shop.line"}}}
        table = {"id": "lines", "component": "data-grid", "tab": "rows", "settings": {"pageSize": 5, "variant": "embedded", "density": "compact"},
                 "inputs": {"id": "order-lines", "url": "/d/shop-lines?f.order=eq:{{params.id|url}}", "columns": [{"key": "name", "width": 90}]}}
        page = {"version": 1, "title": T("Order", "سفارش"),
            "payload": {"layout": "detail-page", "regions": {"content": [{"id": "head", "component": "heading"}, table]}}}
        screen = doc("screen", "shop.order-details",
            {"screen": {"module": "shop", "slug": "order-details"}, "pages": {"shop-order-details": page}, "sources": {"shop-lines": grid}})
        docs = {"model/core/shop.line.json": model, "screen/core/shop.order-details.json": screen}
        before = readable.given(copy.deepcopy(docs))
        self.assertEqual(readable.bring_tables(docs, readable.record_names(docs), {"model/core/shop.line.json"}), {"screen/core/shop.order-details.json"})
        self.assertEqual(page["payload"]["regions"]["content"][1],
            {"id": "lines", "component": "def:shop-lines", "tab": "rows", "inputs": {"asked": "?f.order=eq:{{params.id|url}}"}})
        readable.bring_members(docs, readable.record_names(docs), {"model/core/shop.line.json"})
        docs["model/core/shop.line.json"], stays = readable.convert_model(model, readable.users(docs))
        entry = docs["model/core/shop.line.json"]["payload"]["list"]["shop-lines"]
        self.assertEqual((entry["table"], entry["settings"], entry["args"]), ("data-grid", {"pageSize": 5}, {"id": "order-lines"}))
        self.assertIn("rows", entry)
        self.assertEqual(readable.given(docs)[("page", "shop-order-details")], before[("page", "shop-order-details")], "the users see the same table")

    def test_a_screen_that_shows_one_model_moves_into_it_with_its_menu_place(self):
        model = doc("model", "shop.line",
            {"model": {"module": "shop", "slug": "line"}, "fields": [{"slug": "name", "type": "text", "title": T("Name", "نام")}],
            "menu": {"in": "shop", "order": 1}})
        page = {"version": 1, "title": T("Lines", "ردیف‌ها"), "payload": {"layout": "list-page", "args": {"url": "/d/shop-lines-grid"}}}
        grid = {"version": 1, "title": T("Rows", "ردیف‌ها"), "payload": {"kind": "grid", "provider": "record", "parameters": {"recordType": "shop.line"}}}
        screen = doc("screen", "shop.lines",
            {"screen": {"module": "shop", "slug": "lines"}, "menu": {"in": "shop", "order": 2},
                                              "pages": {"shop-lines": page}, "sources": {"shop-lines-grid": grid}})
        docs = {"model/core/shop.line.json": model, "screen/core/shop.lines.json": screen}
        self.assertEqual(readable.model_of(screen, readable.record_names(docs), readable.sources_of(docs)), "model/core/shop.line.json")
        readable.move_screen(screen, model)
        self.assertEqual(model["payload"]["menu"],
            {"links": [{"in": "shop", "order": 1, "model": "shop.line"}, {"in": "shop", "order": 2, "page": "shop-lines"}]})
        self.assertEqual(model["payload"]["pages"], {"shop-lines": page})

    def test_a_page_with_a_filter_beside_its_list_goes_to_the_model_of_the_list(self):
        def grid(record):
            return {"version": 1, "title": T("Rows", "ردیف‌ها"), "payload": {"kind": "grid", "provider": "record", "parameters": {"recordType": record}}}
        def lines(url):
            return {"id": "lines", "component": "data-grid", "inputs": {"id": "lines", "url": url, "columns": [{"key": "name", "header": T("Name", "نام")}]}}
        def screen(*parts):
            page = {"version": 1, "title": T("Lines", "ردیف‌ها"), "payload": {"layout": "detail-page", "regions": {"content": [*parts]}}}
            return doc("screen", "shop.lines",
                {"screen": {"module": "shop", "slug": "lines"}, "pages": {"shop-lines": page},
                                                "sources": {"lines-grid": grid("shop.line"), "units": grid("shop.unit")}})
        filters = {"id": "filters", "component": "page-filters", "bindings": {"filterOptions": [{"field": "unit", "source": "/d/units"}]}}
        models = {f"model/core/shop.{s}.json": doc("model", f"shop.{s}",
            {"model": {"module": "shop", "slug": s}, "fields": [{"slug": "name", "type": "text", "title": T("Name", "نام")}]}) for s in ("line", "unit")}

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
        hidden["payload"]["list"]["shop-lines"] = {k: v for k, v in entry.items()
            if k not in ("columns", "args")} | {"parts": listed["payload"]["pages"]["shop-lines"]["payload"]["regions"]}
        readable.open_lists(hidden)
        self.assertEqual(readable.convert_model(hidden, readable.users({"model/core/shop.line.json": hidden}))[0]["payload"]["list"], new["payload"]["list"],
            "a list hidden in a part gets its columns")

    def test_a_form_goes_to_the_one_model_it_saves_and_leaves_the_text_beside_it(self):
        def saves(*records):
            return {"version": 1, "title": T("Save", "ذخیره"), "payload": {"kind": "handler", "handler": "action.steps",
                    "parameters": {"steps": [{"handler": "record.create", "parameters": {"recordType": r, "map": {"name": "name"}}} for r in records]}}}
        form = {"version": 1, "title": T("Line", "ردیف"), "payload": {"id": "f", "fields": [{"name": "name"}]}}
        forms = {k: {**form, "payload": {**form["payload"], "actionKey": k}} for k in ("line-new", "both-new")}
        module = doc("module", "shop",
            {"module": {"key": "shop"}, "forms": forms, "actions": {"line-new": saves("shop.line"), "both-new": saves("shop.line", "shop.unit")}})
        text = cv.dump(module)
        docs = {"module/core/shop.json": module,
            **{f"model/core/shop.{s}.json": doc("model", f"shop.{s}", {"model": {"module": "shop", "slug": s}, "fields": []}) for s in ("line", "unit")}}
        left = readable.bring_members(docs, readable.record_names(docs), {"model/core/shop.line.json"})
        self.assertEqual(left, {"module/core/shop.json": {("forms", "line-new"), ("actions", "line-new")}})
        self.assertEqual(list(docs["model/core/shop.line.json"]["payload"]["forms"]), ["line-new"])
        rest = readable.without_members(text, left["module/core/shop.json"])
        self.assertEqual(json.loads(rest), module)
        self.assertTrue(set(rest.splitlines()) <= {*text.splitlines(), *(line.rstrip(",") for line in text.splitlines())}, "no other line of the file changed")

    def test_the_users_of_a_member_are_found_by_every_form_of_address(self):
        action = {"version": 1, "title": T("A", "الف"), "payload": {"kind": "handler", "handler": "record.toggle"}}
        model = doc("model", "shop.line",
            {"actions": {k: action for k in ("goods-row-take", "tools-row-take", "other-row-take")}, "sources": {"line-label": action}})
        review = {"version": 1, "title": T("Review", "بازبینی"), "payload": {"url": "/a/{{params.import|url}}-row-take", "image": "/x/line-label?id={id}"}}
        start = {"version": 1, "title": T("Start", "شروع"), "payload": {"goods": "/p/review?id={id}&import=goods", "tools": "/p/review?import=tools"}}
        used = readable.users({"model/core/shop.line.json": model,
            "screen/core/shop.review.json": doc("screen", "shop.review", {"pages": {"review": review, "start": start}})})
        by = {("pages", "review")}
        self.assertEqual({k: v for k, v in used.items() if k[0] != "pages"},
            {("actions", "goods-row-take"): by, ("actions", "tools-row-take"): by, ("sources", "line-label"): by})


if __name__ == "__main__":
    unittest.main(verbosity=1)
