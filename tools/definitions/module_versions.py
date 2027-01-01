#!/usr/bin/env python3
"""The version of every module, and the modules that changed since the last release without a higher one.

    python tools/definitions/module_versions.py                 # the modules with their versions, and what has to go up
    python tools/definitions/module_versions.py --since v2027.1.0

A module goes up once for each release (docs/guidelines/17): `release` in PEMS.Persistence/Definitions/System/module/core/<module>.json. A module changed when
its own file or one of its models says something else than at the tag of the last release; before the first release nothing has to go up. Exit 1 when a
version is missing, wrong or not raised. score.py --ready runs it. Standard library only."""
from __future__ import annotations

import argparse
import io
import json
import re
import subprocess
import sys
import tarfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SHIPPED = "PEMS.Persistence/Definitions/System"
NUMBER = re.compile(r"(0|[1-9]\d{0,8})\.(0|[1-9]\d{0,8})\.(0|[1-9]\d{0,8})")


def number(text) -> tuple[int, ...] | None:
    """A version as three numbers, or None."""
    hit = NUMBER.fullmatch(text) if isinstance(text, str) else None
    return tuple(map(int, hit.groups())) if hit else None


def product_version() -> str:
    return re.search(r"<Version>([^<]+)</Version>", (ROOT / "Directory.Build.props").read_text(encoding="utf-8")).group(1).strip()


def git(*args: str) -> bytes:
    return subprocess.run(["git", *args], cwd=ROOT, capture_output=True, check=True).stdout


def last_release(at: str = "HEAD^") -> str | None:
    """The tag of the newest release before this commit; the tag of the commit itself is the release that is being made."""
    found = subprocess.run(["git", "describe", "--tags", "--abbrev=0", "--match", "v[0-9]*", at], cwd=ROOT, capture_output=True, text=True)
    return found.stdout.strip() if found.returncode == 0 else None


def now() -> list[dict]:
    return [json.loads(path.read_text(encoding="utf-8-sig")) for path in sorted((ROOT / SHIPPED).glob("mod*/core/*.json"))]


def then(ref: str) -> list[dict]:
    """The definitions as they were at a commit or tag."""
    with tarfile.open(fileobj=io.BytesIO(git("archive", ref, SHIPPED))) as files:
        return [json.loads(files.extractfile(entry).read().decode("utf-8-sig")) for entry in files if entry.isfile() and entry.name.endswith(".json")]


def releases(docs: list[dict]) -> dict[str, dict]:
    """What each module says in `release`."""
    return {doc["key"]: doc["payload"].get("release") or {} for doc in docs if doc["kind"] == "module"}


def contents(docs: list[dict]) -> dict[str, dict]:
    """What belongs to each module: its own definition without the release, and its models."""
    listed = {model: doc["key"] for doc in docs if doc["kind"] == "module" for model in (doc["payload"].get("contents") or {}).get("models") or []}
    held: dict[str, dict] = {}
    for doc in docs:
        mine = {**doc, "payload": {name: part for name, part in doc["payload"].items() if doc["kind"] != "module" or name != "release"}}
        module = doc["key"] if doc["kind"] == "module" else listed.get(doc["key"], doc["key"].split(".")[0])
        held.setdefault(module, {})[doc["kind"], doc["key"]] = mine
    return held


def wrong(name: str, release: dict, product: str) -> str | None:
    """What is not right in the release of one module."""
    fits, changes = release.get("fits") or {}, release.get("changes") or {}
    first, last = number(fits.get("from")), number(fits.get("to")) if "to" in fits else number(product)
    if not number(release.get("version")):
        return f"{name}: release.version is three numbers, as 1.0.0"
    if not first or not last or not first <= number(product) <= last:
        return f"{name} {release['version']}: release.fits does not hold the version of the product ({product})"
    if not all(isinstance(changes.get(language), str) and changes[language].strip() for language in ("fa", "en")):
        return f"{name} {release['version']}: release.changes says in fa and en what is new"
    return None


def problems(before: list[dict] | None, after: list[dict], product: str) -> list[str]:
    """What has to be repaired before the next release; `before` is None when there was none yet."""
    said = releases(after)
    found = [p for name, release in said.items() if (p := wrong(name, release, product))]
    if before is None or found:
        return found
    was, old, new = releases(before), contents(before), contents(after)
    for name, release in said.items():
        last = number(was.get(name, {}).get("version"))
        if last is None or old.get(name) == new.get(name) and release == was[name]:
            continue
        if number(release["version"]) <= last:
            found.append(f"{name}: changed since {was[name]['version']} was released, and its version is still {release['version']}")
        elif release["changes"] == was[name].get("changes"):
            found.append(f"{name} {release['version']}: release.changes still says what was new in {was[name]['version']}")
    return found


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--since", help="the tag of the last release; left out, the newest v* tag before this commit")
    tag = (args := parser.parse_args()).since or last_release()
    after = now()
    found = problems(then(tag) if tag else None, after, product_version())
    for name, release in sorted(releases(after).items()):
        print(f"{name:20} {release.get('version', '-')}")
    print(*(f"REPAIR {line}" for line in found), sep="\n", end="\n" if found else "")
    against = f"compared with {tag}" if tag else "no release yet to compare with"
    print(f"{len(found)} to repair" if found else f"every module is right; {against}")
    return int(bool(found))


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    sys.exit(main())
