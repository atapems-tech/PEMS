#!/usr/bin/env python3
"""The components of others in the product: the table with licence and decision, and the notices that ship with the program (docs/guidelines/17).

    python tools/release/notices.py            # writes both again, after a package or a library of the browser changed
    python tools/release/notices.py --check    # every direct package and every library of the browser stands in the notices

It reads the project files from PEMS.Web on, the nuspec files of the packages in the local NuGet folder (so restore first), the libraries in wwwroot/lib and
the lock file of the dashboards. A licence nobody decided about stops it. Standard library only."""
from __future__ import annotations

import argparse
import json
import os
import re
from pathlib import Path
from typing import NamedTuple
from xml.etree import ElementTree

ROOT = Path(__file__).resolve().parents[2]
LIB = ROOT / "PEMS.Web/wwwroot/lib"
NOTICES, TABLE = ROOT / "THIRD-PARTY-NOTICES.txt", ROOT / "docs/process/THIRD_PARTY_COMPONENTS.md"
PACKAGES = Path(os.environ.get("NUGET_PACKAGES") or Path.home() / ".nuget/packages")
FRAMEWORKS = ("net10.0", "net9.0", "net8.0", "net7.0", "net6.0", "net5.0", "netcoreapp3.1", "netcoreapp3.0", "netstandard2.1", "netcoreapp2.1", "netcoreapp2.0",
              "netstandard2.0", "netstandard1.6", "netstandard1.3", "netstandard1.1", "netstandard1.0", "")   # the nearest first

# Free for a company that sells its program, with the text of the licence here or in the product.
TEXTS = {name: Path(__file__).with_name("licences") / f"{name}.txt" for name in ("MIT", "ISC", "0BSD", "BSD-2-Clause", "BSD-3-Clause", "Unlicense", "WTFPL")} | {
    "Apache-2.0": LIB / "tom-select/LICENSE", "OFL-1.1": ROOT / "PEMS.Web/Definitions/Fonts/Vazirmatn-OFL.txt"}
# A package with a licence of its own: what it is, why it stays, and its files that ship with the notices.
OWN = {
    "QuestPDF": ("QuestPDF Community (MIT)", "keep; free only for a company with less than 1 million USD revenue in a year, above that it has to be bought. "
                 "Only the PDF engine uses it", ("PackageLicense.md", "ExternalDependencyLicenses/*.txt")),
    "Hangfire.Core": ("LGPL-3.0", "keep; free in a sold product: unchanged, in files of its own, with its notices", ("LICENSE.md", "NOTICES", "COPYING.LESSER", "COPYING")),
    "Hangfire.AspNetCore": ("LGPL-3.0", "keep; as Hangfire.Core", ()),
    "Hangfire.NetCore": ("LGPL-3.0", "keep; as Hangfire.Core", ()),
    "Hangfire.SqlServer": ("LGPL-3.0", "keep; as Hangfire.Core", ()),
    "Microsoft.Data.SqlClient.SNI.runtime": ("Microsoft software licence", "keep; its terms allow to hand it out with a program", ("LICENSE.txt",)),
    "Newtonsoft.Json": ("MIT", "keep; only other packages use it", ()),
}


class Part(NamedTuple):
    name: str
    version: str
    licence: str
    copyright: str
    link: str
    decision: str = "keep"


