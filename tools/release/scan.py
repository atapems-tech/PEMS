#!/usr/bin/env python3
"""The scan of a built program before its list is written: nothing secret and nothing of one place is handed out (docs/guidelines/17).

    python tools/release/scan.py <program folder>

It looks for private keys, the licence key of a developer, passwords and keys with a value, internal addresses, and the names of computers, accounts and our own servers, in every text
file and in the texts inside our own libraries (PEMS.*.dll). Each find is named by file, line and rule, never by its value, and stops the release. What is
right as it is stands in ACCEPTED, with its reason. What a release does not hold (LEFT_OUT in shipped_content.py, SYMBOLS in release_list.py) is not read. When the free tool
gitleaks is installed, its finds are added. Standard library only."""
from __future__ import annotations

import argparse
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from release_list import LEFT_OUT, SYMBOLS, files_of  # noqa: E402

ROOT = Path(__file__).resolve().parents[2]
TEXT = {".json", ".config", ".xml", ".txt", ".md", ".js", ".css", ".map", ".svg", ".html", ".env", ".yml", ".ini"}
SETTINGS = {".json", ".config", ".xml", ".txt", ".env", ".yml", ".ini"}   # in a script, password = value is code and no secret
OWN = re.compile(r"PEMS\.[\w.]*dll")
RULES = {
    "private key": re.compile(r"-----BEGIN [A-Z ]*PRIVATE KEY-----"),
    "key of a service": re.compile(r"\b(AKIA[0-9A-Z]{16}|gh[pousr]_[A-Za-z0-9]{36,}|github_pat_\w{40,}|xox[abprs]-[\w-]{10,}|AIza[\w-]{35}|sk-[\w-]{32,})"),
    "password": re.compile(r"(?i)\b(password|pwd)[ \t]*=[ \t]*[^;\"'\s<>{$*][^;\"'\s]{2,}"),
    "secret with a value": re.compile(r'(?i)"[a-z_:]*(password|secret|api_?key|access_?token)"\s*:\s*"(?!field:)[^"{]{6,}"'),   # field:… names a field
    "internal address": re.compile(r"(?<![\w.-])(?<!Version=)(?<!Version\": \")(?!10\.0\.\d{1,3}\.0(?![\w./]))(10(\.\d{1,3}){3}|192\.168(\.\d{1,3}){2}|172\.(1[6-9]|2\d|3[01])(\.\d{1,3}){2})(?![\w.-])"),
    "folder of an account": re.compile(r"(?i)\b[a-z]:[\\/]+users[\\/]+(?!public\b)\w|(?<![\w.])/(home|Users)/\w+/"),
    "development key": re.compile(r'development-keys\.json|(?i:"key_?id")\s*:\s*"dev-'),
    "local SQL Server": re.compile(r"(?i)\\(SQLEXPRESS|MSSQL\w*)\b|\(localdb\)"),
}
ONLY_SETTINGS = {"password", "secret with a value"}
ACCEPTED: dict[tuple[str, str], str] = {}   # (rule, file as a pattern): why it is right
STRINGS = re.compile(rb"(?:[\x20-\x7e]\x00){6,}|[\x20-\x7e]{6,}")   # the texts inside a library


def names_here() -> list[str]:
    """This computer, this account and the servers the settings in env/ name. They are read, so that no name has to stand in this file."""
    found = {os.environ.get(name, "") for name in ("COMPUTERNAME", "HOSTNAME", "USERNAME", "USER")} - {"runner", "runneradmin", "root", "administrator", "user"}
    for file in (ROOT / "env").glob("*.env"):
        if not file.name.endswith(".secrets.env"):
            for line in file.read_text(encoding="utf-8").splitlines():
                if not line.startswith("#"):
                    found.update(re.findall(r"(?:https?://|(?<=[=;]))((?:[\w-]+\.)+(?!invalid\b|local\b|json\b|log\b)[a-z]{2,})\b", line))
    return sorted(name for name in found if len(name) > 4)


def text_of(path: Path) -> str:
    """A text file, or the texts inside a library, each in a line of its own."""
    data = path.read_bytes()
    if path.suffix.lower() == ".dll":
        return "\n".join(hit[0].replace(b"\x00", b"").decode("ascii") for hit in STRINGS.finditer(data))
    return data.decode("utf-8", errors="replace")


def finds(folder: Path, names: list[str]) -> list[tuple[str, int, str]]:
    """File, line and rule of each find; the value is left out on purpose."""
    rules = dict(RULES)
    if names:
        rules["name of a computer, account or server"] = re.compile(r"(?i)(?<![\w-])(" + "|".join(map(re.escape, names)) + r")(?![\w-])")
    found = []
    for path in files_of(folder):
        kind = Path(path).suffix.lower()
        if LEFT_OUT.fullmatch(path) or SYMBOLS.fullmatch(path) or kind not in TEXT and not OWN.fullmatch(path):
            continue
        fitting = [(name, rule) for name, rule in rules.items() if name not in ONLY_SETTINGS or kind in SETTINGS or kind == ".dll"]
        text = text_of(folder / path)
        found += sorted({(path, text.count("\n", 0, hit.start()) + 1, name) for name, rule in fitting for hit in rule.finditer(text)})
    return found


def gitleaks(folder: Path) -> list[tuple[str, int, str]]:
    """The finds of gitleaks, when it is installed."""
    if not shutil.which("gitleaks"):
        return []
    with tempfile.TemporaryDirectory() as place:
        report = Path(place) / "report.json"
        run = subprocess.run(["gitleaks", "detect", "--no-git", "--redact", "--no-banner", "--exit-code", "0", "--report-format", "json",
                              "--report-path", str(report), "--source", str(folder)], capture_output=True, text=True)
        if run.returncode or not report.exists():
            raise SystemExit("gitleaks is installed but did not run to its end: " + run.stderr[-300:])
        return [(os.path.relpath(hit["File"], folder).replace("\\", "/") if os.path.isabs(hit["File"]) else hit["File"].replace("\\", "/"),
                 hit["StartLine"], "gitleaks " + hit["RuleID"]) for hit in json.loads(report.read_text(encoding="utf-8") or "[]")]


def open_finds(found: list[tuple[str, int, str]]) -> list[tuple[str, int, str]]:
    return [(path, line, rule) for path, line, rule in found if not any(rule == of and re.fullmatch(file, path) for of, file in ACCEPTED)]


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("folder", type=Path)
    folder = parser.parse_args().folder
    if left := open_finds(finds(folder, names_here()) + gitleaks(folder)):
        print(f"{len(left)} finds stop the release. Take the value out of the source, or say in ACCEPTED (tools/release/scan.py) why it is right:")
        print("\n".join(f"  {path}:{line}  {rule}" for path, line, rule in left[:200]))
        raise SystemExit(1)
    print(f"The scan found nothing that may not be handed out{'' if shutil.which('gitleaks') else ' (gitleaks is not installed; own rules only)'}.")
