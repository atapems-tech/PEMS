"""A member the program asks for by its address stays where it stands, also when the script puts the last word of the address there itself."""
import unittest

import homes


class AskedBy(unittest.TestCase):
    PROGRAM = {("actions", "view-"), ("sources", "views")}

    def test_whole_address_and_beginning(self):
        self.assertTrue(homes.asked_by(self.PROGRAM, ("sources", "views")))
        self.assertTrue(homes.asked_by(self.PROGRAM, ("actions", "view-delete")))

    def test_only_a_beginning_with_a_dash_of_the_same_section(self):
        self.assertFalse(homes.asked_by(self.PROGRAM, ("sources", "view-delete")))
        self.assertFalse(homes.asked_by(self.PROGRAM, ("sources", "views-of-all")))


if __name__ == '__main__':
    unittest.main()
