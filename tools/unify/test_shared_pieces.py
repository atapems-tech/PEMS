"""The rules of shared_pieces.py; PEMS.Tests/Definitions/SharedPiecesTests.cs asks the engine the same."""
import unittest

import shared_pieces as sp


def whole(payload: dict) -> dict:
    return sp.whole({"kind": "model", "key": "m.x", "payload": payload})["payload"]


class SharedPieces(unittest.TestCase):
    def test_a_piece_stands_where_it_is_used_with_what_differs(self):
        self.assertEqual({"a": {"x": 1, "in": {"p": 1, "q": 3}}, "b": {"in": {"p": 1, "q": 2}}},
                         whole({"shared": {"one": {"x": 1, "in": {"p": 1, "q": 2}}}, "a": {"use": "one", "in": {"q": 3}}, "b": {"use": "one", "x": None}}))

    def test_a_list_of_the_piece_goes_on_with_more_and_back(self):
        shared = {"shared": {"rows": {"fields": ["a"], "save": {"steps": [1]}, "more": {"en": "More"}}, "z": "z"}}
        use = {"use": "rows", "key": "k", "more": {"fields": ["b", {"use": "z"}], "save": {"steps": [2]}, "sort": ["a"]}}
        made = {"fields": ["a", "b", "z"], "save": {"steps": [1, 2]}, "more": {"en": "More"}, "key": "k", "sort": ["a"]}
        self.assertEqual({"a": made}, whole({**shared, "a": use}))
        base = {"fields": ["a"], "save": {"steps": [1], "x": 1}}
        for now in ({"fields": ["a", "b"], "save": {"steps": [1, 2], "x": 2}}, {"fields": ["a", None], "save": {"steps": [3], "x": 1}}):
            self.assertEqual({"a": now}, whole({"shared": {"rows": base}, "a": {"use": "rows", **sp.differing(base, now)}}))
        with self.assertRaises(ValueError):
            whole({**shared, "a": {"use": "rows", "more": {"more": [1]}}})

    def test_a_list_goes_into_the_list_and_words_are_filled(self):
        self.assertEqual({"a": [0, {"n": "/d/letter-rows"}, {"n": 7}, 9]},
                         whole({"shared": {"two": [{"n": "/d/{key}-rows"}, {"n": "{count}"}]},
                         "a": [0, {"use": "two", "with": {"key": "letter", "count": 7}}, 9]}))

    def test_a_model_without_an_access_has_the_one_its_module_gives_it(self):
        def model(slug, **more):
            return {"kind": "model", "key": f"shop.{slug}", "payload": {"model": {"module": "shop", "slug": slug}, **more}}
        said = {"permissions": {"read": "Shop.View"}, "derived": "read"}
        module = {"kind": "module", "key": "shop", "payload": {"module": {"slug": "shop"}, "contents": {"models": ["shop.a", "shop.b"]}}}
        made = sp.access_in_module(module, [model("a", access=said), model("b", access=said)], "view")
        self.assertEqual({"models": ["shop.a", "shop.b"], **said}, made["shop"]["payload"]["access"]["view"])
        given = sp.of_modules([made["shop"]])
        self.assertNotIn("access", made["shop.a"]["payload"])
        self.assertEqual(said, sp.whole(made["shop.a"], given)["payload"]["access"])
        for own in (model("a", access={}), model("c")):   # an empty access is an access of its own; a model in no group keeps none
            self.assertEqual(own, sp.whole(own, given))
        with self.assertRaises(ValueError):
            sp.of_modules([{**module, "payload": {**module["payload"], "access": {"x": {"models": ["other.a"], **said}}}}])

    def test_each_stands_once_per_entry(self):
        self.assertEqual({"a": [{"id": "x", "title": {"en": "X", "fa": "ایکس"}}, {"id": "y", "title": None}]},
                         whole({"a": [{"each": [{"id": "x", "title": {"en": "X", "fa": "ایکس"}}, {"id": "y", "title": None}],
                         "part": {"id": "{id}", "title": "{title}"}}]}))

    def test_let_names_an_expression_and_a_later_name_uses_an_earlier_one(self):
        self.assertEqual({"a": {"when": "((due) < today()) && ok", "in": [{"show": "(due)"}]}},
                         whole({"a": {"let": {"d": "due", "late": "let.d < today()"}, "when": "let.late && ok", "in": [{"show": "let.d"}]}}))

    def test_a_named_expression_uses_names_before_and_after_it(self):
        self.assertEqual({"a": {"v": "((1 + 2) * 2) > (1 + 2)"}},
                         whole({"a": {"let": {"b": "let.c * 2", "c": "1 + 2"}, "v": "let.b > let.c"}}))
        for let in ({"d": "let.d"}, {"use": "none"}):   # a name that means itself, or that no let gives
            with self.assertRaises(ValueError):
                whole({"a": {"let": let, "v": "let.d"}})

    def test_a_piece_that_uses_itself_or_is_not_there_is_refused(self):
        for payload in ({"shared": {"a": {"b": {"use": "a"}}}, "x": {"use": "a"}}, {"x": {"use": "none"}}):
            with self.assertRaises(ValueError):
                whole(payload)

    def test_a_piece_of_a_module_stands_in_every_container_that_names_it(self):
        pieces = sp.of_modules([{"kind": "module", "key": "m", "payload": {"shared": {"side": [{"href": "/p/{page}"}],
                                 "deep": {"in": {"use": "m.side", "with": {"page": "b"}}}}}}])
        payload = {"a": [{"use": "m.side", "with": {"page": "a"}}], "b": {"use": "m.deep"}}
        self.assertEqual({"a": [{"href": "/p/a"}], "b": {"in": [{"href": "/p/b"}]}},
                         sp.whole({"kind": "model", "key": "m.x", "payload": payload}, pieces)["payload"])

    def test_sharing_a_block_keeps_what_the_container_says(self):
        before = {"kind": "model", "key": "m.x", "payload": {"model": {}, "a": {"x": 1, "y": [1, 2]}, "b": {"x": 2, "y": [1, 2]}}}
        made = sp.share(before, "one", ["/a", "/b"])
        self.assertEqual({"model": {}, "shared": {"one": {"x": 1, "y": [1, 2]}}, "a": {"use": "one"}, "b": {"use": "one", "x": 2}}, made["payload"])
        self.assertEqual(before["payload"], sp.whole(made)["payload"])

    def test_a_rewritten_container_keeps_its_pieces(self):
        def doc(payload):
            return {"kind": "model", "key": "m.x", "payload": payload}
        before = doc({"model": {}, "shared": {"one": {"x": "oldName"}}, "a": {"use": "one"}, "b": {"use": "one", "y": 2}})
        now = doc({"model": {}, "a": {"x": "old-name"}, "b": {"x": "old-name", "y": 3}})
        self.assertEqual({"model": {}, "shared": {"one": {"x": "old-name"}}, "a": {"use": "one"}, "b": {"use": "one", "y": 3}}, sp.kept(before, now)["payload"])


if __name__ == "__main__":
    unittest.main()
