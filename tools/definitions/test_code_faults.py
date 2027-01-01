"""python -m unittest discover -s tools/definitions"""
import unittest

import code_faults


def found(letter: str, text: str, name: str = "x/A.cs") -> list[str]:
    return [what for _, what in code_faults.hits({name: text}, [letter])[letter]]


def method(body: str, name: str = "Do", asked: str = "object value") -> str:
    return f"    private static async Task {name}({asked})\n    {{\n        {body}\n    }}\n"


class CodeFaultsTests(unittest.TestCase):
    def test_a_a_source_answers_with_the_page_that_was_asked(self):
        asked = "GridDataRequest request"
        self.assertEqual(1, len(found("a", method("return (rows, rows.Count);", asked=asked))))
        self.assertEqual(1, len(found("a", method("return (rows.Cast<object>().ToList(), rows.Count);", asked=asked))))
        self.assertEqual([], found("a", method("return GridRows.Answer(rows, request.Grid);", asked=asked)))

    def test_b_a_failure_is_told(self):
        caught = lambda which, then: found("b", method(f"try {{ Go(); }} catch {which}{{ {then} }}"))
        self.assertEqual(1, len(caught("", "")))
        self.assertEqual(1, len(caught("(Exception ex) when (ex is not OperationCanceledException) ", "return Refused(text);")))
        self.assertEqual(1, len(caught("(DbException) ", "return [];")))
        for which, then in (("(DbException) ", "return Refused(text);"), ("(Exception ex) ", "log.LogError(ex, text);"), ("(Exception ex) ", "failure = ex;"),
                ("(JsonException) ", "return null;"), ("(Exception ex) when (ex is JsonException) ", "return null;")):
            self.assertEqual([], caught(which, then))

    def test_c_the_same_method_stands_once(self):
        long = "return EntityJson.Show(RecordValues.Shown({0})).Trim().ToUpperInvariant().Replace(first, second);"
        both = method(long.format("value")) + method(long.format("given"), "Other", "string given")
        self.assertEqual(["is the same as x/A.cs Other"], found("c", both))
        self.assertEqual([], found("c", both.replace("given)).Trim()", "given)).Trim(' ')")))

    def test_d_to_f_what_a_person_hears_and_reads(self):
        self.assertEqual(1, len(found("d", '<button type="button"\n class="btn-close"></button>', "x/A.razor")))
        self.assertEqual([], found("d", '<button class="btn-close"\n aria-label="@Close"></button>', "x/A.razor"))
        self.assertEqual(1, len(found("e", 'var moved = from + " \u2192 " + to;')))
        self.assertEqual([], found("e", 'var arrow = Locale.IsRightToLeft ? "\u2190" : "\u2192";   // a \u2192 b'))
        self.assertEqual(1, len(found("f", 'return status.Title("en");')))
        self.assertEqual([], found("f", 'return Msg(status.Title("en"), status.Title("fa"));'))

    def test_g_a_script_of_a_page_waits_for_the_helpers(self):
        script = {"x/a.js": "PemsFetch.answer(1)", "x/b.js": "go()"}
        page = lambda text: [at for at, _ in code_faults.hits({**script, "x/P.cshtml": text}, ["g"])["g"]]
        self.assertEqual(["P.cshtml a.js"], page('<script src="~/js/a.js"></script><script src="~/js/b.js"></script>'))
        self.assertEqual([], page('<script src="~/js/a.js" defer></script>@section Scripts {<script src="~/js/a.js"></script>}'))

    def test_h_only_the_installer_reads_the_seeds(self):
        reads = method("var all = ShippedDefinitionFiles.Held(folder);")
        self.assertEqual(1, len(found("h", reads)))
        self.assertEqual([], found("h", reads, "x/SystemDefinitionSeeder.cs"))

    def test_the_code_has_no_hit_without_a_reason_and_no_reason_without_a_hit(self):
        self.assertEqual(0, code_faults.main(["--check"]))


if __name__ == "__main__":
    unittest.main()
