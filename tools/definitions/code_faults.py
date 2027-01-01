#!/usr/bin/env python3
"""Classes of faults in the engines and components, found by the text of the code. Like faults.py: a hit without a reason in ACCEPTED answers 1 with
--check, and so does a reason nothing needs any more.

    python tools/definitions/code_faults.py             # the count of each class, then the hits
    python tools/definitions/code_faults.py --check

A hit is told as `<file> <method, or the line of the text>: <what>`. Standard library only."""
from __future__ import annotations

import argparse
import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
PROJECTS = ("PEMS.Web", "PEMS.UI", "PEMS.UI.Abstractions", "PEMS.Application", "PEMS.Infrastructure", "PEMS.Persistence", "PEMS.Domain", "PEMS.Shared")
NOT_OURS = re.compile(r"/(Migrations|lib|dist|islands|Manifest)/|\.min\.")
METHOD = re.compile(r"(?m)^[ \t]+(?:(?:public|private|internal|protected|static|async|override|sealed|virtual)\s+)+[\w<>\[\]?,. ()]+?\s(\w+)(?:<\w+>)?"
    r"(\([^;{}=]*?\))\s*(=>|\{)")
WHOLE = re.compile(r"return \((\w+)(?:\.Cast<object>\(\)\.ToList\(\))?, \1\.Count\);")
BROAD = r"(?:System\.)?(?:Exception|(?:[\w.]+\.)?DbException|SqlException|DbUpdateException|HttpRequestException|IOException)"
CATCH = re.compile(rf"catch\s*(?:\({BROAD}(?: (\w+))?\)\s*(?:when\s*\(((?:[^()]|\([^()]*\))*)\)\s*)?)?\{{")
TOLD = re.compile(r"[Ll]og|throw|Told")
REFUSED = re.compile(r"Refus|InUse|inUse")   # enough for what the database refuses
SAME = 64   # letters of a body below which two methods may look alike


def files() -> dict[str, str]:
    names = subprocess.run(["git", "ls-files", *PROJECTS], cwd=ROOT, capture_output=True, text=True, check=True).stdout.split("\n")
    return {n: (ROOT / n).read_text(encoding="utf-8-sig") for n in names
        if n.endswith((".cs", ".razor", ".cshtml", ".js")) and not NOT_OURS.search(n) and (ROOT / n).exists()}


def body(text: str, start: int) -> str:
    """What stands between the brace before `start` and the one that closes it."""
    depth, at = 1, start
    while at < len(text) and depth:
        depth += {"{": 1, "}": -1}.get(text[at], 0)
        at += 1
    return text[start:at - 1]


def value(text: str, start: int) -> str:
    """The expression of a method written with an arrow, up to its semicolon."""
    depth, at = 0, start
    while at < len(text) and (text[at] != ";" or depth):
        depth += (text[at] in "({[") - (text[at] in ")}]")
        at += 1
    return text[start:at]


def around(text: str, at: int) -> str:
    """The method a place stands in."""
    return next((m[1] for m in reversed(list(METHOD.finditer(text, 0, at)))), str(text.count("\n", 0, at) + 1))


def whole_lists(code: dict[str, str]):
    """a. A source answers every page with all its rows: page 2 shows the first rows again, and the sort and filter of the list do nothing."""
    for name, text in code.items():
        for m in WHOLE.finditer(text) if "GridDataRequest" in text else ():
            yield f"{name} {around(text, m.start())}", "gives all rows for every page"


def failures_not_told(code: dict[str, str]):
    """b. A failure of any kind is caught, and neither the log nor the user is told."""
    for name, text in code.items():
        for m in CATCH.finditer(text) if name.endswith(".cs") else ():
            said = body(text, m.end())
            if m[2] and "is not" not in m[2]:   # one known failure, not any
                continue
            of_the_database = re.match(r"catch\s*\([\w.]*(Db|Sql)", m[0])
            if not TOLD.search(said) and not (of_the_database and REFUSED.search(said)) and not (m[1] and re.search(rf"\b{m[1]}\b", said)):
                yield f"{name} {around(text, m.start())}", "catches a failure and tells nobody"


def methods_twice(code: dict[str, str]):
    """c. The same method stands in two places, whatever its name and the names of its parameters."""
    seen: dict[str, list[str]] = {}
    for name, text in code.items():
        for m in METHOD.finditer(text) if name.endswith((".cs", ".razor")) else ():
            said = re.sub(r"//[^\n]*", "", value(text, m.end()) if m[3] == "=>" else body(text, m.end()))
            for n, parameter in enumerate(re.findall(r"(\w+)\s*(?:=[^,)]*)?(?=[,)])", m[2])):
                said = re.sub(rf"\b{parameter}\b", f"p{n}", said)
            if len(said := re.sub(r"\s", "", said)) >= SAME:
                seen.setdefault(said, []).append(f"{name} {m[1]}")
    for places in seen.values():
        if len(places) > 1:
            yield places[0], "is the same as " + ", ".join(places[1:])


def buttons_without_a_name(code: dict[str, str]):
    """d. A button that closes has only a picture, so it is read out as "button"."""
    for name, text in code.items():
        for m in re.finditer(r"""<(?:button|pems-button)\b[^>]*btn-close[^>]*>""", text):
            if "aria-label" not in m[0]:
                yield f"{name} {text.count(chr(10), 0, m.start()) + 1}", "closes without a name"


def arrows_one_way(code: dict[str, str]):
    """e. An arrow written into a text points backwards on a page read from right to left."""
    for name, text in code.items():
        for n, line in enumerate(text.splitlines(), 1):
            said = re.sub(r"(//|@\*|<!--|/\*|^\s*\*).*", "", line)
            if re.search("[→←]", said) and "IsRightToLeft" not in said and "isRtl" not in said:
                yield f"{name} {n}", f"'{line.strip()[:70]}'"


