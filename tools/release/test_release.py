"""Tests of the release tools: cd tools/release && python -m unittest   (small files in a folder of their own; nothing is built)."""
import json
import tempfile
import unittest
from pathlib import Path

import changes
import release_list as rl

SAMPLE = Path(__file__).with_name("sample-list.json")
RELEASE = {"version": "1.1.0", "fits": {"from": "2027.1.0", "to": "2027.9.9"}, "changes": {"en": "New.", "fa": "تازه."}}


def shop(release=RELEASE) -> list[dict]:
    return [{"kind": "module", "key": "shop", "title": {"en": "Shop", "fa": "فروشگاه"},
             "payload": {"contents": {"models": ["desk.order"]}, "release": release}}]


class ReleaseTests(unittest.TestCase):
    def setUp(self):
        self.held = tempfile.TemporaryDirectory()
        self.folder, self.symbols = Path(self.held.name, "program"), Path(self.held.name, "symbols")
        self.addCleanup(self.held.cleanup)

    def put(self, *paths: str) -> None:
        for path in paths:
            (self.folder / path).parent.mkdir(parents=True, exist_ok=True)
            (self.folder / path).write_text(path, encoding="utf-8", newline="")

    def test_a_release_holds_only_what_is_expected(self):
        kept = ["PEMS.Web.exe", "PEMS.Web.dll", "fa/PEMS.Web.resources.dll", "wwwroot/css/site.css", "wwwroot/js/site.js.br",
                "definitions-system/model/core/shop.item.json"]
        self.put(*kept, "PEMS.Web.pdb", "wwwroot/uploads/a.png", "env/site.env", "appsettings.Development.json", "x86/a.dll")
        rl.tidy(self.folder, self.symbols)
        self.assertEqual(sorted(kept), rl.files_of(self.folder))
        self.assertEqual(["PEMS.Web.pdb"], rl.files_of(self.symbols))
        self.assertFalse((self.folder / "wwwroot/uploads").exists())

    def test_a_file_nobody_expects_stops_it_and_nothing_is_touched(self):
        for path in ("site.secrets.env", "keys/a.pfx", "wwwroot/notes.docx", "tool.exe", "de/a.resources.dll"):
            self.put(path, "a.pdb")
            with self.assertRaises(SystemExit) as stopped:
                rl.tidy(self.folder, self.symbols)
            self.assertIn(path, str(stopped.exception))
            self.assertTrue((self.folder / "a.pdb").exists())
            (self.folder / path).unlink()

    def test_the_list_is_the_sample_the_program_reads_too(self):
        self.put("PEMS.Web.exe", "definitions-system/module/core/shop.json",
                 "definitions-system/model/core/desk.order.json", "definitions-system/model/core/other.a.json")
        content = rl.listed(self.folder, "2027.2.0", shop(), shop({**RELEASE, "version": "1.0.0"}),
            tag="v2027.2.0", commit="0" * 40, buildDate="2027-02-03", migrations=["20270101000000_First"], oldestOrigin="2027.1.0", issues=["SCRUM-7"])
        rl.write(self.folder, content)
        written = (self.folder / rl.UNSIGNED).read_text(encoding="utf-8")
        self.assertEqual(SAMPLE.read_text(encoding="utf-8"), written)
        self.assertEqual(["core", "shop", "shop", "core"], [next(f["part"] for f in content["files"] if f["path"].endswith(end))
            for end in (".exe", "shop.json", "order.json", "a.json")])

    def test_what_is_not_known_is_left_out(self):
        self.put("a.dll")
        content = rl.listed(self.folder, "2027.1.0", shop({}), None, tag=None, commit="c", buildDate="2027-01-01", migrations=[], oldestOrigin=None, issues=[])
        self.assertFalse({"tag", "oldestOrigin"} & {*content})
        self.assertEqual(["core"], [p["name"] for p in content["parts"]])

    def test_the_changes_are_the_subjects_by_issue(self):
        lines = ["SCRUM-12: second thing (hamid)", "SCRUM-3, SCRUM-12: a list (#14)",
                 "SCRUM-12: second thing (hamid)", "SCRUM-12: more (of it) here (hamid) (#15)", "no key"]
        self.assertEqual({"SCRUM-3": ["A list"], "SCRUM-12": ["Second thing", "More (of it) here"]}, changes.by_issue(lines))
        self.assertEqual(["SCRUM-3", "SCRUM-12"], changes.issues(lines))
        self.assertEqual("## 2027.1.0\n\n- SCRUM-3: A list\n- SCRUM-12: Second thing; More (of it) here\n", changes.text("2027.1.0", lines))


if __name__ == "__main__":
    unittest.main()
