"""The lookups that name a model where they named a table (the same cases as PEMS.Tests/Definitions/OldTargetsTests.cs)."""
import json
import unittest
from unittest import mock

import model_targets as mt

FIELDS = [{"slug": "worker", "type": "lookup", "target": "entity:Employee"}, {"slug": "account", "type": "lookup", "target": "entity:ApplicationUser"},
          {"slug": "seller", "type": "lookup", "target": "entity:Vendor"}, {"slug": "place", "type": "lookup", "target": "desk.place"}]


def doc(payload: dict, kind="model", key="desk.job") -> dict:
    return {"kind": kind, "key": key, "payload": payload}


def read(payload: dict) -> dict:
    """The payload of today, as a model with FIELDS beside a model that has a field `vendor`."""
    own = doc({"fields": FIELDS, **payload})
    beside = doc({"fields": [{"slug": "vendor", "type": "lookup", "target": "entity:Vendor"}, {"slug": "job", "type": "lookup", "target": "desk.job"}]},
        key="desk.bill")
    return mt.whole(own, mt.Targets({"a": own, "b": beside}))["payload"]


class ModelTargets(unittest.TestCase):
    def test_a_field_names_the_model_over_its_table(self):
        message = {"fa": "یافت نشد", "en": "Not found"}
        old = {"fields": [{"slug": "worker", "type": "lookup", "target": "entity:Employee", "targetLabel": "{FirstName} {LastName}", "labelWith": "model",
                           "mustExist": {"where": {"IsActive": True}, "message": message}}]}
        before = json.dumps(old)
        self.assertEqual({"fields": [{"slug": "worker", "type": "lookup", "target": "organization.employee", "targetLabel": "{first-name} {last-name}",
            "labelWith": "model",
                                      "mustExist": {"where": {"is-active": True}, "message": message}}]}, read(old))
        self.assertEqual(before, json.dumps(old))

    def test_a_lookup_of_a_list_names_fields(self):
        for old, today in [
            ([{"name": "who", "field": "worker", "label": "{FirstName} {LastName}", "columns": {"job": "Position", "code": "PersonnelCode"}}],
             [{"name": "who", "field": "worker", "label": "{first-name} {last-name}", "columns": {"job": "job-title", "code": "personnel-code"}}]),
            ({"who": "worker.LastName", "where": "place.name"}, {"who": "worker.last-name", "where": "place.name"}),
            ([{"name": "unit", "from": "unitId", "target": "entity:Department", "label": {"fa": "NameFa", "en": "Name"}}],
             [{"name": "unit", "from": "unitId", "target": "organization.department", "label": {"fa": "name-fa", "en": "name"}}]),
            ([{"name": "unit", "via": "place", "field": "department", "label": "Name"}],
            [{"name": "unit", "via": "place", "field": "department", "label": "name"}]),
            ([{"name": "job", "field": "account", "label": "{EmployeeId.Position}"}],
            [{"name": "job", "field": "account", "label": "{employee-id.job-title}"}]),
        ]:
            with self.subTest(old=old):
                self.assertEqual(today, read({"lookups": old})["lookups"])

    def test_a_chained_lookup_reads_the_table_of_the_column_before_it(self):
        old = [{"name": "user", "field": "account", "columns": {"person": "EmployeeId"}}, {"name": "job", "from": "person", "label": "Position"}]
        self.assertEqual("job-title", read({"lookups": old})["lookups"][1]["label"])

    def test_a_text_that_names_a_column_of_a_lookup_names_its_field(self):
        for old, today in [
            ({"sort": ["seller.Name"], "search": ["code", "seller.VendorCode"]}, {"sort": ["seller.name"], "search": ["code", "seller.vendor-code"]}),
            ({"text": "{worker.FirstName} ({code})"}, {"text": "{worker.first-name} ({code})"}),
            ({"require": {"worker.Position": "x"}}, {"require": {"worker.job-title": "x"}}),
            ({"recordType": "desk.bill", "sort": ["vendor.Name"]}, {"recordType": "desk.bill", "sort": ["vendor.name"]}),
            ({"recordType": "desk.bill", "sort": ["job.worker.LastName"]}, {"recordType": "desk.bill", "sort": ["job.worker.last-name"]}),
            ({"sort": ["place.Name"]}, {"sort": ["place.Name"]}),   # the field names a model already
            ({"note": "seller.Name"}, {"note": "seller.Name"}),   # not a text that names fields
        ]:
            with self.subTest(old=old):
                self.assertEqual(today, read({"list": old})["list"])

    def test_link_texts_and_follows_name_no_table(self):
        self.assertEqual([{"name": "names", "field": "links", "model": "organization.discipline", "label": "name", "second": "name-fa", "active": "is-active"}],
                         read({"linkTexts": [{"name": "names", "field": "links", "entity": "Discipline", "label": "Name", "second": "NameFa",
                         "active": "IsActive"}]})["linkTexts"])
        self.assertEqual({"field": "seller", "values": {"name": "{name}", "code": "{vendor-code}", "kind": "Vendor"}},
                         read({"follows": {"entity": "Vendor", "field": "seller",
                         "values": {"name": "{Name}", "code": "{VendorCode}", "kind": "Vendor"}}})["follows"])

    def test_an_import_still_maps_columns(self):
        stage = {"stage": {"lookups": {"worker": {"code": "PersonnelCode", "name": "LastName"}}, "sort": ["worker.LastName"]}}
        self.assertEqual(stage, read({"import": stage})["import"])

    def test_what_is_in_the_words_of_today_stays(self):
        today = doc({"fields": [{"slug": "worker", "type": "lookup", "target": "organization.employee", "targetLabel": "{first-name} {last-name}"}],
                     "lookups": [{"name": "who", "field": "worker", "label": "last-name"}], "sort": ["worker.last-name"]})
        self.assertEqual(today, mt.whole(today, mt.Targets({"a": today})))

    def test_a_table_has_one_model_and_a_column_one_field(self):
        self.assertEqual(len(mt.MAP), len({words["model"] for words in mt.MAP.values()}))
        for entity, column, field in [("WorkOrder", "Status", "stage"), ("Equipment", "TagNumber", "tag-number"), ("Employee", "EmployeeId", "id"),
                ("Employee", "DepartmentId", "department"),
                                      ("ApplicationUser", "EmployeeId.Position", "employee-id.job-title")]:
            with self.subTest(entity=entity, column=column):
                self.assertEqual(field, mt.slug(entity, column))

    def test_no_shipped_definition_names_a_table(self):
        with mock.patch("sys.argv", ["model_targets.py", "--check"]), mock.patch("builtins.print"):
            self.assertEqual(0, mt.main())


if __name__ == "__main__":
    unittest.main()
