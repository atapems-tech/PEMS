#!/usr/bin/env python3
"""The rules of the Docker kit a client gets (docs/deployment/DOCKER_INSTALL.md), read from the files; nothing is run.

    python tools/release/docker_rules.py

The program runs without root, changes nothing but its data folders, is reached only through the proxy, and can be asked whether it is well; every image
has a fixed version; no password stands in a file of the repository. The compose files of a developer and of the VM keep the rules of SHARED.
Standard library only, so the files are read line by line: a service two spaces in, its parts four."""
from __future__ import annotations

import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
KIT = "deploy/docker/production"
SHARED = ("docker-compose.yml", "deploy/docker/compose.pems-web.yml")
PROGRAM = "pems-web"
SECRET = r"\w*(?:PASSWORD|SECRET|TOKEN|PRIVATE_?KEY)\w*"

ON_THE_HOST = {"privileged": r"privileged: *[\"']?true", "network of the host": r"network_mode: *[\"']?host", "processes of the host": r"pid: *[\"']?host",
               "Docker itself": r"docker\.sock"}
# the part of the service that must be there, and what it says
OF_THE_PROGRAM = {
    "not root": ("user", r"^\s*[\"']?(?!0\b|root\b)\w"), "read only": ("read_only", r"^\s*true\b"), "no rights of root": ("cap_drop", r"\bALL\b"),
    "no new rights": ("security_opt", r"no-new-privileges:true"), "a place for small files": ("tmpfs", r"[-\[] *[\"']?/tmp\b"),
    "data outside the container": ("volumes", r"target: /data\s"), "backups outside the container": ("volumes", r"target: /data/backups\s"),
    "the machine of the licence": ("volumes", r"target: /host/etc/machine-id\s+read_only: true"),
}


def parts(text: str, indent: int = 0) -> dict[str, str]:
    """Each key this far in, with everything that stands below it; comments are left out."""
    found: dict[str, str] = {}
    key = None
    for line in text.splitlines():
        if not line.strip() or line.lstrip().startswith("#"):
            continue
        if start := re.match(rf" {{{indent}}}([\w.-]+):(.*)$", line):
            key = start[1]
            found[key] = start[2] + "\n"
        elif key:
            found[key] += line + "\n"
    return found


def shared_finds(compose: str) -> list[str]:
    """What holds for every compose file of the repository."""
    finds = []
    for name, service in parts(parts(compose).get("services", ""), 2).items():
        finds += [f"{name}: is given {what}" for what, sign in ON_THE_HOST.items() if re.search(sign, service)]
        finds += [f"{name}: port {port} is open to the network" for port in re.findall(r"- *[\"']?([^\"'\s]+)", parts(service, 4).get("ports", ""))
                  if not port.startswith("127.0.0.1:")]
        finds += [f"{name}: {key} has its value, or one in reserve, in the file"
                  for key, value in re.findall(rf"(?im)^\s*-? *({SECRET}) *[:=] *(.+)$", parts(service, 4).get("environment", ""))
                  if not re.match(r"[\"']?\$\{\w+:\?", value)]
    return finds + ["a connection string with its password"] * bool(re.search(r"(?i)\b(password|pwd)\s*=\s*[^;\s\"'$<]", compose))


def compose_finds(compose: str) -> list[str]:
    """What holds for the kit of a client as well."""
    services = parts(parts(compose).get("services", ""), 2)
    finds = shared_finds(compose)
    for name, service in services.items():
        its = parts(service, 4)
        image = its.get("image", "").strip().strip("\"'")
        if not re.match(r"\$\{\w+:\?", image) and (not re.search(r":[\w.-]*\d[\w.-]*$|@sha256:", image) or "latest" in image):
            finds.append(f"{name}: the image {image or '(none)'} has no fixed version")
        if its.get("restart", "").split("#")[0].strip() not in ("unless-stopped", "always"):
            finds.append(f"{name}: does not start again by itself")
        if name != PROGRAM and "healthcheck" not in its:   # the program has its own in the Dockerfile
            finds.append(f"{name}: has no health check")
    program = parts(services.get(PROGRAM, ""), 4)
    return finds + [f"{PROGRAM}: {what} is missing" for what, (part, sign) in OF_THE_PROGRAM.items() if not re.search(sign, program.get(part, ""))]


def image_finds(dockerfile: str) -> list[str]:
    """The last stage is what a client gets; a secret stays in any stage."""
    lines = [line for line in re.sub(r"\\\r?\n", " ", dockerfile).splitlines() if line.strip() and not line.lstrip().startswith("#")]
    last = lines[max(i for i, line in enumerate(lines) if line.startswith("FROM ")):]
    users = [line.split()[1] for line in last if line.startswith("USER ")]
    finds = [f"image: {line.split()[1]} has no fixed version" for line in lines if line.startswith("FROM ") and not re.search(r":(?!latest)[\w.-]*\d", line)]
    if not users or users[-1].split(":")[0] in ("root", "0"):
        finds.append("image: runs as root")
    if not any(line.startswith("HEALTHCHECK ") and "NONE" not in line for line in last):
        finds.append("image: has no health check")
    if any(re.match(r"COPY \S+ \S+$", line) for line in last):
        finds.append("image: takes files from outside the build stage")
    return finds + [f"image: {name} has a value" for line in lines if line.startswith(("ENV ", "ARG ")) for name in re.findall(rf"(?i)\b({SECRET})=\S", line)]


def example_finds(name: str, text: str) -> list[str]:
    """An example names a password and gives none."""
    finds = []
    for line in text.splitlines():
        key, _, value = line.partition("=")
        secret = value if re.fullmatch(f"(?i){SECRET}", key.strip()) else (re.search(r"(?i)password=([^;]*)", value) or [None, ""])[1]
        if not key.startswith("#") and secret.strip("'\" ") and not secret.strip("'\" ").startswith("<"):
            finds.append(f"{name}: {key} holds a value")
    return finds


def finds_of(root: Path = ROOT) -> list[str]:
    def read(path: str) -> str:
        return (root / path).read_text(encoding="utf-8")
    finds = [f"{file}: {find}" for file in SHARED for find in shared_finds(read(file))]
    finds += [f"{KIT}/compose.yml: {find}" for find in compose_finds(read(f"{KIT}/compose.yml"))]
    finds += [f"Dockerfile: {find}" for find in image_finds(read("Dockerfile"))]
    return finds + [find for file in sorted((root / KIT).glob("*.example")) for find in example_finds(f"{KIT}/{file.name}", file.read_text(encoding="utf-8"))]


if __name__ == "__main__":
    found = finds_of()
    print("\n".join(found) or "The Docker kit keeps its rules.")
    sys.exit(1 if found else 0)