# The libraries of the browser: folder, name, where the version stands, licence, copyright, link.
BROWSER = (
    ("bootstrap", "Bootstrap", ("dist/css/bootstrap.min.css", r"Bootstrap\s+v([\d.]+)"), "MIT", "The Bootstrap Authors", "https://getbootstrap.com"),
    ("bootstrap-icons", "Bootstrap Icons", ("bootstrap-icons.min.css", r"Icons v([\d.]+)"), "MIT", "The Bootstrap Authors", "https://icons.getbootstrap.com"),
    ("d3-org-chart", "d3-org-chart", ("README.PEMS.md", r"version: \*\*([\d.]+)"), "MIT", "Copyright (c) 2019 bumbeishvili", "https://github.com/bumbeishvili/org-chart"),
    ("d3-org-chart", "D3", ("README.PEMS.md", r"`d3@([\d.]+)"), "ISC", "Copyright 2010-2023 Mike Bostock", "https://d3js.org"),
    ("d3-org-chart", "d3-flextree", ("README.PEMS.md", r"d3-flextree@([\d.]+)"), "WTFPL", "Chris Maloney", "https://github.com/klortho/d3-flextree"),
    ("jalalidatepicker", "JalaliDatePicker", ("README.txt", r"jalalidatepicker ([\d.]+)"), "MIT", "Copyright (c) 2021 majid hooshiyar",
     "https://github.com/majidh1/JalaliDatePicker"),
    ("jquery", "jQuery", ("dist/jquery.min.js", r"jQuery v([\d.]+)"), "MIT", "OpenJS Foundation and other contributors", "https://jquery.com"),
    ("jquery-validation", "jQuery Validation", ("dist/jquery.validate.min.js", r"v([\d.]+)"), "MIT", "Copyright Jörn Zaefferer", "https://jqueryvalidation.org"),
    ("jquery-validation-unobtrusive", "jQuery Unobtrusive Validation", ("dist/jquery.validate.unobtrusive.js", r"@version v?([\d.]+)"), "MIT",
     "Copyright (c) .NET Foundation and Contributors", "https://github.com/aspnet/jquery-validation-unobtrusive"),
    ("quill", "Quill", ("quill.min.js", r"Editor v([\d.]+)"), "BSD-3-Clause", "Copyright (c) 2014, Jason Chen; Copyright (c) 2013, salesforce.com", "https://quilljs.com"),
    ("signalr", "SignalR for JavaScript", ("", r"signalr-([\d.]+)\.min"), "MIT", "Copyright (c) .NET Foundation and Contributors", "https://github.com/dotnet/aspnetcore"),
    ("tom-select", "Tom Select", ("tom-select.complete.min.js", r"Select v([\d.]+)"), "Apache-2.0", "Tom Select contributors", "https://tom-select.js.org"),
)
BESIDE = (   # what comes inside a package or as source, without a package of its own
    Part(".NET and ASP.NET Core", "10", "MIT", "Copyright (c) .NET Foundation and Contributors", "https://dotnet.microsoft.com"),
    Part("Bklit UI, chart components", "", "MIT", "Bklit UI contributors", "https://github.com/bklit/bklit-ui", "keep; only the charts are copied, which are MIT"),
    Part("visx pattern", "", "MIT", "Copyright (c) 2017-2018 Harrison Shoff", "https://github.com/airbnb/visx"),
    Part("Lato", "", "OFL-1.1", "Łukasz Dziedzic", "https://www.latofonts.com"),
    Part("Leptonica", "1.82.0", "BSD-2-Clause", "Copyright (C) 2001-2020 Leptonica", "http://www.leptonica.org"),
    Part("Tesseract OCR", "5.0", "Apache-2.0", "Tesseract OCR contributors", "https://github.com/tesseract-ocr/tesseract"),
    Part("Vazirmatn", "", "OFL-1.1", "Copyright 2015 The Vazirmatn Project Authors", "https://github.com/rastikerdar/vazirmatn"),
)


def xml(path: Path) -> ElementTree.Element:
    root = ElementTree.parse(path).getroot()
    for node in root.iter():
        node.tag = node.tag.split("}")[-1]
    return root


def number(version: str) -> list[int]:
    return [int(x) for x in re.findall(r"\d+", re.split(r"[-+]", version)[0])] + [0] * 4


