"""Less code, efficient, simple (owner 2026-12-24, guideline 10 section 0.2d): what a script can see of it in the product C#.

  simple.py PATH ...                        what is not simple in these files, with the method and the line
  simple.py --check --base SHA --head SHA   red: a new file that is not simple, or a change that leaves the edited code less simple in sum
  simple.py --summary                       the numbers of the whole product
  simple.py --self-test

The sum decides, not one file: an engine may take a line more when the same change removes more elsewhere. Packing code onto long lines does not help: a packed line counts.
"""
from __future__ import annotations

import argparse
import re
import subprocess
import sys
from collections import Counter, defaultdict
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import module_code as mc  # noqa: E402

METHOD, FILE, DEPTH, COPY, PACKED = 60, 400, 5, 8, 240
SOFT = {"packed", "db-in-loop"}   # a person decides: a loop over batches is right
WORDS = {"long-method": f"lines of methods beyond {METHOD}", "long-file": f"lines of the file beyond {FILE}", "deep": f"methods nested deeper than {DEPTH} blocks",
         "copy": f"lines repeated in blocks of {COPY} or more", "db-in-loop": "database calls inside a loop", "packed": f"lines longer than {PACKED} characters"}
TEXT = re.compile(r'//[^\n]*|/\*.*?\*/|\$*"""+.*?"""+|(?:\$@|@\$|@)"(?:[^"]|"")*"|\$?"(?:\\.|[^"\\\n])*"|\'(?:\\.|[^\'\\\n])\'', re.S)
HEAD = re.compile(r"^\s*(?:(?:public|private|protected|internal|static|async|override|virtual|sealed|partial|new)\s+)+[\w<>\[\],.?() ]+?\s+?(\w+)\s*(?:<[^>()]*>)?\s*\(")
TYPE = re.compile(r"\b(class|record|struct|interface|enum|namespace)\b")
LOOP = re.compile(r"\b(foreach|for|while)\s*\(")
QUERY = re.compile(r"\bawait\b.*\.(ToListAsync|ToArrayAsync|ToDictionaryAsync|FirstOrDefaultAsync|FirstAsync|SingleOrDefaultAsync|SingleAsync|AnyAsync|CountAsync|FindAsync|SaveChangesAsync|ExecuteUpdateAsync|ExecuteDeleteAsync)\(")


def bare(text: str) -> list[str]:
    """The lines without comments and texts; the line numbers stay."""
    return TEXT.sub(lambda t: ("" if t[0][0] == "/" else '""') + "\n" * t[0].count("\n"), text).split("\n")


def counts(line: str) -> bool:
    return line.strip() not in {"", "{", "}"}


def block(lines: list[str], start: int) -> tuple[int, int]:
    """(last line, deepest nesting) of the method or loop that starts at a line."""
    depth = parens = deepest = 0
    opened = False
    for i in range(start, len(lines)):
        for c in lines[i]:
            if c in "()":
                parens += 1 if c == "(" else -1
            elif c == "{":
                depth, opened = depth + 1, True
                deepest = max(deepest, depth)
            elif c == "}":
                depth -= 1
            if parens <= 0 and depth <= 0 and (c == ";" or c == "}" and opened):
                return i, deepest
    return len(lines) - 1, deepest


def findings(text: str) -> list[tuple[str, int, int, str]]:
    """(measure, amount, line, what) of one file; copies need the other files: copies()."""
    lines, out, i, looped = bare(text), [], 0, set()
    while i < len(lines):
        head = HEAD.match(lines[i])
        if head and not TYPE.search(lines[i].split("(")[0]):
            end, deepest = block(lines, i)
            n = sum(map(counts, lines[i:end + 1]))
            if n > METHOD:
                out.append(("long-method", n - METHOD, i + 1, f"{head[1]} has {n} lines"))
            if deepest > DEPTH:
                out.append(("deep", 1, i + 1, f"{head[1]} is nested {deepest} blocks deep"))
            i = end
        i += 1
    for i, line in enumerate(lines):
        if LOOP.search(line):
            looped.update(range(i, block(lines, i)[0] + 1))
    out += [("db-in-loop", 1, i + 1, "one query for all rows is faster") for i in sorted(looped) if QUERY.search(lines[i])]
    out += [("packed", 1, i + 1, f"{len(line)} characters") for i, line in enumerate(lines) if len(line) > PACKED]
    size = sum(map(counts, lines))
    return out + ([("long-file", size - FILE, 1, f"{size} lines: split it by what it does")] if size > FILE else [])


def copies(files: dict[str, str]) -> dict[str, list[int]]:
    """{path: line numbers that repeat a block of another place}. The first place, in path order, is the one to keep."""
    seen, hit = {}, defaultdict(set)
    for rel in sorted(files):
        kept = [(i + 1, re.sub(r"\s+", "", line)) for i, line in enumerate(bare(files[rel]))]
        kept = [(i, k) for i, k in kept if len(k) > 3 and not k.startswith(("using", "namespace", "["))]
        for j in range(len(kept) - COPY + 1):
            part = kept[j:j + COPY]
            if seen.setdefault(tuple(k for _, k in part), (rel, j)) != (rel, j):
                hit[rel].update(i for i, _ in part)
    return {rel: sorted(s) for rel, s in hit.items()}


def product(files: dict[str, str]) -> dict[str, str]:
    return {rel: text for rel, text in files.items() if rel.endswith(".cs") and mc.is_product(rel) and "/Migrations/" not in rel}


