"""The short forms with a step, the parts that follow the filters and the record line (the same cases as PEMS.Tests/Definitions/ShortFormsTests.cs)."""
import unittest

import derived_words as dw
import filtered_parts as fp
import form_steps as fs
import model_sections as ms

OWN = "shop.order"
ORDER = ms.Model(OWN, {"payload": {"model": {"module": "shop", "slug": "order"}, "fields": [{"slug": "due-date", "type": "date"}],
    "detail": {"order-details": {"title": {"en": "Order"}}}}})


def move(**values) -> dict:
    return {"as": "move", "handler": "workflow.transition", "parameters": {"model": OWN}, "values": values}


class ShortForms(unittest.TestCase):
    def test_a_form_that_names_a_step_saves_with_it_and_back(self):
        for form, step in [
            ({"step": "reject", "fields": ["id", {"name": "comment", "required": True}]},
            move(id="field:id", transition="literal:reject", comment="field:comment")),
            ({"step": {"take": ["check", "final"], "id": "orderId", "comment": "reason"}, "fields": ["orderId", "reason"]},
             move(id="field:orderId", transition="literal:check,final", comment="field:reason")),
            ({"step": "close", "fields": ["id"]}, move(id="field:id", transition="literal:close")),
            ({"step": {"take": "field:decision", "values": {"reason": "field:note", "note": None}},
                "fields": ["id", "decision", "note", {"field": "due-date"}]},
             move(id="field:id", transition="field:decision", decision="field:decision", reason="field:note", dueDate="field:dueDate")),
        ]:
            with self.subTest(form=form):
                whole = fs.whole_form(form, ORDER)
                self.assertEqual({"columns": 1, "fields": form["fields"],
                    "save": {"redirect": f"/p/order-details?id={{{fs.record_of(form)}}}", "steps": [step]}}, whole)
                self.assertEqual(form, fs.short_form(whole, ORDER))

    def test_a_file_field_of_a_record_is_a_link_to_its_file(self):
        model = ms.Model(OWN, {"payload": {"model": {"module": "shop", "slug": "order"}, "fields": [{"slug": "signed-copy", "type": "file", "title": {"en": "Copy"}}]}})
        link = {"type": "file", "hrefTemplate": "/a/shop.order.file?id={{id}}&field=signed-copy", "label": {"en": "Copy"}}
        for name in ("signed-copy", "signedCopy"):
            self.assertEqual({"key": name, **link}, model.detail_field(name, {}))
        self.assertNotIn("hrefTemplate", ORDER.detail_field("due-date", {}))

    def test_the_steps_of_the_save_run_first(self):
        first = {"as": "a", "handler": "record.update"}
        form = {"step": "close", "redirect": "/p/orders", "save": {"steps": [first]}, "fields": ["id"]}
        whole = fs.whole_form(form, ORDER)
        self.assertEqual({"redirect": "/p/orders", "steps": [first, move(id="field:id", transition="literal:close")]}, whole["save"])
        self.assertEqual(form, fs.short_form(whole, ORDER))

    def test_what_every_form_of_a_step_says_stands_unless_the_form_says_otherwise(self):
        title, step = {"title": {"en": "Close"}}, {"step": {"take": "close", "permission": "Order.Close"}, "fields": ["id"]}
        for said, columns, button, save in (({}, 1, {"en": "Close"}, {"permission": "Order.Close", "redirect": "/p/order-details?id={id}"}),
                ({"columns": 2, "submitLabel": {"en": "Go"}, "redirect": "/p/orders"}, 2, {"en": "Go"}, {"permission": "Order.Close", "redirect": "/p/orders"}),
                ({"redirectBack": True, "submitLabel": None}, 1, None, {"permission": "Order.Close", "redirectBack": True})):
            whole = fs.whole_form({**title, **step, **said}, ORDER)
            self.assertEqual((columns, button, save), (whole["columns"], whole.get("submitLabel"), {k: v for k, v in whole["save"].items() if k != "steps"}))

    def test_a_form_that_only_takes_a_step_says_no_save_no_button_and_no_record(self):
        form = {"title": {"en": "Close"}, "step": {"take": "close", "id": "orderId"}, "success": {"en": "Closed."}, "redirect": "/p/orders"}
        whole = fs.whole_form(form, ORDER)
        self.assertEqual({"columns": 1, "title": {"en": "Close"}, "submitLabel": {"en": "Close"},
            "save": {"success": {"en": "Closed."}, "redirect": "/p/orders",
            "steps": [move(id="field:orderId", transition="literal:close")]}}, whole)
        self.assertEqual(form, fs.short_form(whole, ORDER))
        with self.assertRaises(ValueError):
            fs.whole_form({"title": {"en": "Close"}, "redirect": "/p/orders"}, ORDER)
        for lines in (None, [{"name": "note", "label": {"en": "Note"}}]):
            entry = form if lines is None else {**form, "fields": lines}
            made = ms.form(ms.Model(OWN, {"payload": {"fields": []}}), "order-close", entry)[0][2]["payload"]["fields"]
            self.assertEqual(["orderId", *(f["name"] for f in lines or [])], [f["name"] for f in made])
            self.assertTrue(made[0]["hidden"] and made[0]["required"])

    def test_an_action_that_names_a_step_takes_it_after_its_steps_and_back(self):
        first = {"as": "a", "handler": "record.update"}
        for action, steps in [
            ({"title": "Issue", "step": "issue"}, [move(id="field:id", transition="literal:issue")]),
            ({"title": "Check", "steps": [first], "step": {"take": ["check", "final"], "comment": "reason"}},
             [first, move(id="field:id", transition="literal:check,final", comment="field:reason")]),
        ]:
            with self.subTest(action=action):
                whole = fs.whole_action(action, OWN)
                self.assertEqual({"title": action["title"], "steps": steps}, whole)
                self.assertEqual(action, fs.short_action(whole, OWN))
        with self.assertRaises(ValueError):
            fs.whole_action({"handler": "record.update", "step": "issue"}, OWN)

    def test_a_step_of_another_shape_stays(self):
        for step in (move(id="field:id", transition="step:chosen.transition"), move(recordId="field:id", actionType="literal:Approve"),
                {"as": "a", "handler": "record.update"}):
            form = {"fields": ["id"], "save": {"steps": [step]}}
            self.assertIs(form, fs.short_form(form, ORDER))

    def test_the_line_id_is_the_record_the_form_works_on(self):
        lines = ms.Model(OWN, {"payload": {"fields": []}})
        self.assertTrue(lines.form_line("id")["hidden"])
        self.assertNotIn("hidden", lines.form_line({"name": "id"}))

    def test_a_form_carries_the_records_it_names_and_the_one_of_its_step(self):
        for form, carried in (({"record": "id"}, ["id"]), ({"record": ["id", "lineId"]}, ["id", "lineId"]),
                ({"record": "lineId", "step": "close"}, ["lineId", "id"]), ({"record": "id", "step": "close"}, ["id"]), ({}, [])):
            with self.subTest(form=form):
                self.assertEqual([(name, None) for name in carried], fs.carried(form, ORDER))
        self.assertEqual([("dueDate", "due-date")], fs.carried({"record": "due-date"}, ORDER))
        self.assertEqual({"id": "field:id", "transition": "literal:close", "lineId": "field:lineId"},
            fs.whole_form({"record": "lineId", "step": "close"}, ORDER)["save"]["steps"][0]["values"])
        shown = ms.form(ORDER, "x", {"title": {"en": "X"}, "record": "id", "save": {"handler": "record.update"}, "fields": ["due-date"]})[0][2]["payload"]
        self.assertEqual([("id", True), ("due-date", None)], [(f["name"], f.get("hidden")) for f in shown["fields"]])
        self.assertNotIn("record", shown)

    def test_a_line_with_choices_of_its_own_leaves_out_the_list_of_its_field(self):
        lines = ms.Model(OWN, {"payload": {"fields": [{"slug": "item", "type": "lookup", "target": "shop.item"}]}})
        for said, listed in (({"searchSource": "items"}, False), ({"options": [{"value": "a"}]}, False),
                             ({"searchSource": "items", "kind": "multiSelect"}, True), ({"required": True}, True), ({"kind": "number"}, False),
                             ({"kind": "file"}, False)):
            for name in ("name", "field"):
                self.assertEqual(listed, "optionsFrom" in lines.form_line({name: "item", **said}))

    def test_a_part_follows_the_filters_of_its_page_and_back(self):
        find = {"id": "find", "filters": [{"name": "state"}, {"name": "site"}]}
        for part, expected in [
            ({"table": "/d/orders", "filtered": True}, {"table": "/d/orders?f.state={{params.state|url}}&f.site={{params.site|url}}"}),
            ({"tiles": [], "source": "/d/count", "filtered": ["site"]}, {"tiles": [], "source": "/d/count?f.site={{params.site|url}}"}),
            ({"table": "/d/orders?f.site=1", "filtered": ["state"]}, {"table": "/d/orders?f.site=1&f.state={{params.state|url}}"}),
            ({"href": "/a/orders-export", "filtered": ["site"]}, {"href": "/a/orders-export?f.site={{params.site|url}}"}),
            ({"href": "/x/orders-book?sheet=a", "filtered": ["site"]}, {"href": "/x/orders-book?sheet=a&site={{params.site|url}}"}),
        ]:
            with self.subTest(part=part):
                self.assertEqual({"content": [find, expected]}, fp.whole_regions({"content": [find, part]}))
                self.assertEqual({"payload": {"parts": {"content": [find, part]}}}, fp.short({"payload": {"parts": {"content": [find, expected]}}}))

    def test_a_list_page_and_what_a_table_is_asked_follow_the_filters_too(self):
        find, asks = {"id": "find", "filters": [{"name": "state"}, {"name": "site"}]}, "f.state={{params.state|url}}&f.site={{params.site|url}}"
        entry = {"args": {"url": "/d/orders", "exportUrl": "/a/orders-export?f.kind=a", "filtered": True}, "parts": {"filters": [find]}}
        whole = {**entry, "args": {"url": "/d/orders?" + asks, "exportUrl": "/a/orders-export?f.kind=a&" + asks}}
        self.assertEqual(whole, fp.whole_lists(entry))
        self.assertEqual({"payload": entry}, fp.short({"payload": whole}))
        self.assertEqual({"inputs": {"asked": "?" + asks}}, fp.follow({"inputs": {"asked": "?"}, "filtered": True}, ["state", "site"]))

    def test_one_word_says_what_a_model_derives_and_back(self):
        for word, off in [("none", dw.VERBS), ("read", dw.VERBS[1:]), (["read", "create", "edit"], ["delete", "export", "toggle", "transition"])]:
            with self.subTest(word=word):
                short, whole = ({"payload": {"access": {name: value}}} for name, value in (("derived", word), ("derivedOff", off)))
                self.assertEqual(whole, dw.whole(short))
                self.assertEqual(short, dw.short(whole))


if __name__ == "__main__":
    unittest.main()
