"""python -m unittest discover -s tools/definitions"""
import re
import unittest

import faults
from expression_tree import names_in, parsed, results, value
from shipped import Shipped, address

STATUS = {"slug": "status", "type": "text", "title": {"en": "Status"},
    "choices": [{"slug": "open", "value": "Open", "title": {"en": "Open"}}, {"slug": "closed", "value": "Closed", "title": {"en": "Closed"}}]}
FIELDS = [STATUS, {"slug": "name", "type": "text", "maxLength": 20, "title": {"en": "Name"}}, {"slug": "is-late", "type": "bool", "title": {"en": "Late"}},
    {"slug": "due-date", "type": "date", "title": {"en": "Due"}}, {"slug": "owner", "type": "lookup", "target": "shop.person", "title": {"en": "Owner"}}]


def held(payload: dict) -> dict:
    return {"title": {"en": "x"}, "payload": payload}


def steps(*of: dict) -> dict:
    return {"kind": "handler", "handler": "action.steps", "parameters": {"steps": list(of)}}


def shop(fields=(), columns=(), rows=None, form=None, action=None, button=None, **payload) -> Shipped:
    """A module with one model: a list of its rows with one button, the form the button opens and the action the form posts to."""
    button = {"key": "do", "url": "/f/order-do?id={id}", **(button or {})}
    table = {"url": "/d/orders", "columns": [*columns, {"key": "_actions", "actions": [button]}]}
    source = {"provider": "record", "kind": "grid", "parameters": {"model": "shop.order", "fields": ["id", "status", "name", "due-date"], **(rows or {})}}
    step = {"handler": "record.update", "values": {"id": "field:id"}, "parameters": {"model": "shop.order", "map": {"name": "name"}}}
    model = {"model": {"module": "shop", "slug": "order"}, "menu": {"in": "shop", "page": "orders"}, "fields": [*FIELDS, *fields],
        "pages": {"orders": held({"regions": {"content": [{"id": "t", "inputs": table}]}})},
        "forms": {"order-do": held({"actionKey": "order-do", "load": {"source": "orders"}, "fields": [
            {"name": "id", "hidden": True, "required": True}, {"name": "name", "kind": "text", "maxLength": 20}], **(form or {})})},
        "sources": {"orders": held(source)}, "actions": {"order-do": held(action or steps(step))}, **payload}
    return Shipped({"model/core/shop.order.json": {"kind": "model", "key": "shop.order", "title": {"en": "Order"}, "payload": model}})


def found(number: int, shipped: Shipped) -> str:
    return "\n".join(f"{at}: {what}" for at, what in faults.hits(shipped, [number])[number])


class ExpressionTests(unittest.TestCase):
    def test_an_expression_is_read_and_worked_out_with_what_is_known(self):
        self.assertLessEqual({("row", "on-hand"), ("values", "in")}, names_in("row['on-hand'] > 0 && !isEmpty(values.in)"))
        self.assertEqual({"Late", "Open"}, results(parsed("if(row.due < today(), 'Late', row.x == 'y' ? 'Open' : null)")))
        self.assertTrue(value(parsed("row.status == 'Open' or row.other"), {("row", "status"): "Open"}))

    def test_an_address_says_what_it_hands_over(self):
        self.assertEqual(("forms", "order-do", {"id": "{id}", "kind": "a"}), address("/f/order-do?id={id}&f.kind=a"))
        self.assertEqual(("forms", "order-do", {"/id": "{id}"}), address("/f/order-do/{id}"))


