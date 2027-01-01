"""What module_versions.py asks of a module, on small definitions."""
import copy
import unittest

import module_versions as mv

PRODUCT = "2027.2.0"


def shop(version="1.0.0", changes="New.", **payload) -> dict:
    return {"kind": "module", "key": "shop", "payload": {"module": {"slug": "shop"}, "contents": {"models": ["desk.order"]},
            "release": {"version": version, "fits": {"from": "2027.1.0"}, "changes": {"en": changes, "fa": changes}}, **payload}}


def model(key="desk.order", **payload) -> dict:
    return {"kind": "model", "key": key, "payload": {"fields": [{"slug": "code"}], **payload}}


class ModuleVersionsTests(unittest.TestCase):
    def test_a_version_is_three_numbers(self):
        self.assertEqual((2027, 1, 10), mv.number("2027.1.10"))
        self.assertEqual([None] * 5, [mv.number(t) for t in ("1.0", "1.0.0.0", "01.0.0", "v1.0.0", None)])

    def test_before_the_first_release_only_the_release_itself_is_looked_at(self):
        self.assertEqual([], mv.problems(None, [shop(), model()], PRODUCT))
        self.assertIn("release.version", mv.problems(None, [shop("1.0")], PRODUCT)[0])
        self.assertIn("release.changes", mv.problems(None, [shop(changes=" ")], PRODUCT)[0])
        late = shop()
        late["payload"]["release"]["fits"] = {"from": "2027.1.0", "to": "2027.1.9"}
        self.assertIn("release.fits", mv.problems(None, [late], PRODUCT)[0])
        self.assertIn("release.version", mv.problems(None, [shop(release={})], PRODUCT)[0])

    def test_a_changed_module_goes_up(self):
        before = [shop(), model()]
        self.assertEqual([], mv.problems(before, copy.deepcopy(before), PRODUCT))
        for after in ([shop(settings={"a": 1}), model()], [shop(), model(seed={"rows": []})], [shop(), model(), model("shop.desk")], [shop()]):
            self.assertIn("still 1.0.0", mv.problems(before, after, PRODUCT)[0])
        self.assertEqual([], mv.problems(before, [shop("1.0.1", "Repaired."), model(seed={})], PRODUCT))
        self.assertIn("still says", mv.problems(before, [shop("1.1.0"), model(seed={})], PRODUCT)[0])
        self.assertIn("still 0.9.0", mv.problems(before, [shop("0.9.0"), model()], PRODUCT)[0])

    def test_a_module_that_is_new_since_the_release_keeps_its_first_version(self):
        self.assertEqual([], mv.problems([], [shop(), model()], PRODUCT))

    def test_the_shipped_modules_are_right(self):
        self.assertEqual([], mv.problems(None, mv.now(), mv.product_version()))


if __name__ == "__main__":
    unittest.main()