def direct_packages(project: Path = ROOT / "PEMS.Web/PEMS.Web.csproj", seen: set[Path] | None = None) -> dict[str, str]:
    """The packages the projects of the program name, without those that only help to build."""
    seen = set() if seen is None else seen
    found: dict[str, str] = {}
    if project in seen:
        return found
    seen.add(project)
    root = xml(project)
    for node in root.iter("PackageReference"):
        if "all" not in (node.get("PrivateAssets") or node.findtext("PrivateAssets") or "").lower():
            found[node.get("Include")] = node.get("Version") or node.findtext("Version")
    for node in root.iter("ProjectReference"):
        for name, version in direct_packages((project.parent / node.get("Include").replace("\\", "/")).resolve(), seen).items():
            found[name] = max(found.get(name, version), version, key=number)
    return found


def nuspec(name: str, version: str) -> Path:
    return PACKAGES / name.lower() / version / f"{name.lower()}.nuspec"


def needs(name: str, version: str) -> list[tuple[str, str]]:
    """What a package needs itself, for the nearest framework."""
    every = xml(nuspec(name, version)).find(".//dependencies")
    if every is None:
        return []
    groups = {re.sub(r"^\.?(netstandard|netcoreapp|net)", r"\1", (g.get("targetFramework") or "").lower()): g for g in every.findall("group")}
    fitting = next((groups[f] for f in FRAMEWORKS if f in groups), None) if groups else every
    return [] if fitting is None else [(d.get("id"), re.sub(r"[\[\]() ]", "", d.get("version")).split(",")[0]) for d in fitting.findall("dependency")]


def packages() -> list[Part]:
    """Every package with what it needs, each once in the highest version somebody asks for; one the program names itself has that version."""
    direct = direct_packages()
    found, open_ones = {name.lower(): (name, version) for name, version in direct.items()}, [name.lower() for name in direct]
    named = set(open_ones)
    while open_ones:
        name, version = found[open_ones.pop()]
        if not nuspec(name, version).exists():
            continue
        for other, least in needs(name, version):
            key = other.lower()
            if key not in found or key not in named and number(least) > number(found[key][1]):
                found[key] = (other, least)
                open_ones.append(key)
    missing = [f"{name} {version}" for name, version in found.values() if not nuspec(name, version).exists() and not name.startswith("System.")]
    if missing:
        raise SystemExit("These packages are not in the local NuGet folder, so restore first: " + ", ".join(missing))
    return [part_of(name, version) for name, version in found.values()
            if nuspec(name, version).exists() and name not in left_out()]   # a System.* that is missing is part of .NET


def left_out() -> set[str]:
    """What comes with another package and does not ship."""
    return {r.get("Include") for r in xml(ROOT / "PEMS.Web/PEMS.Web.csproj").iter("PackageReference") if r.get("ExcludeAssets") == "all"}


def part_of(name: str, version: str) -> Part:
    said = xml(nuspec(name, version))
    licence, decision, _ = OWN.get(name, (said.findtext(".//license[@type='expression']") or "", "keep", ()))
    return Part(name, version, licence, " ".join((said.findtext(".//copyright") or said.findtext(".//authors") or "").split()), said.findtext(".//projectUrl") or "", decision)


def browser() -> list[Part]:
    """The libraries in wwwroot/lib and those built into the dashboards."""
    if unknown := {folder.name for folder in LIB.iterdir() if folder.is_dir()} - {row[0] for row in BROWSER}:
        raise SystemExit(f"Name these libraries in BROWSER (tools/release/notices.py), with their licence: {', '.join(sorted(unknown))}")
    found = []
    for folder, name, (file, pattern), licence, copyright_, link in BROWSER:
        text = (LIB / folder / file).read_text(encoding="utf-8") if file else " ".join(path.name for path in (LIB / folder).iterdir())
        if not (hit := re.search(pattern, text)):
            raise SystemExit(f"The version of {name} is not found in wwwroot/lib/{folder}/{file}.")
        found.append(Part(name, hit[1].rstrip("."), licence, copyright_, link))
    lock = json.loads((ROOT / "frontend/dashboards/package-lock.json").read_text(encoding="utf-8"))["packages"]
    built_in = {(path.split("node_modules/")[-1], said["version"]): said.get("license", "") for path, said in lock.items()
                if path and not said.get("dev") and "@types/" not in path}
    return found + [Part(name, version, licence, f"The authors of {name}", f"https://www.npmjs.com/package/{name}") for (name, version), licence in built_in.items()]


