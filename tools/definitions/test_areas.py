"""python -m unittest discover -s tools/definitions"""
import json
import unittest

import areas


class AreasTests(unittest.TestCase):
    def test_a_file_belongs_to_the_module_or_the_longest_folder(self):
        folders = {"PEMS.Web/": "web", "PEMS.Web/Definitions/": "engines"}
        self.assertEqual("engines", areas.area_of("PEMS.Web/Definitions/RecordGrid.cs", folders))
        self.assertEqual("web", areas.area_of("PEMS.Web/Program.cs", folders))
        self.assertEqual("definitions/work", areas.area_of(areas.SHIPPED + "model/core/work.order.json", folders))
        self.assertIsNone(areas.area_of("PEMS.Tests/A.cs", folders))

    def test_every_shipped_module_has_its_area(self):
        store = json.loads(areas.STORE.read_text(encoding="utf-8"))
        there = {areas.area_of(path, store["folders"]) for path in areas.git("ls-files", areas.SHIPPED).splitlines()}
        self.assertEqual(set(), there - set(store["closed"]))


if __name__ == "__main__":
    unittest.main()