def titles_in_one_language(code: dict[str, str]):
    """f. The title of one language is taken for every reader."""
    for name, text in code.items():
        for n, line in enumerate(text.splitlines(), 1):
            if len(languages := set(re.findall(r"""\b(?:Title|Named)\("(en|fa)"\)""", line))) == 1:
                yield f"{name} {n}", f"takes the title in '{languages.pop()}' only"


def scripts_too_early(code: dict[str, str]):
    """A page is written before the shared helpers of the layout: its script waits with `defer`, or stands in a section of scripts."""
    uses = {Path(name).name for name, text in code.items() if name.endswith(".js") and re.search(r"\bPems[A-Z]\w+\.", text)}
    for name, text in code.items():
        if not name.endswith((".cshtml", ".cs", ".razor")) or name.endswith("Layout.cshtml"):
            continue
        later = [(s.end(), s.end() + len(body(text, s.end()))) for s in re.finditer(r"@section \w*Scripts\s*\{", text)]
        for tag in re.finditer(r"<script\b[^>]*?/([\w.-]+\.js)[^>]*>", text):
            if tag[1] in uses and not re.search(r"\b(defer|async|module)\b", tag[0]) and not any(a <= tag.start() < b for a, b in later):
                yield f"{Path(name).name} {tag[1]}", "is loaded before the helpers it uses: defer"


def files_read_at_run_time(code: dict[str, str]):
    """The definition files are seeds: only the installer reads them, the program reads the database."""
    for name, text in code.items():
        for n, line in enumerate(text.splitlines(), 1):
            if Path(name).name not in INSTALLER and re.search(r"\b(ShippedDefinitionFiles\.(?!Parts\()|new FileDefinitionStore\(|SystemDefinitionSeeder\.FolderName|definitions-system)", line):
                yield f"{Path(name).name} {n}", "reads the seed files past the database"


INSTALLER = {"ShippedDefinitionFiles.cs", "FileDefinitionStore.cs", "SystemDefinitionSeeder.cs", "InstallParts.cs"}
CLASSES = {
    "a": ("a source without pages", whole_lists), "b": ("a failure nobody is told", failures_not_told), "c": ("the same method twice", methods_twice),
    "d": ("a button without a name", buttons_without_a_name), "e": ("an arrow that points one way", arrows_one_way),
    "f": ("a title in one language", titles_in_one_language), "g": ("a script that comes too early", scripts_too_early),
    "h": ("a seed file read past the database", files_read_at_run_time),
}
ACCEPTED: dict[tuple[str, str], list[str]] = {
    ("a", "a short list of one person or one record, shown whole"): [
        "GridViewActions.cs QueryAsync", "ModelViewProvider.cs AttachmentsAsync", "ModelViewProvider.cs PreviewAsync", "ModelWorkflowProvider.cs QueryAsync"],
    ("a", "the best hits up to a limit, for a box that suggests"): ["MatchedRows.cs QueryAsync", "RowsUnionProvider.cs QueryAsync"],
    ("a", "a few made-up rows for the preview of the editor"): ["SampleData.cs QueryAsync"],
    ("b", "the answer itself says it: not healthy, not reachable, not connected"): ["StartDatabase.cs MapPemsHealth", "DatabaseUpdateService.cs 57"],
    ("b", "an unknown answer counts as yes, so the statement itself reports its error"): ["ModelSchema.cs CanCreateSchemaAsync", "ModelSchema.cs MayAlterAsync"],
    ("b", "the caller refuses, as for a token or a row someone else took first"): ["BreakGlassService.cs ConsumeOnce", "DefinitionService.Versions.cs SaveAsync"],
    ("b", "the work is done; only a hint beside it is left out"): [
        "CommandLineMalwareScanner.cs 47", "FormOpenTargets.cs 20", "DefinitionPackages.cs OpenChangeSetAsync"],
    ("b", "the scanner writes its failure into the log, and the upload is refused"): ["UploadGuard.cs Accept"],
    ("c", "two kinds of rows without a common base, two lines each"): ["DefinitionService.Versions.cs Touch"],
    ("c", "each drops the work it holds itself, of another kind"): ["ActionAfterCommit.cs Discard"],
    ("c", "each asks the gate of its own class"): ["FlowSteps.cs MayAsync"],
    ("d", "pems-upload.js names it when it opens the preview"): ["PemsScriptTemplates.razor 249"],
}


def hits(code: dict[str, str], letters=CLASSES) -> dict[str, list[tuple[str, str]]]:
    return {c: sorted(set(CLASSES[c][1](code))) for c in letters}


def reason(letter: str, at: str) -> str | None:
    return next((why for (c, why), places in ACCEPTED.items() if c == letter and any(at.endswith(p) for p in places)), None)


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    parser.add_argument("--check", action="store_true", help="answer 1 when a hit has no reason or a reason has no hit")
    args = parser.parse_args(argv)
    found = hits(files())
    left = {c: [(at, what) for at, what in of if reason(c, at) is None] for c, of in found.items()}
    for c, of in found.items():
        print(f"{c} {len(left[c]):4}  {CLASSES[c][0]}" + (f" ({len(of) - len(left[c])} accepted)" if len(of) > len(left[c]) else ""))
    gone = [f"{c}: {p}" for (c, _), places in ACCEPTED.items() for p in places if not any(at.endswith(p) for at, _ in found[c])]
    print("", *(f"{c} {at}: {what}" for c, of in left.items() for at, what in of), *(f"accepted, but not found any more: {g}" for g in gone), sep="\n")
    return int(args.check and bool(any(left.values()) or gone))


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    sys.exit(main())