def line(part: Part) -> str:
    return " | ".join((f"{part.name} {part.version}".strip(), part.licence, part.copyright, part.link))


def texts(parts: list[Part]) -> list[tuple[str, str]]:
    """Each licence once, then what single packages and .NET say themselves."""
    used = {licence for part in parts for licence in part.licence.split(" and ")}
    found = [(name, path) for name, path in TEXTS.items() if name in used]
    for part in parts:
        for pattern in OWN.get(part.name, ("", "", ()))[2]:
            found += [(f"{part.name}: {path.name}", path) for path in sorted(nuspec(part.name, part.version).parent.glob(pattern))]
    for name in ("microsoft.netcore.app.runtime.win-x64", "microsoft.aspnetcore.app.runtime.win-x64"):
        versions = sorted((PACKAGES / name).glob("*/THIRD-PARTY-NOTICES.TXT"), key=lambda path: number(path.parent.name))
        if not versions:
            raise SystemExit(f"{name} is not in the local NuGet folder; it comes with the first publish for Windows.")
        found.append((f"{'ASP.NET Core' if 'aspnetcore' in name else '.NET'}: third-party notices", versions[-1]))
    return [(title, "\n".join(x.rstrip() for x in path.read_text(encoding="utf-8-sig", errors="replace").splitlines()).strip()) for title, path in found]


def write() -> None:
    parts = sorted((*packages(), *browser(), *BESIDE), key=lambda part: (part.name.lower(), part.version))
    known = set(TEXTS) | {licence for licence, _, _ in OWN.values()}
    if undecided := [f"{part.name} {part.version}: {part.licence or 'none'}" for part in parts if not set(part.licence.split(" and ")) <= known]:
        raise SystemExit("Nobody decided about these licences (TEXTS and OWN in tools/release/notices.py):\n  " + "\n  ".join(undecided))
    rule = "=" * 100
    NOTICES.write_text("\n".join([
        "THIRD-PARTY NOTICES", "", "PEMS contains these components of others: name and version | licence | copyright | link. The licences follow below.", "",
        *map(line, parts), *(row for title, text in texts(parts) for row in ("", rule, title, rule, "", text)), ""]), encoding="utf-8")
    TABLE.write_text("\n".join([
        "# Components of others in the product", "",
        "Written by `python tools/release/notices.py` from the packages, the libraries of the browser and the lock file of the dashboards; do not edit it by hand.",
        "The notices that ship with the program are `THIRD-PARTY-NOTICES.txt`. Programs that only build, test or issue licences are not in this list.", "",
        "| Component | Version | Licence | Decision |", "|---|---|---|---|",
        *(f"| [{part.name}]({part.link}) | {part.version} | {part.licence} | {part.decision} |" for part in parts), ""]), encoding="utf-8")
    print(f"{len(parts)} components; their notices are in {NOTICES.name}.")


def missing() -> list[str]:
    """What the notices do not name yet. It needs no packages on this computer."""
    said = {row.split(" | ")[0] for row in NOTICES.read_text(encoding="utf-8").splitlines() if row.count(" | ") == 3}
    wanted = [f"{name} {version}" for name, version in direct_packages().items() if name not in left_out()] + [f"{part.name} {part.version}" for part in browser()]
    return sorted(set(wanted) - said)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--check", action="store_true")
    if not parser.parse_args().check:
        write()
    elif left := missing():
        raise SystemExit("The notices do not name these; run python tools/release/notices.py:\n  " + "\n  ".join(left))
