#!/usr/bin/env python3
"""The migrations of a change: none that is in main or was released is changed, renamed or taken away. A correction is a new one.

    python tools/definitions/migrations.py                     # against origin/main and the tag of the last release
    python tools/definitions/migrations.py --base origin/main

Two kinds: the tables (PEMS.Migrations/Migrations/*.cs) and the definitions (PEMS.Persistence/Definitions/Migrations/*.json). Guideline 01 section 3 and 05,
"Seeds and migrations". Exit 1 when something has to be repaired. score.py --ready runs it. Standard library only."""
from __future__ import annotations

import argparse
import re
import sys

from module_versions import git, last_release

TABLES, DEFINITIONS = "PEMS.Migrations/Migrations/", "PEMS.Persistence/Definitions/Migrations/"
MIGRATION = re.compile(rf"({re.escape(TABLES)}\d{{14}}_\w+(?<!\.Designer)\.cs|{re.escape(DEFINITIONS)}\d{{14}}_[\w-]+\.json)")


def not_kept(status: str, since: str) -> list[str]:
    """What `git diff --name-status` says of migrations that are there at `since`."""
    lines = [line.split("\t", 1) for line in status.splitlines() if "\t" in line]
    return [f"{path} is in {since} and was {'taken away' if how == 'D' else 'changed'}: put it back and write a new migration."
            for how, path in lines if how in ("M", "D") and MIGRATION.fullmatch(path)]


def problems(base: str) -> list[str]:
    found = {}
    for since in filter(None, (base, last_release())):
        from_here = git("merge-base", since, "HEAD").decode().strip()
        status = git("diff", "--name-status", "--no-renames", from_here, "--", TABLES, DEFINITIONS).decode("utf-8")
        found.update({line.split(" is in ")[0]: line for line in not_kept(status, since)})
    return list(found.values())


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--base", default="origin/main")
    found = problems(parser.parse_args(argv).base)
    print("\n".join(found) or "every migration is as it was")
    return int(bool(found))


if __name__ == "__main__":
    sys.exit(main())
