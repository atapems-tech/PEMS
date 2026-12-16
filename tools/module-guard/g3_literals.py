#!/usr/bin/env python3
"""G3 ratchet: Persian-only string literals in C# (Robust DEC, guideline 10 section 0.2 rule 7; audit SCRUM-1038 gap G3; SCRUM-1099).

    python3 tools/module-guard/g3_literals.py              # check against the baseline (CI)
    python3 tools/module-guard/g3_literals.py --update     # lower the baseline after removing literals (never raises a count)
    python3 tools/module-guard/g3_literals.py --report     # every file with its count, highest first
    python3 tools/module-guard/g3_literals.py --self-test

A user-visible text in code must exist in fa and en: `TranslatableText.Of(("en", ...), ("fa", ...))`. This check counts, per C# file of the
product (tests, EF migrations and generated files excluded), the string literals that hold Persian letters and are not part of a bilingual pair.
A literal counts as paired when its line also holds a `"fa"` key, `TranslatableText`, or an English literal (two or more Latin words).
Comments are skipped. The check fails when a file has more such literals than its baseline row, or a file not in the baseline has any.
Removing literals is always welcome: run `--update` in the same pull request so the baseline follows. Standard library only.
"""
import argparse, json, re, subprocess, sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
BASELINE = Path(__file__).with_name("g3-baseline.json")
PERSIAN = re.compile(r"[؀-ۿﭐ-﷿ﹰ-﻿]")
ENGLISH = re.compile(r"[A-Za-z]{2,}[^A-Za-z؀-ۿ]+[A-Za-z]{2,}")
PAIRED = re.compile(r'"fa"|TranslatableText|\b\w+Fa\s*=[^=>]')   # a "fa" key, a TranslatableText, or the Persian twin of a field (NameFa = ...)
EXCLUDED_PARTS = {"bin", "obj", "Migrations", "legacy-trash", "node_modules"}


def product_files(paths):
    for p in paths:
        parts = p.split("/")
        if not p.endswith(".cs") or p.endswith((".Designer.cs", ".g.cs")) or EXCLUDED_PARTS & set(parts):
            continue
        if not parts[0].startswith("PEMS.") or ".Tests" in parts[0]:
            continue
        yield p


def literals(text):
    """(line number, literal text) for every string literal outside comments; handles "...", @"...", $"...", $@"...", raw \"\"\"...\"\"\" and chars."""
    out, i, n, line = [], 0, len(text), 1
    while i < n:
        c = text[i]
        if c == "\n":
            line += 1; i += 1; continue
        if text.startswith("//", i):
            j = text.find("\n", i); i = n if j < 0 else j; continue
        if text.startswith("/*", i):
            j = text.find("*/", i + 2); j = n if j < 0 else j + 2
            line += text.count("\n", i, j); i = j; continue
        if c == "'":
            j = i + 1
            while j < n and text[j] != "'" and text[j] != "\n":
                j += 2 if text[j] == "\\" else 1
            i = j + 1; continue
        m = re.match(r'(\$*@?\$*)("{3,}|")', text[i:i + 8])
        if m and (m.group(1) or c == '"'):
            prefix, quotes = m.group(1), m.group(2)
            start, j = line, i + len(prefix) + len(quotes)
            if len(quotes) >= 3:                       # raw string literal
                k = text.find(quotes, j); k = n if k < 0 else k
                body, end = text[j:k], k + len(quotes)
            elif "@" in prefix:                        # verbatim: "" is a quote
                k = j
                while k < n and not (text[k] == '"' and not text.startswith('""', k)):
                    k += 2 if text.startswith('""', k) else 1
                body, end = text[j:k], k + 1
            else:
                k = j
                while k < n and text[k] != '"' and text[k] != "\n":
                    k += 2 if text[k] == "\\" else 1
                body, end = text[j:k], k + 1
            out.append((start, body))
            line += text.count("\n", i, end); i = end; continue
        i += 1
    return out


