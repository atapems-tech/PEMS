"""SCRUM-1446: the short grants (the same cases as PEMS.Tests/Definitions/GrantShapesTests.cs)."""
import unittest

import grant_shapes as gs

SHORT = [{"roles": ["Shop.Keeper"], "permissions": ["shop.order.read", "shop.order.write"]},
    {"permission": "shop.order.delete", "roles": ["Shop.Manager"], "keepActive": True}]
WHOLE = [{"permission": "shop.order.delete", "roles": ["Shop.Manager"], "keepActive": True}, {"permission": "shop.order.read", "roles": ["Shop.Keeper"]},
         {"permission": "shop.order.write", "roles": ["Shop.Keeper"]}]


class GrantShapes(unittest.TestCase):
    def test_a_grant_of_several_permissions_is_one_of_each(self):
        self.assertEqual(WHOLE, gs.whole_grants(SHORT))
        self.assertEqual(WHOLE, gs.whole_grants(WHOLE))
        self.assertEqual(SHORT[::-1], gs.short_grants(WHOLE))
        self.assertEqual(SHORT[::-1], gs.short_grants(SHORT))

    def test_what_is_no_grant_stays_as_it_is(self):
        for grants in ([{"roles": ["A"]}], ["x"], []):
            self.assertEqual(grants, gs.whole_grants(grants))


if __name__ == "__main__":
    unittest.main()
