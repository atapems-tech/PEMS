"""What migrations.py asks of a change, on the words of git."""
import unittest

import migrations as m

TABLE, FILE = m.TABLES + "20270301120000_Shop.cs", m.DEFINITIONS + "20270301130000_shop.json"


class MigrationsTests(unittest.TestCase):
    def test_a_migration_that_is_there_is_never_changed_or_taken_away(self):
        self.assertEqual(2, len(m.not_kept(f"M\t{TABLE}\nD\t{FILE}\n", "main")))
        self.assertIn("taken away", m.not_kept(f"D\t{FILE}", "main")[0])

    def test_a_new_one_and_what_only_helps_may_change(self):
        helpers = f"M\t{TABLE.replace('.cs', '.Designer.cs')}\nM\t{m.TABLES}PEMSDbContextModelSnapshot.cs\nM\t{m.DEFINITIONS}README.md"
        self.assertEqual([], m.not_kept(f"A\t{TABLE}\nA\t{FILE}\n{helpers}", "main"))


if __name__ == "__main__":
    unittest.main()
