#!/usr/bin/env python3
"""The list of changes of a release: the subjects of the commits since the last one, grouped by issue (docs/guidelines/17).

    python tools/release/changes.py                  # since the newest v* tag before this commit; everything when there is none
    python tools/release/changes.py --since v2027.1.0

Nobody writes the list by hand: a subject says what a user or developer notices. Standard library only."""
from __future__ import annotations

import argparse
import re
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "definitions"))
from module_versions import git, last_release, product_version  # noqa: E402

KEY = re.compile(r"SCRUM-\d+")
SUBJECT = re.compile(r"^((?:SCRUM-\d+[\s,]*)+):\s*(.+?)(?:\s*\((?:#\d+|[a-z]+)\))*$")   # the name and the number of the pull request say nothing to a reader


def subjects(since: str | None, until: str = "HEAD") -> list[str]:
    """The subjects from the oldest to the newest, without the merges."""
    return git("log", "--reverse", "--no-merges", "--format=%s", f"{since}..{until}" if since else until).decode("utf-8").splitlines()


def by_issue(lines: list[str]) -> dict[str, list[str]]:
    """The sentences of each issue, each once, the issues by their number. A commit with several keys stands under its first one."""
    found: dict[str, list[str]] = {}
    for line in lines:
        if hit := SUBJECT.match(line):
            said = found.setdefault(KEY.search(hit[1])[0], [])
            if (sentence := hit[2][0].upper() + hit[2][1:]) not in said:
                said.append(sentence)
    return dict(sorted(found.items(), key=lambda pair: int(pair[0].split("-")[1])))


def issues(lines: list[str]) -> list[str]:
    """Every key the subjects name."""
    return sorted({key for line in lines if (hit := SUBJECT.match(line)) for key in KEY.findall(hit[1])}, key=lambda key: int(key.split("-")[1]))


def text(version: str, lines: list[str]) -> str:
    return "\n".join([f"## {version}", "", *(f"- {key}: {'; '.join(said)}" for key, said in by_issue(lines).items())]) + "\n"


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--since", help="the tag of the last release")
    print(text(product_version(), subjects(parser.parse_args().since or last_release())), end="")
