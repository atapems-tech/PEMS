"""Tests of the release tools: cd tools/release && python -m unittest   (small files in a folder of their own; nothing is built)."""
import json
import tempfile
import unittest
import unittest.mock
from pathlib import Path

import changes
import notices
import release_list as rl
import scan
import shipped_content as sc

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
        kept = ["PEMS.Updater.exe", "PEMS.Updater.deps.json", "PEMS.Web.exe", "PEMS.Web.dll", "fa/PEMS.Web.resources.dll", "wwwroot/css/site.css", "wwwroot/js/site.js.br",
                "definitions-system/model/core/shop.item.json"]
        self.put(*kept, "PEMS.Web.pdb", "wwwroot/uploads/a.png", "env/site.env", "definitions-samples/erm.json", "appsettings.Development.json", "x86/a.dll")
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

    def test_a_version_with_one_row_of_a_table_of_the_users_stops(self):   # SCRUM-1594
        def module(rows: dict) -> None:
            file = self.folder / "definitions-system/module/core/shop.json"
            file.parent.mkdir(parents=True, exist_ok=True)
            file.write_text(json.dumps({"kind": "module", "key": "shop", "payload": {"seed": {"shop-rows": {"payload": {"lists": [{"rows": [["A"]], **rows}]}}}}}))
        for right in ({"model": "erm.level"}, {"table": {"entity": "Department"}}):
            module(right)
            self.assertEqual([], sc.problems(self.folder))
        for wrong in ({"model": "erm.entry"}, {"table": {"entity": "ApplicationUser"}}, {"model": "erm.level", "sample": True}, {}, {"use": "help.nothing"},
                      {"model": "erm.level", "ensure": [{"model": "erm.entry"}]}):
            module(wrong)
            self.assertEqual(1, len(sc.problems(self.folder)), wrong)

    def test_the_source_brings_rows_of_the_basics_only(self):
        self.assertEqual([], sc.problems())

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



class Scan(unittest.TestCase):
    def finds(self, files: dict[str, bytes]) -> list[tuple[str, int, str]]:
        with tempfile.TemporaryDirectory() as place:
            for path, content in files.items():
                (Path(place) / path).parent.mkdir(parents=True, exist_ok=True)
                (Path(place) / path).write_bytes(content)
            return scan.finds(Path(place), ["desk-computer"])

    def test_each_find_is_named_by_file_line_and_rule(self):
        secret = "Pass" + "word=" + "not-a-real-one"
        found = self.finds({
            "appsettings.json": ('{\n "a": "Server=x;' + secret + ';"\n}').encode(),
            "web.config": b"<a>\n<b/>\nServer=10.1.2." + b"3/ C:\\Users\\somebody\\x</a>",
            "PEMS.Web.dll": b"\x01\x02" + "on Desk-Computer".encode("utf-16le") + b"\x00\x00",
            "PEMS.Licensing.dll": b'\x01"key_id": "dev-somebody"\x02',
            "wwwroot/js/site.js": b"-----BEGIN " + b"PRIVATE KEY-----"})
        self.assertEqual([("PEMS.Licensing.dll", 1, "development key"), ("PEMS.Web.dll", 1, "name of a computer, account or server"), ("appsettings.json", 2, "password"),
                          ("web.config", 3, "folder of an account"), ("web.config", 3, "internal address"), ("wwwroot/js/site.js", 1, "private key")],
                         sorted(found))

    def test_code_versions_and_what_a_release_leaves_out_are_no_finds(self):
        self.assertEqual([], self.finds({
            "wwwroot/js/site.js": b"form.password=input.value",
            "PEMS.Web.deps.json": b'{"assemblyVersion": "10.0.0.0"}', "PEMS.AI.dll": b"Some.Library, Version=10.0.0.0\x0010.0.16.0\x00, Password = \x00next text",
            "env/demo.env": b"Host=desk-computer", "PEMS.Web.pdb": b"desk-computer",
            "definitions-system/model/core/a.json": b'{"Password": "field:password"}'}))

    def test_what_is_accepted_needs_its_rule_and_its_file(self):
        found = [("a.json", 1, "password"), ("b.json", 1, "password")]
        with unittest.mock.patch.dict(scan.ACCEPTED, {("password", r"a\.json"): "an example"}):
            self.assertEqual(found[1:], scan.open_finds(found))



class Notices(unittest.TestCase):
    def test_each_direct_package_and_library_of_the_browser_stands_in_the_notices(self):
        self.assertEqual([], notices.missing())

    def test_what_a_package_needs_is_found_for_the_nearest_framework_and_in_the_highest_version(self):
        def nuspec(name: str, version: str, groups: str) -> None:
            at = Path(place, name, version)
            at.mkdir(parents=True)
            at.joinpath(f"{name}.nuspec").write_text(f'<package xmlns="urn:x"><metadata><license type="expression">MIT</license><authors>A</authors>'
                                                     f"<dependencies>{groups}</dependencies></metadata></package>", encoding="utf-8")
        with tempfile.TemporaryDirectory() as place, unittest.mock.patch.object(notices, "PACKAGES", Path(place)), \
                unittest.mock.patch.object(notices, "direct_packages", lambda: {"a": "1.0.0", "b": "1.0.0"}):
            nuspec("a", "1.0.0", '<group targetFramework="net8.0"><dependency id="c" version="[2.0.0, )"/><dependency id="System.X" version="4.0.0"/></group>'
                                 '<group targetFramework=".NETStandard2.0"><dependency id="old" version="1.0.0"/></group>')
            nuspec("b", "1.0.0", '<dependency id="c" version="10.0.0"/>')
            nuspec("c", "2.0.0", "")
            nuspec("c", "10.0.0", "")
            self.assertEqual([("a", "1.0.0"), ("b", "1.0.0"), ("c", "10.0.0")], sorted(part[:2] for part in notices.packages()))


if __name__ == "__main__":
    unittest.main()
