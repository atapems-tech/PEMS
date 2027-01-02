#!/usr/bin/env python3
"""The list of a built program: version, parts, every file with its checksum, migrations, changes (plan/adr/0018, form 2).

    python tools/release/release_list.py <program folder>                       # writes pems-list.unsigned.json into the folder
    python tools/release/release_list.py <program folder> --symbols <folder>    # first takes out what no release holds

With --symbols the debug symbols go to that folder, what belongs to one computer or site is deleted, and a file nobody expects stops the release: a new
kind of file is added to ALLOWED here, once it is known what it is. The list is not signed here; that is done by the vendor tool, where the key is. What
reads it: PEMS.Licensing/Formats/ProductListFile.cs; both are tested with sample-list.json. Standard library only."""
from __future__ import annotations

import argparse
import hashlib
import json
import os
import re
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "definitions"))
import module_versions as modules  # noqa: E402
from changes import issues, subjects  # noqa: E402

ROOT = Path(__file__).resolve().parents[2]
UNSIGNED, SIGNED = "pems-list.unsigned.json", "pems-list.json"
SYMBOLS = re.compile(r".+\.pdb")
LEFT_OUT = re.compile("|".join((
    r"wwwroot/uploads/.*", r"(filestore|logs|App_Data)/.*",   # files of users
    r"env/(?!production\.env$).*", r"appsettings\..+\.json",                     # the settings of one site; production.env holds the defaults
    r"x86/.*")))                                              # libraries for 32 bits; the program has 64
ALLOWED = re.compile("|".join((
    r"[\w.+-]+\.dll", r"(PEMS\.Web|PEMS\.Updater|createdump)\.exe", r"web\.config", r"appsettings\.json", r"THIRD-PARTY-NOTICES\.txt",
    r"PEMS\.(Web|Updater)\.(deps|runtimeconfig|staticwebassets\.endpoints)\.json",
    r"(en|fa)/[\w.-]+\.resources\.dll", r"x64/[\w.-]+\.dll",
    r"LatoFont/[\w.-]+\.(ttf|txt)",                          # the font of the PDF engine
    r"definitions-system/(model|module)/core/[\w.-]+\.json", r"definitions-migrations/[\w.-]+\.json", r"env/production\.env",
    r"wwwroot/([\w.@-]+/)*([\w.@-]+\.(css|js|map|json|png|svg|ico|gif|jpg|webp|woff2?|ttf|txt|md)|LICENSE)(\.gz|\.br)?")))


def files_of(folder: Path) -> list[str]:
    return sorted(path.relative_to(folder).as_posix() for path in folder.rglob("*") if path.is_file() and path.name not in (UNSIGNED, SIGNED))


def tidy(folder: Path, symbols: Path) -> None:
    """The folder with what a release holds and nothing else."""
    paths = files_of(folder)
    if unknown := [p for p in paths if not any(kind.fullmatch(p) for kind in (SYMBOLS, LEFT_OUT, ALLOWED))]:
        raise SystemExit("The release stops: nobody said what these files are (ALLOWED in tools/release/release_list.py):\n  " + "\n  ".join(unknown))
    for path in paths:
        if SYMBOLS.fullmatch(path):
            (symbols / path).parent.mkdir(parents=True, exist_ok=True)
            os.replace(folder / path, symbols / path)
        elif LEFT_OUT.fullmatch(path):
            (folder / path).unlink()
    for path in sorted((p for p in folder.rglob("*") if p.is_dir()), reverse=True):
        if not any(path.iterdir()):
            path.rmdir()


def part_of(path: str, listed: dict[str, str], names: set[str]) -> str:
    """The part a file belongs to: a definition to its module, everything else to the core."""
    if not (hit := re.fullmatch(r"definitions-system/(model|module)/core/(.+)\.json", path)):
        return "core"
    module = listed.get(hit[2], hit[2].split(".")[0])
    return module if module in names else "core"


