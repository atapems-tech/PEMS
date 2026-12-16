#!/usr/bin/env python3
"""SCRUM-1303 (redesign C1): the expression rename of a record module's conversion to models. A conversion aid, not parity (the parity reference is the C# surface test).

A record type's expressions (formula, rules, conditions) read its fields as `values.camelName` and a settings record type's as `settings.camelName`. A model's fields are slugs, which are
not identifiers, so the converted expression reads them as `values['due-date']`. The map is the model's `legacy.columns` (old field name to field slug); `settings` uses the settings model's.

* A name the map does not know is kept as it is (a system column, a name of another record type).
* Text inside quotes is never renamed: `'values.x'` stays.
* A member access that is already a lookup (`values['x']`) is kept.

Usage:
  python tools/definition-audit/rename_expr.py --model <model.json> [--settings <settings-model.json>] "<expression>"
  python tools/definition-audit/rename_expr.py --self-test
"""
import argparse
import json
import re
import sys

_NAME = re.compile(r"(?<![A-Za-z0-9_.'\"])(values|settings)\.([a-z][A-Za-z0-9]*)(?![A-Za-z0-9_(])")


def rename(expression, columns, settings_columns=None):
    """The expression with `values.x` and `settings.x` read through the maps; text inside single or double quotes is left as it is."""
    maps = {"values": columns or {}, "settings": settings_columns or {}}
    out = []
    i = 0
    n = len(expression)
    while i < n:
        c = expression[i]
        if c in "'\"":
            j = i + 1
            while j < n and expression[j] != c:
                j += 2 if expression[j] == "\\" else 1
            out.append(expression[i:j + 1])
            i = j + 1
            continue
        j = i
        while j < n and expression[j] not in "'\"":
            j += 1
        out.append(_NAME.sub(lambda m: "%s['%s']" % (m.group(1), maps[m.group(1)][m.group(2)]) if m.group(2) in maps[m.group(1)] else m.group(0), expression[i:j]))
        i = j
    return "".join(out)


def columns_of(path):
    with open(path, encoding="utf-8") as f:
        root = json.load(f)
    payload = root.get("payload", root)
    return dict((payload.get("legacy") or {}).get("columns") or {})


def self_test():
    cols = {"dueDate": "due-date", "amount": "amount"}
    settings = {"rate": "hourly-rate"}
    cases = [
        ("values.dueDate > now", "values['due-date'] > now", "a field is read by its slug"),
        ("values.amount * settings.rate", "values['amount'] * settings['hourly-rate']", "settings read through the settings model's map"),
        ("settings.unknown + values.other", "settings.unknown + values.other", "rename_expr_keeps_settings_lookups_and_strings: unknown names are kept"),
        ("values['due-date'] == 'values.dueDate'", "values['due-date'] == 'values.dueDate'", "rename_expr_keeps_settings_lookups_and_strings: a lookup and a quoted text are kept"),
        ('"values.amount" + values.amount', '"values.amount" + values[\'amount\']', "double quotes are text too"),
        ("row.values.amount", "row.values.amount", "a member of something else is not the record's values"),
        ("values.amountTotal", "values.amountTotal", "a longer name is another name"),
    ]
    failed = 0
    for given, expected, name in cases:
        got = rename(given, cols, settings)
        if got != expected:
            failed += 1
            print("FAIL %s: %r -> %r, expected %r" % (name, given, got, expected))
    print("rename_expr self-test: %d/%d passed" % (len(cases) - failed, len(cases)))
    return 1 if failed else 0


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--self-test", action="store_true")
    parser.add_argument("--model", help="the converted model's JSON (its legacy.columns)")
    parser.add_argument("--settings", help="the converted settings model's JSON (its legacy.columns)")
    parser.add_argument("expression", nargs="?")
    args = parser.parse_args()
    if args.self_test:
        return self_test()
    if not args.model or args.expression is None:
        parser.error("--model and an expression are required")
    print(rename(args.expression, columns_of(args.model), columns_of(args.settings) if args.settings else None))
    return 0


if __name__ == "__main__":
    sys.exit(main())