class ClassTests(unittest.TestCase):
    def test_a_whole_module_has_no_fault(self):
        for number in faults.CLASSES:
            self.assertEqual("", found(number, shop()), faults.CLASSES[number][0])

    def test_1_a_button_is_hidden_where_its_action_refuses(self):
        refuses = steps({"handler": "record.update", "values": {"id": "field:id"}, "parameters": {"model": "shop.order", "map": {"name": "name"},
            "deny": [{"when": "row.status != 'Open'", "message": {"en": "Closed."}}]}})
        self.assertIn("in status closed", found(1, shop(action=refuses)))
        self.assertEqual("", found(1, shop(action=refuses, button={"showWhen": "row.status == 'Open'"})))
        self.assertEqual("", found(1, shop(action=refuses, rows={"where": {"status": "Open"}})))

    def test_2_a_form_shows_what_is_stored(self):
        self.assertIn("writes name of a stored record", found(2, shop(form={"load": None})))
        self.assertEqual("", found(2, shop(form={"load": None}, button={"url": "/f/order-do/{id}"})))

    def test_3_a_record_is_told_by_its_name(self):
        self.assertIn("shows the number of a record (shop.person)", found(3, shop(columns=[{"key": "owner"}])))
        self.assertIn("asks the number", found(3, shop(form={"fields": [{"name": "ownerId", "kind": "text"}]})))
        self.assertEqual("", found(3, shop(form={"fields": [{"name": "ownerId", "kind": "select", "optionsFrom": "people"}]})))

    def test_4_a_worked_out_word_has_texts(self):
        rows = {"computed": [{"name": "state", "expression": "if(row.status == 'Open', 'Waiting', null)"}]}
        self.assertIn("'Waiting'", found(4, shop(columns=[{"key": "state"}], rows=rows)))
        self.assertEqual("", found(4, shop(columns=[{"key": "state", "labels": {"Waiting": {"en": "Waiting"}}}], rows=rows)))

    def test_5_a_link_and_its_target_agree(self):
        told = found(5, shop(form={"load": None}, button={"url": "/f/order-do?order={id}"}))
        self.assertIn("hands over 'order'", told)
        self.assertIn("does not hand over 'id'", told)
        opens = {"id": "t", "inputs": {"url": "/d/orders", "columns": [{"key": "_actions", "actions": [{"key": "do", "url": "/p/details?id={id}"}]}]}}
        pages = {"orders": held({"regions": {"content": [opens]}}), "details": held({"template": "one-record"})}
        shape = held({"regions": {"content": [{"id": "r", "bindings": {"record": {"source": "${url}", "id": "{{params.id}}"}}}]}})
        self.assertIn("page details does not read", found(5, shop(pages=pages)))
        self.assertNotIn("page details does not read", found(5, shop(pages=pages, components={"one-record": shape})))

    def test_6_an_action_reads_what_is_sent(self):
        reads = steps({"handler": "record.update", "values": {"id": "field:id", "name": "field:title"}, "parameters": {"model": "shop.order"}})
        self.assertIn("reads field:title", found(6, shop(action=reads)))

    def test_7_a_value_has_the_box_of_its_kind(self):
        late = steps({"handler": "record.update", "values": {"id": "field:id"}, "parameters": {"model": "shop.order", "map": {"late": "is-late"}}})
        self.assertIn("where a switch belongs", found(7, shop(action=late, form={"fields": [{"name": "late", "kind": "text"}]})))
        self.assertIn("asks to type a code", found(7, shop(form={"fields": [{"name": "name", "kind": "text", "placeholder": {"en": "true or false"}}]})))

    def test_8_a_word_is_a_choice_of_its_field(self):
        self.assertIn("status is never 'Opened'", found(8, shop(rows={"where": {"status": {"in": ["Opened", "Closed"]}}})))
        self.assertIn("is never 'Done'", found(8, shop(button={"showWhen": "row.status == 'Done'"})))

    def test_9_the_rows_have_the_name(self):
        self.assertIn("reads 'lines', no name of /d/orders", found(9, shop(button={"showWhen": "row.lines > 0"})))
        rows = {"provider": "record-aggregate", "measures": [{"name": "sumDays", "fn": "sum", "field": "sum-days"}], "groupBy": "status"}
        own = {"shop.order.detail": {"parts": {"content": [{"table": "/d/orders", "columns": [{"key": "sum-days"}, {"key": "sumDays"}]}]}}}
        source = {"orders": held({"provider": "record-aggregate", "parameters": rows})}
        self.assertEqual(1, found(9, shop(detail=own, sources=source, pages={})).count("no name of /d/orders"))

    def test_10_what_is_due_today_is_not_late(self):
        def late(text):
            return found(10, shop(rows={"computed": [{"name": "late", "expression": text}]}))
        self.assertIn("compared with now()", late("row['due-date'] < now()"))
        self.assertIn("diffDays", late("diffDays(today(), row['due-date']) <= 0") + late("diffDays(row['due-date'], today()) <= 0"))
        self.assertEqual("", late("row['due-date'] < today()") + late("row['due-date'] <= now()"))
        self.assertIn("compared with $now", found(10, shop(rows={"where": {"due-date": {"lt": "$now"}}})))

    def test_11_a_text_says_no_number_of_the_settings(self):
        rows = {"computed": [{"name": "s", "expression": "settings['shop.settings']['reminder-days']"}]}
        shipped = shop(rows=rows, button={"label": {"en": "Reminder (30 days)"}})
        limit = {"slug": "reminder-days", "type": "number", "default": 30, "title": {"en": "x"}}
        settings = {"model": {"module": "shop", "slug": "settings"}, "fields": [limit]}
        docs = {**shipped.docs, "model/core/shop.settings.json": {"kind": "model", "key": "shop.settings", "title": {"en": "x"}, "payload": settings}}
        self.assertIn("says 30, the setting reminder-days", found(11, Shipped(docs)))

    def test_12_something_leads_to_a_page(self):
        self.assertIn("pages/orders", found(12, shop(menu={})))

    def test_13_a_field_takes_what_the_model_holds(self):
        self.assertIn("takes 90 letters, shop.order.name holds 20", found(13, shop(form={"fields": [{"name": "name", "kind": "text", "maxLength": 90}]})))
        upload = steps({"handler": "file.upload", "parameters": {"field": "file", "maxFileMb": 50}})
        self.assertIn("25 MB", found(13, shop(action=upload, form={"fields": [{"name": "file", "kind": "file", "upload": {"maxMb": 25}}]})))

    def test_14_the_rows_of_the_customer_have_a_list_and_a_form(self):
        seed = {"seed": {"first": held({"list": "first", "model": "shop.rate", "rows": []})}}
        docs = {**shop().docs, "module/core/shop.json": {"kind": "module", "key": "shop", "title": {"en": "Shop"}, "payload": seed}}
        self.assertIn("shop.rate has no list and form", found(14, Shipped(docs)))

    def test_15_a_select_of_the_filters_has_choices(self):
        field, bound = {"name": "status", "kind": "select"}, {"filterOptions": [{"field": "status", "source": "/d/x"}]}
        page = lambda **more: {"pages": {"orders": held({"regions": {"content": [{"id": "f", "component": "page-filters", "inputs": {"fields": [field]}, **more}]}})}}
        self.assertIn("without choices", found(15, shop(**page())))
        self.assertEqual("", found(15, shop(**page(bindings=bound))))

    def test_16_a_unit_stands_in_both_languages(self):
        column = lambda fa: {"key": "name", "header": {"en": "Downtime (h)", "fa": fa}}
        self.assertIn("unit in English only", found(16, shop(columns=[column("توقف")])))
        self.assertEqual("", found(16, shop(columns=[column("توقف (ساعت)")])))

    def test_17_one_of_few_words_is_chosen(self):
        step = lambda **more: steps({"handler": "record.update", "values": {"id": "field:id"}, "parameters": {"model": "shop.order", **more}})
        asks = lambda **field: {"form": {"fields": [{"name": "id", "hidden": True}, {"name": "to", "kind": "text", **field}]}}
        self.assertIn("asks one of", found(17, shop(action=step(map={"to": "status"}), **asks())))
        self.assertEqual("", found(17, shop(action=step(map={"to": "status"}), **asks(kind="select", options=[]))))
        compares = step(map={"to": "name"}, deny=[{"when": "values.to in ['Yes', 'No']"}])
        self.assertIn("the action compares", found(17, shop(action=compares, **asks())))

    def test_18_a_search_looks_in_a_text(self):
        self.assertIn("searches only due-date, owner", found(18, shop(rows={"search": ["due-date", "owner"]})))
        self.assertEqual("", found(18, shop(rows={"search": ["due-date", "owner.name"]})))

    def test_19_nobody_types_a_user_or_the_numbers_of_records(self):
        asks = lambda **field: {"fields": [{"name": "id", "hidden": True}, {"name": "name", "kind": "text", "maxLength": 20, **field}]}
        self.assertIn("asks 'ids' to be typed", found(19, shop(form=asks(label={"en": "Row ids"}))))
        self.assertEqual("", found(19, shop(form=asks(label={"en": "Rows"}))))
        user = steps({"handler": "record.update", "values": {"id": "field:id"}, "parameters": {"model": "shop.order", "map": {"name": "buyer"}}})
        self.assertIn("a user", found(19, shop([{"slug": "buyer", "type": "user", "title": {"en": "Buyer"}}], action=user)))

    def test_20_a_form_may_not_empty_what_it_does_not_show(self):
        self.assertIn("order-do name", found(20, shop(form={"load": None})))
        self.assertEqual("", found(20, shop()))
        self.assertEqual("", found(20, shop(form={"load": None}, button={"showWhen": "isEmpty(row.name)"})))

    def test_21_a_list_is_told_whose_it_is(self):
        asks = lambda **more: {"fields": [{"name": "id", "hidden": True}, {"name": "name", "kind": "select", "optionsFrom": "orders", **more}]}
        rows = {"where": {"owner": "param:owner", "name": "param:name?"}}
        self.assertIn("asks 'owner'", found(21, shop(rows=rows, form=asks())))
        self.assertEqual("", found(21, shop(rows=rows, form=asks(optionsArgs={"owner": "id"}))))

    def test_22_to_24_ranges_amounts_and_parents_are_guarded(self):
        fields = [{"slug": "start-on", "type": "date"}, {"slug": "end-on", "type": "date"}, {"slug": "unit-price", "type": "decimal"},
            {"slug": "above", "type": "lookup", "target": "shop.order"}]
        names = ("id", "startOn", "endOn", "unitPrice", "above")
        form = {"fields": [{"name": n, "hidden": n == "id"} for n in names]}
        save = steps({"handler": "record.update", "values": {"id": "field:id"}, "parameters": {"model": "shop.order", "map": list(names[1:])}})
        self.assertIn("fields/end-on: may lie before 'start-on'", found(22, shop(fields, form=form, action=save)))
        rules = {"validation": [{"when": "values['end-on'] < values['start-on'] or values['unit-price'] < 0", "field": "end-on"}]}
        self.assertEqual("", found(22, shop(fields, form=form, action=save, rules=rules)))
        self.assertIn("fields/unit-price", found(23, shop(fields, form=form, action=save)))
        self.assertEqual("", found(23, shop(fields, form=form, action=save, rules=rules)))
        self.assertEqual("", found(23, shop([*fields[:2], {**fields[2], "min": 0}, fields[3]], form=form, action=save)))
        self.assertIn("fields/above", found(24, shop(fields, form=form, action=save)))
        self.assertEqual("", found(24, shop([*fields[:3], {**fields[3], "tree": True}], form=form, action=save)))

    def test_25_and_26_what_is_filled_in_is_shown_and_what_is_shown_is_filled_in(self):
        fields = [{"slug": "odd-remark", "type": "text"}]
        form = {"load": None, "fields": [{"name": "id", "hidden": True}, {"name": "oddRemark", "kind": "text"}]}
        save = steps({"handler": "record.update", "values": {"id": "field:id"}, "parameters": {"model": "shop.order", "map": ["oddRemark"]}})
        self.assertIn("forms/order-do odd-remark", found(25, shop(fields, form=form, action=save)))
        shown = {"fields": ["id", "status", "name", "odd-remark"]}
        self.assertEqual("", found(25, shop(fields, form=form, action=save, rows=shown)))
        column = [{"key": "odd-remark"}]
        self.assertIn("nothing fills 'odd-remark'", found(26, shop(fields, column, rows=shown)))
        self.assertEqual("", found(26, shop(fields, column, rows=shown, form=form, action=save)))
        self.assertEqual("", found(26, shop([{**fields[0], "numbering": "{yyyy}"}], column, rows=shown)))

    def test_27_to_29_a_text_is_for_every_reader(self):
        says = lambda text, **more: steps({"as": "v", "handler": "values.compute", "parameters": {"values": {"why": text}, **more}})
        self.assertIn("'Closed by hand'", found(27, shop(action=says("'Closed by hand ' + values.name"))))
        self.assertEqual("", found(27, shop(action=says("values.why == 'Closed by hand' ? 'Closed' : ''"))))
        self.assertIn("#", found(28, shop(action=says("'Order #' + text(values.id)"))))
        refuse = lambda text: steps({"handler": "values.compute", "parameters": {"refuse": [{"when": "true", "message": {"en": text}}]}})
        self.assertIn("/status", found(29, shop(action=refuse("It is {status} now."))))
        self.assertEqual("", found(29, shop(action=refuse("It is {name} now."))))

    def test_30_a_text_names_only_what_is_there(self):
        said = lambda name: shop(columns=[{"key": "name", "header": {"en": "x", "fa": f"دکمه‌ی «{name}»"}}, {"key": "status", "header": {"en": "x", "fa": "بستن سفارش"}}])
        self.assertIn("names «ثبت سفارش»", found(30, said("ثبت سفارش")))
        self.assertEqual("", found(30, said("بستن سفارش")))

    def test_31_what_is_added_can_be_corrected(self):
        add = steps({"handler": "record.create", "parameters": {"model": "shop.order", "map": {"name": "name"}}})
        self.assertIn("models/shop.order", found(31, shop(action=add)))
        self.assertEqual("", found(31, shop(action=add, form={"modes": {"create": {}, "edit": {}}})))
        self.assertEqual("", found(31, shop()))

    def test_32_one_place_says_the_access_of_a_model(self):
        def both(**own):
            s = shop(**own)
            return Shipped({**s.docs, "module/core/shop.json": {"kind": "module", "key": "shop", "title": {"en": "Shop"}, "payload": {"access": {"open": {"models": ["shop.order"], "everyone": ["read"]}}}}})
        self.assertIn("hides the access open", found(32, both(access={"gates": {}})))
        self.assertEqual("", found(32, both()))


    def test_33_a_button_of_a_row_says_which_row(self):
        self.assertIn("as {{id}}", found(33, shop(button={"url": "/f/order-do?id={{id}}"})))
        self.assertEqual("", found(33, shop(button={"url": "/f/order-do?id={id}&page={{params.id}}"})))


class AcceptedTests(unittest.TestCase):
    def test_a_reason_counts_for_its_own_place_and_class_only(self):
        self.assertIsNotNone(faults.reason(2, "a.json forms/letter-complete-referral"))
        self.assertIsNone(faults.reason(2, "a.json forms/letter-complete-referral-again"))
        self.assertIsNone(faults.reason(3, "a.json forms/letter-complete-referral"))

    def test_every_accepted_hit_is_still_there_and_every_hit_has_an_address(self):
        found_ = faults.hits(Shipped())
        self.assertEqual([], faults.unused(found_))
        for at, what in (h for of in found_.values() for h in of):
            self.assertRegex(at, re.compile(r"^[\w.-]+\.json \S"))
            self.assertTrue(what)


if __name__ == "__main__":
    unittest.main()