def measure(files: dict[str, str], wanted: set[str] | None = None) -> dict[str, dict[str, int]]:
    """{path: {measure: amount}}"""
    out: dict[str, Counter] = {}
    repeated = copies(files)
    for rel in files if wanted is None else wanted & set(files):
        c = Counter({"copy": len(repeated.get(rel, []))})
        for what, n, *_ in findings(files[rel]):
            c[what] += n
        out[rel] = +c
    return out


def show(c: dict[str, int]) -> str:
    return ", ".join(f"{n} {WORDS[k]}" for k, n in c.items()) or "simple"


def check(base: dict[str, str], head: dict[str, str], renamed: set[str] = frozenset()) -> tuple[list[str], list[str]]:
    """(red lines, notes)"""
    edited = {rel for rel in base.keys() | head.keys() if base.get(rel) != head.get(rel)}
    before, after = measure(base, edited), measure(head, edited)
    red = [f"{rel} is new and not simple: {show(after[rel])}" for rel in sorted(edited)
           if rel in head and rel not in base and rel not in renamed and set(after[rel]) - SOFT]
    notes = [f"{rel} is less simple than before: {show(after[rel] - before.get(rel, Counter()))}" for rel in sorted(edited & head.keys())
             if after[rel] - before.get(rel, Counter()) and not any(x.startswith(rel + " ") for x in red)]
    old, new = (sum(sum(c.values()) for c in m.values()) for m in (before, after))
    if new > old:
        red.append(f"the change leaves the edited code less simple: {old} to {new} in sum. Take as much out of the files you edit.")
    return red, notes


def self_test() -> int:
    def method(n: int, inner: str = "x = 1;") -> str:
        return "class A\n{\n    public void Run(int a)\n    {\n" + "".join(f"        {inner.replace('1', str(i))}\n" for i in range(n)) + "    }\n}\n"
    loop = "class A\n{\n    async Task B()\n    {\n        foreach (var x in y)\n        {\n            await db.Rows.FirstOrDefaultAsync(z);\n        }\n        await db.SaveChangesAsync();\n    }\n}\n"
    small, long = method(20), method(90)
    kinds = lambda text: {f[0] for f in findings(text)}  # noqa: E731
    red = lambda b, h, r=frozenset(): bool(check(b, h, r)[0])  # noqa: E731
    cases = {
        "a short method is simple": not findings(small),
        "a long method is found, with its name": [f[3] for f in findings(long)] == ["Run has 91 lines"],
        "a comment is no code": not findings(method(90, "// 1")),
        "a brace in a text is no block": not findings(method(20, 's = "{1";')),
        "a query in a loop is found, the one after it is not": [f[2] for f in findings(loop) if f[0] == "db-in-loop"] == [7],
        "a deep method is found": "deep" in kinds("class A\n{\n    public void Run()\n    {\n" + "if (a) {\n" * 6 + "}\n" * 6 + "    }\n}\n"),
        "a packed line is found": kinds(method(1, "x = " + "a + " * 80 + "1;")) == {"packed"},
        "a long file is found": "long-file" in kinds("class A\n{\n" + "    int x;\n" * 401 + "}\n"),
        "the second place of a block is the copy": list(copies({"a.cs": small, "b.cs": small})) == ["b.cs"],
        "a new file that is not simple is red": red({}, {"a.cs": long}),
        "a renamed file is not new": not red({"b.cs": long}, {"a.cs": long}, {"a.cs"}),
        "a change that takes more out than it adds is green": not red({"a.cs": method(70), "b.cs": method(90, "y = 1;")}, {"a.cs": method(75), "b.cs": method(20, "y = 1;")}),
        "a change that only adds is red": red({"a.cs": method(70)}, {"a.cs": method(75)}),
        "a file nobody edited does not count": not red({"a.cs": long}, {"a.cs": long, "b.cs": method(20, "y = 1;")}),
    }
    failed = [name for name, ok in cases.items() if not ok]
    print(f"simple self-test: {len(cases) - len(failed)} of {len(cases)} ok", *failed, sep="\n  ")
    return 1 if failed else 0


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("paths", nargs="*")
    ap.add_argument("--repo", default=".")
    ap.add_argument("--base")
    ap.add_argument("--head", default="HEAD")
    for flag in ("check", "summary", "self-test"):
        ap.add_argument("--" + flag, action="store_true")
    a = ap.parse_args()
    if a.self_test:
        return self_test()
    root = Path(a.repo)
    if a.paths:
        for rel in a.paths:
            for what, _, line, text in findings((root / rel).read_text(encoding="utf-8-sig")):
                print(f"{rel}:{line}: {what}: {text}")
        return 0
    head = product(mc.read_tree(root, a.head))
    if a.summary:
        total = sum((Counter(c) for c in measure(head).values()), Counter())
        print(f"{len(head)} files, {sum(sum(map(counts, bare(t))) for t in head.values())} lines; {show(total)}")
        return 0
    if not a.base:
        ap.error("--check needs --base")
    moves = subprocess.run(["git", "-C", str(root), "diff", "-M", "--diff-filter=R", "--name-only", a.base, a.head], capture_output=True, check=True).stdout.decode()
    red, notes = check(product(mc.read_tree(root, a.base)), head, set(moves.split("\n")))
    print(*(f"note: {n}" for n in notes), *(f"RED: {r}" for r in red), f"simple: {len(red)} problem(s), {len(notes)} note(s)", sep="\n")
    return 1 if red else 0


if __name__ == "__main__":
    sys.exit(main())