def entry(folder: Path, path: str, part: str) -> dict:
    with open(folder / path, "rb") as file:
        return {"path": path, "size": (folder / path).stat().st_size, "sha256": hashlib.file_digest(file, "sha256").hexdigest(), "part": part}


def said_of(docs: list[dict], before: list[dict] | None) -> dict[str, str]:
    """What a user notices: the sentences of the modules that went up since the last release."""
    if before is None:
        return {"en": "The first numbered version.", "fa": "نخستین نسخه‌ی شماره‌دار."}
    was, said = modules.releases(before), {"en": [], "fa": []}
    for doc in docs:
        release = doc["payload"].get("release") if doc["kind"] == "module" else None
        if release and release["version"] != was.get(doc["key"], {}).get("version"):
            for language, lines in said.items():
                lines.append(f"{doc['title'][language]} {release['version']}: {release['changes'][language]}")
    return {"en": "\n".join(said["en"]) or "Repairs of the core.", "fa": "\n".join(said["fa"]) or "رفع خطاهای هسته."}


def listed(folder: Path, product: str, docs: list[dict], before: list[dict] | None, **known) -> dict:
    """The whole list; `known` is what git and the sources say: tag, commit, buildDate, migrations, oldestOrigin and the keys of the issues."""
    releases = {name: release for name, release in modules.releases(docs).items() if release}
    of = {model: doc["key"] for doc in docs if doc["kind"] == "module" for model in (doc["payload"].get("contents") or {}).get("models") or []}
    keys = known.pop("issues")
    whole = {"form": 2, "kind": "version", "product": product, **known,
             "parts": [{"name": "core", "kind": "core", "version": product},
                       *({"name": name, "kind": "module", "version": r["version"], "fits": r["fits"]} for name, r in sorted(releases.items()))],
             "files": [entry(folder, path, part_of(path, of, {*releases})) for path in files_of(folder)],
             "changes": {**said_of(docs, before), "issues": keys}}
    return {name: value for name, value in whole.items() if value is not None}


def known_of(product: str) -> dict:
    """What git and the sources say about the commit that was built."""
    line = ("log", "-1", "--date=short-local")
    os.environ["TZ"] = "UTC"
    supported = json.loads((ROOT / "deploy/db/supported-releases.json").read_text(encoding="utf-8"))["releases"]
    numbered = [release["version"] for release in supported if "version" in release]
    migrations = {path.stem for path in (ROOT / "PEMS.Migrations/Migrations").glob("*.cs") if re.fullmatch(r"\d{14}_\w+", path.stem)}
    return {"tag": f"v{product}" if f"v{product}" in modules.git("tag", "--points-at", "HEAD").decode().split() else None,
            "commit": modules.git(*line, "--format=%H").decode().strip(), "buildDate": modules.git(*line, "--format=%cd").decode().strip(),
            "migrations": sorted(migrations), "oldestOrigin": min(numbered, key=modules.number) if numbered else None,
            "issues": issues(subjects(modules.last_release())) if modules.last_release() else []}


def write(folder: Path, content: dict) -> Path:
    (at := folder / UNSIGNED).write_text(json.dumps(content, ensure_ascii=False, indent=1) + "\n", encoding="utf-8", newline="\n")
    return at


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("folder", type=Path)
    parser.add_argument("--symbols", type=Path, help="make the folder ready for a release; the debug symbols go here")
    args = parser.parse_args()
    if not args.folder.is_dir():
        raise SystemExit(f"There is no folder {args.folder}")
    if args.symbols:
        tidy(args.folder, args.symbols)
    product, last = modules.product_version(), modules.last_release()
    content = listed(args.folder, product, modules.now(), modules.then(last) if last else None, **known_of(product))
    print(f"{write(args.folder, content)}: {product}, {len(content['files'])} files, {len(content['parts'])} parts, {len(content['migrations'])} migrations")
    return 0


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    sys.exit(main())
