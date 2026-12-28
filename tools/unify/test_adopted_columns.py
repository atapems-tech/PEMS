"""The columns of an adopted model, short and whole."""
import unittest

import adopted_columns as ac

FIELDS = [{"slug": "order-date", "type": "date"}, {"slug": "supplier", "type": "lookup"}, {"slug": "note", "type": "text"}, {"slug": "added", "type": "text"}]


def model(adopt: dict, **storage) -> dict:
    return {"fields": FIELDS, "storage": {"adopt": adopt, **storage}}


class AdoptedColumns(unittest.TestCase):
    WHOLE = {"order-date": "OrderDate", "supplier": "SupplierId", "note": "Remarks"}

    def test_a_field_is_the_column_of_its_name_and_the_own_ones_are_listed(self):
        written = model({"entity": "Order", "columns": {"note": "Remarks"}, "own": ["added"]})
        self.assertEqual(self.WHOLE, ac.whole_storage(written)["storage"]["adopt"]["columns"])
        self.assertEqual(written, ac.short_storage(model({"entity": "Order", "columns": self.WHOLE, "own": ["added"]})))
        self.assertEqual(written, ac.short_storage(model({"entity": "Order", "same": ["order-date", "supplier"], "columns": {"note": "Remarks"}})))

    def test_a_field_whose_type_changed_left_its_column(self):
        whole = ac.whole_storage(model({"columns": {"note": "Remarks"}, "own": ["added"]}, changed={"order-date": {"from": "text"}}))
        self.assertNotIn("order-date", whole["storage"]["adopt"]["columns"])


if __name__ == "__main__":
    unittest.main()