def count(text):
    lines = text.split("\n")
    by_line = {}
    for ln, body in literals(text):
        by_line.setdefault(ln, []).append(body)
    total = 0
    for ln, bodies in by_line.items():
        persian = [b for b in bodies if PERSIAN.search(b)]
        if not persian:
            continue
        source = lines[ln - 1] if ln - 1 < len(lines) else ""
        if PAIRED.search(source) or any(ENGLISH.search(b) and not PERSIAN.search(b) for b in bodies):
            continue
        total += len(persian)
    return total


def scan():
    out = subprocess.run(["git", "-C", str(ROOT), "ls-files"], capture_output=True, check=True).stdout.decode("utf-8").splitlines()
    counts = {}
    for p in product_files(out):
        f = ROOT / p
        if not f.exists():                             # a sparse checkout: read the committed blob
            text = subprocess.run(["git", "-C", str(ROOT), "show", f"HEAD:{p}"], capture_output=True).stdout.decode("utf-8-sig", errors="replace")
        else:
            text = f.read_text(encoding="utf-8-sig", errors="replace")
        c = count(text)
        if c:
            counts[p] = c
    return dict(sorted(counts.items()))


def self_test():
    cases = [
        ('return (false, "کارمند پیدا نشد.");', 1),
        ('// return (false, "کارمند");', 0),
        ('/* "کارمند" */ var x = 1;', 0),
        ('Msg("The action is not set up.", "کنش درست تنظیم نشده است.");', 0),
        ('TranslatableText.Of(("en", "Saved."), ("fa", "ذخیره شد."));', 0),
        ('["fa"] = "عنوان",', 0),
        ('Error = $"خطا در ردیف {row}";', 1),
        ('var s = @"سطر ""نقل"" قول";', 1),
        ('var c = \'"\'; var t = "متن";', 1),
        ('var raw = """\nمتن خام\n""";', 1),
        ('var a = "Code"; var b = "کد";', 1),
        ('throw new X("شماره " + id + " نامعتبر");', 2),
        ('new Status { Name = "Open", NameFa = "باز" },', 0),
        ('if (titleFa == "عنوان") x();', 1),
    ]
    bad = [(src, want, count(src)) for src, want in cases if count(src) != want]
    for src, want, got in bad:
        print(f"SELF-TEST FAIL: {src!r}: expected {want}, got {got}")
    print(f"g3 self-test: {len(cases) - len(bad)}/{len(cases)} passed")
    return 1 if bad else 0


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--update", action="store_true")
    ap.add_argument("--report", action="store_true")
    ap.add_argument("--self-test", action="store_true")
    args = ap.parse_args()
    if args.self_test:
        return self_test()
    current = scan()
    if args.report:
        for p, c in sorted(current.items(), key=lambda kv: -kv[1]):
            print(f"{c:5} {p}")
        print(f"{sum(current.values())} Persian-only literals in {len(current)} files")
        return 0
    baseline = json.loads(BASELINE.read_text(encoding="utf-8")) if BASELINE.exists() else {}
    over = {p: (c, baseline.get(p, 0)) for p, c in current.items() if c > baseline.get(p, 0)}
    if args.update:
        if over and baseline:
            for p, (c, b) in over.items():
                print(f"G3: {p}: {c} > baseline {b}; --update never raises a count: write these texts in fa and en first")
            return 1
        BASELINE.write_text(json.dumps(current, ensure_ascii=False, indent=1) + "\n", encoding="utf-8", newline="\n")
        print(f"g3 baseline: {sum(current.values())} literals in {len(current)} files (was {sum(baseline.values())})")
        return 0
    for p, (c, b) in over.items():
        print(f"G3: {p}: {c} Persian-only string literal(s), baseline {b}. Write user texts as TranslatableText.Of((\"en\", ...), (\"fa\", ...)) "
              f"(guideline 10 section 7a).")
    lower = sum(1 for p, b in baseline.items() if current.get(p, 0) < b)
    print(f"g3 literals: {sum(current.values())} (baseline {sum(baseline.values())}); {len(over)} file(s) over"
          + (f"; {lower} file(s) below the baseline: run --update to lower it" if lower else ""))
    return 1 if over else 0


if __name__ == "__main__":
    sys.exit(main())
