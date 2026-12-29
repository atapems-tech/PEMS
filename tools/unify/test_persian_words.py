"""The Persian words of the texts (SCRUM-1512)."""
import os
import sys
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import persian_words as words   # noqa: E402

ZWNJ = '\u200c'


class PersianWordsTests(unittest.TestCase):
    def test_a_word_of_the_list_is_said_in_persian(self):
        self.assertEqual('درخواست کار ساخته شد.', words.said('Work Request ساخته شد.'))

    def test_an_english_word_behind_its_persian_one_goes(self):
        self.assertEqual('مکانیک', words.said('مکانیک (Mechanical)'))

    def test_the_plural_is_joined(self):
        self.assertEqual(f'دستور کار{ZWNJ}ها باز است', words.said('Work Order ها باز است'))

    def test_names_of_code_places_and_values_stay(self):
        for text in ('ستون WorkOrderId خالی است', 'مقدار {Draft} خالی است', 'فقط Work Order'[4:], 'نشانی /Draft/x باز نشد'):
            self.assertEqual(text, words.said(text))

    def test_a_word_nobody_decided_is_named(self):
        self.assertEqual(['Gizmo'], words.left('یک Gizmo ثبت شد'))
        self.assertEqual([], words.left('فایل Excel ثبت شد'))


if __name__ == '__main__':
    unittest.main()
