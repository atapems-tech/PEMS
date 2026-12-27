#!/usr/bin/env python3
"""SCRUM-1313: the converter of every definition into the four sectioned kinds (module, model, flow, screen).

Owner decision 2026-12-14: a mechanical move only. No payload, address, permission name or text changes; every old file lands in exactly ONE
container, its payload unchanged inside its section, keyed by its old key. Spec: docs/guidelines/14-four-kinds-structure.md.

    python tools/unify/convert.py --check               # the checks that hold forever, on the containers on disk: every old key held once
                                                        # across the containers, sections valid, the module menus well formed, the size guard
    python tools/unify/convert.py --source-ref <ref>    # the one-shot conversion (history): convert the old files as they were at a git
                                                        # revision (tools/unify/source-ref.txt), self-check, write the containers
    python tools/unify/test_convert.py                  # the self-test

SCRUM-1318 (W0-3): `--check` no longer regenerates from a frozen source ref and compares, because every container edit after the conversion
(a later wave's member, a fix) made that fail. It checks what must stay true however the containers are edited.

The self-check unpacks every container back into old documents and proves: each old file comes back exactly once, and its whole document
(envelope and payload) is identical to the old one after JSON normalisation (sorted keys, no whitespace). Whatever ownership rule 5 could not
place is written to tools/unify/exceptions.md; an agent places it by hand in tools/unify/placements.json (with the reason), and the next run
honours it. Standard library only.
"""
from __future__ import annotations

import argparse
import json
import re
import subprocess
import sys
from collections import defaultdict
from pathlib import Path

import derived_words
import shared_pieces
import grant_shapes
import model_sections
import step_shapes

ROOT = Path(__file__).resolve().parents[2]
DEFS = "PEMS.Persistence/Definitions/System"
HERE = Path(__file__).resolve().parent
SOURCE_REF_FILE = HERE / "source-ref.txt"
PLACEMENTS_FILE = HERE / "placements.json"
AREAS_FILE = HERE / "areas.json"
EXCEPTIONS_FILE = HERE / "exceptions.md"
MENUS_FILE = "PEMS.Application/Definitions/ModuleMenus.Data.cs"   # the one-shot conversion's source of the menus (read at --source-ref; deleted by SCRUM-1250)
MAX_BYTES = 1_048_576   # the store refuses a larger file (DefinitionLimits.MaxPayloadBytes, FileDefinitionStore; tools/module-guard)
MAX_SHARE = 0.70        # SCRUM-1316: a container over 70% of the limit is a problem (room for later members; the light test ContainerSizeTests says the same)

OLD_KINDS = ["module", "record-type", "model", "workflow", "screen", "page", "form", "data-source", "action",
             "permission-set", "route", "reference-data", "component"]
NEW_KINDS = ["module", "model", "flow", "screen"]
CORE_TITLE = {"en": "Core platform", "fa": "هسته‌ی سامانه"}
CORE_DESCRIPTION = {"en": "What belongs to no module of its own: shared definitions of the platform, by their old keys.",
                    "fa": "آنچه به هیچ ماژول جداگانه‌ای تعلق ندارد: تعریف‌های مشترک سامانه، با کلیدهای قدیمی‌شان."}

# The member sections: old documents kept whole (envelope without kind and key), by old key.
MEMBER_KIND = {"pages": "page", "forms": "form", "sources": "data-source", "actions": "action", "permissions": "permission-set",
               "routes": "route", "seed": "reference-data", "components": "component"}
KIND_MEMBER = {"page": "pages", "form": "forms", "data-source": "sources", "action": "actions", "permission-set": "permissions",
               "route": "routes", "reference-data": "seed", "component": "components"}
HEAD = {"model": "model", "flow": "flow", "screen": "screen", "module": "module"}
SECTION_ORDER = {
    "model": ["model", "shared", "menu", "storage", "fields", "rules", "numbering", "access", "list", "form", "detail", "views", "pdf", "reminders", "search", "index",
              "defaults", "seed", "import", "link", "palette", "pages", "forms", "sources", "actions", "components"],
    "flow": ["flow", "shared", "facts", "statuses", "transitions", "actors", "timers", "effects", "legacy", "rows"],
    "screen": ["screen", "shared", "menu", "pages", "forms", "sources", "actions", "components"],
    "module": ["module", "shared", "contents", "menu", "permissions", "settings", "routes", "seed", "pages", "forms", "sources", "actions", "components"],
}

# Old payload property -> (section, property in the section; None = the whole section). Extensible: an unknown property stops the run, so a
# new one gets its row here and in the guideline (chapter 14) in the same commit.
HEAD_MAP = {
    "record-type": {"titleField": ("model", "titleField"), "fields": ("fields", None), "permissions": ("access", "permissions"),
                    "listPage": ("list", "page"), "unique": ("rules", "unique"), "rules": ("rules", "validation"),
                    "rowAccess": ("access", "rowAccess"), "defaults": ("defaults", None), "reminders": ("reminders", None),
                    "search": ("search", None)},
    "model": {"titleField": ("model", "titleField"), "legacy": ("model", "legacy"), "workflow": ("model", "workflow"),
              "system": ("model", "system"), "fields": ("fields", None), "indexes": ("storage", "indexes"), "unique": ("rules", "unique"),
              "rules": ("rules", "validation"), "rowAccess": ("access", "rowAccess"), "rights": ("access", "rights"),
              "adopt": ("storage", "adopt"),   # SCRUM-1323: an adopted EF table (F1 of the fast waves)
              "changed": ("storage", "changed"),   # SCRUM-1418: the fields whose type changed after they were published
              "singleton": ("model", "singleton"), "reminders": ("reminders", None), "search": ("search", None),   # SCRUM-1250 (N4)
              "index": ("index", None),   # SCRUM-1250 (wave 2f): the knowledge-base entry of a record
              "everyone": ("access", "everyone"), "accessOf": ("access", "of"), "derivedOff": ("access", "derivedOff"), "derived": ("access", "derived"),
              "grants": ("access", "grants"), "fixed": ("access", "fixed"),   # SCRUM-1398: who reads a few fields, and the roles that come with the product
              "gates": ("access", "gates"), "conditions": ("access", "conditions"), "phaseAccess": ("access", "phaseAccess"),   # SCRUM-1250 (wave 2, P19)   # SCRUM-1250 (E11, E6, E6c)
              "permissions": ("access", "permissions"), "listPage": ("list", "page"),   # SCRUM-1420: the permissions the model names itself, and its list
              "detailPage": ("detail", "page"),   # SCRUM-1250 (T3): the page the model names as its detail page
              "attachments": ("storage", "attachments"), "follows": ("storage", "follows"), "persons": ("storage", "persons"), "link": ("link", None), "palette": ("palette", None)},   # SCRUM-1250 (E7): the files of a record (ModelAttachments)
    "workflow": {"module": ("flow", "module"), "context": ("flow", "context"), "name": ("flow", "name"), "description": ("flow", "description"),
                 "slug": ("flow", "slug"), "model": ("flow", "model"), "of": ("flow", "of"), "start": ("flow", "start"), "stages": ("statuses", None), "statuses": ("statuses", None),
                 "transitions": ("transitions", None), "legacy": ("legacy", None), "timers": ("timers", None),
                 "facts": ("facts", None), "rows": ("rows", None), "contract": ("flow", "contract")},   # SCRUM-1250 (N4): flow timers
    "screen": None,   # every property of an old screen goes to the screen section unchanged
    "module": {"enabled": ("module", "enabled"), "enabledFrom": ("module", "enabledFrom"), "order": ("module", "order"), "license": ("module", "license"), "settings": ("settings", None)},   # SCRUM-1250 (wave 2f): the shell reads the settings groups
}
NEW_KIND_OF = {"record-type": "model", "model": "model", "workflow": "flow", "screen": "screen", "module": "module", "page": "screen"}

URL = re.compile(r"(?:^|[^A-Za-z0-9_])/(p|f|d|a)/([A-Za-z0-9][A-Za-z0-9._-]*)")
URL_KIND = {"p": "page", "f": "form", "d": "data-source", "a": "action"}
CONVENTION = re.compile(r"^(?P<type>[a-z][a-z0-9]*(?:-[a-z0-9]+)*?)-(?P<verb>create|edit|update|toggle|delete)$")
MODEL_CONVENTION = re.compile(r"^(?P<type>[a-z][a-z0-9]*(?:-[a-z0-9]+)*\.[a-z][a-z0-9]*(?:-[a-z0-9]+)*)\.(?P<verb>create|edit|update|toggle|delete)$")
PROP_KIND = {"actionKey": "action", "optionsFrom": "data-source", "dependsSource": "data-source", "dataSource": "data-source"}


class ConvertError(Exception):
    pass


# ----------------------------------------------------------------------------------------------------------------------------- input

def dump(obj) -> str:
    return json.dumps(obj, ensure_ascii=False, indent=2) + "\n"


def norm(obj) -> str:
    return json.dumps(obj, ensure_ascii=False, sort_keys=True, separators=(",", ":"))


def git(*args: str) -> str:
    return subprocess.run(["git", *args], cwd=ROOT, check=True, capture_output=True, text=True, encoding="utf-8").stdout


def read_tree(root: Path) -> dict[str, str]:
    """Every old-kind file of the working tree, as path (relative to the definitions folder) -> text."""
    base = root / DEFS
    out = {}
    for kind in OLD_KINDS:
        for p in sorted((base / kind).rglob("*.json")):
            out[p.relative_to(base).as_posix()] = p.read_text(encoding="utf-8-sig")
    return out


def read_ref(ref: str) -> dict[str, str]:
    """Every old-kind file at a git revision."""
    wanted = []
    for line in git("ls-tree", "-r", ref, "--", DEFS + "/").splitlines():
        meta, path = line.split("\t", 1)
        rel = path[len(DEFS) + 1:]
        if rel.split("/")[0] in OLD_KINDS and rel.endswith(".json"):
            wanted.append((rel, meta.split()[2]))
    batch = subprocess.run(["git", "cat-file", "--batch"], cwd=ROOT, check=True, capture_output=True,
                           input="".join(f"{blob}\n" for _, blob in wanted).encode()).stdout
    out, i = {}, 0
    for rel, _ in wanted:
        header_end = batch.index(b"\n", i)
        size = int(batch[i:header_end].split()[2])
        out[rel] = batch[header_end + 1:header_end + 1 + size].decode("utf-8").lstrip("﻿")
        i = header_end + 1 + size + 1
    return out


def parse_docs(files: dict[str, str]) -> dict[tuple[str, str], dict]:
    docs = {}
    for rel, text in sorted(files.items()):
        doc = json.loads(text)
        kind, key = doc.get("kind"), doc.get("key")
        if kind != rel.split("/")[0]:
            raise ConvertError(f"{rel}: kind {kind!r} does not match its folder")
        head = doc.get("payload", {}).get(HEAD.get(NEW_KIND_OF.get(kind, ""), ""), {}) if isinstance(doc.get("payload"), dict) else {}
        if isinstance(head, dict) and "origin" in head:
            raise ConvertError(f"{rel} is already a container: convert from the old files (--source-ref, see {SOURCE_REF_FILE.name})")
        if (kind, key) in docs:
            raise ConvertError(f"{rel}: {kind} {key} is defined twice")
        docs[(kind, key)] = doc
    return docs


# ------------------------------------------------------------------------------------------------------------------------ the menus

def _cs_values(text: str, i: int):
    """Parses the arguments of one C# `new(...)` call from text[i] (just after the opening parenthesis). Returns (args, kwargs, end)."""
    args, kwargs, name = [], {}, None
    while True:
        while text[i] in " \t\r\n,":
            i += 1
        if text.startswith("//", i):
            i = text.index("\n", i)
            continue
        if text[i] == ")":
            return args, kwargs, i + 1
        m = re.match(r"([A-Za-z]\w*)\s*:(?!:)", text[i:])
        if m and not text.startswith(("true", "false", "null"), i):
            name, i = m.group(1), i + m.end()
            while text[i] in " \t\r\n":
                i += 1
        if text.startswith('"""', i):
            j = text.index('"""', i + 3)
            value, i = json.loads(text[i + 3:j]), j + 3
        elif text[i] == '"':
            j = i + 1
            while text[j] != '"':
                j += 2 if text[j] == "\\" else 1
            value, i = json.loads(text[i:j + 1]), j + 1
        elif text[i] == "[":
            value, i = _cs_items(text, i + 1)
        else:
            m = re.match(r"(true|false|null|-?\d+)\b", text[i:])
            if not m:
                raise ConvertError(f"{MENUS_FILE}: cannot read the value at {text[i:i + 40]!r}")
            raw, i = m.group(1), i + m.end()
            value = {"true": True, "false": False, "null": None}[raw] if raw in ("true", "false", "null") else int(raw)
        if name:
            kwargs[name], name = value, None
        else:
            args.append(value)


def _cs_items(text: str, i: int):
    items = []
    while True:
        while text[i] in " \t\r\n,":
            i += 1
        if text.startswith("//", i):
            i = text.index("\n", i)
            continue
        if text[i] == "]":
            return items, i + 1
        if not text.startswith("new(", i):
            raise ConvertError(f"{MENUS_FILE}: expected new( at {text[i:i + 40]!r}")
        args, kwargs, i = _cs_values(text, i + 4)
        items.append((args, kwargs))


SECTION_ARGS = ["module", "rule", "order", "title", "icon", "menuTitle", "hidden", "linkSuffix", "items"]
ITEM_ARGS = ["order", "kind", "page", "key", "parent", "icon", "rule", "url", "form", "title", "hidden"]


def read_menus(text: str) -> dict[str, dict]:
    """The sidebar section of each module, as ModuleMenus.Data.cs writes it (record Section and Item, names in camelCase)."""
    start = text.index("Sections =")
    start = text.index("[", start)
    sections, _ = _cs_items(text, start + 1)
    out = {}
    for args, kwargs in sections:
        values = dict(zip(SECTION_ARGS, args))
        values.update({k[0].lower() + k[1:]: v for k, v in kwargs.items()})
        items = []
        for iargs, ikwargs in values.pop("items", []):
            item = dict(zip(ITEM_ARGS, iargs))
            item.update({k[0].lower() + k[1:]: v for k, v in ikwargs.items()})
            items.append(item)
        module = values.pop("module")
        values["items"] = items
        out[module] = values
    return out


# ------------------------------------------------------------------------------------------------------------------- the conversion

def action_keys(payload) -> list[str]:
    """The action keys a form posts to: every actionKey, and every /a/{key} address."""
    out = []

    def walk(o, prop=None):
        if isinstance(o, dict):
            for k, v in o.items():
                walk(v, k)
        elif isinstance(o, list):
            for v in o:
                walk(v, prop)
        elif isinstance(o, str):
            if prop == "actionKey":
                out.append(o)
            out.extend(m.group(2).rstrip(".") for m in URL.finditer(o) if m.group(1) == "a")
    walk(payload)
    return sorted(set(out))


def kebab(name: str) -> str:
    return re.sub(r"(?<=[a-z0-9])([A-Z])", r"-\1", name).lower()


class Converter:
    def __init__(self, docs: dict[tuple[str, str], dict], menus: dict[str, dict] | None = None, placements: dict | None = None,
                 areas: dict | None = None):
        self.docs = docs
        self.menus = menus or {}
        self.placements = placements or {}
        self.areas = areas or {}   # SCRUM-1316: "screen/core.<slug>" -> {"title", "prefixes"}; SCRUM-1318: or "module/<key>" (tools/unify/areas.json)
        self.modules = sorted({k for (kind, k) in docs if kind == "module"}, key=len, reverse=True)
        self.containers: dict[tuple[str, str], dict] = {}   # (new kind, key) -> {"module", "head": (kind, key) | None, "members": {section: [old key]}}
        self.owner: dict[tuple[str, str], tuple[str, str]] = {}   # old (kind, key) -> container (kind, key)
        self.rule: dict[tuple[str, str], str] = {}
        self.exceptions: list[str] = []
        self.notes: list[str] = []

    # -- names
    def module_of_key(self, key: str) -> str | None:
        for m in self.modules:
            if key == m or key.startswith(m + "-") or key.startswith(m + "."):
                return m
        return None

    def module_of_permission(self, doc: dict) -> str | None:
        perms = []
        def walk(o, prop=None):
            if isinstance(o, dict):
                for k, v in o.items():
                    walk(v, k)
            elif isinstance(o, list):
                for v in o:
                    walk(v, prop)
            elif isinstance(o, str) and prop == "permission":
                perms.append(o)
        walk(doc.get("payload"))
        found = {kebab(p.split(".")[0]) for p in perms if "." in p}
        found = {m for m in found if m in self.modules}
        return found.pop() if len(found) == 1 else None

    def split(self, key: str) -> tuple[str, str]:
        """A module-prefixed key -> (module, slug); a key with no module prefix belongs to its appKey (core), slug = the whole key."""
        m = self.module_of_key(key)
        if m and key != m:
            return m, key[len(m) + 1:]
        return "core", key

    def area_of(self, key: str) -> tuple[str, str] | None:
        """SCRUM-1316: the area of the module core whose prefix the key starts with (the key itself, or the prefix and - or .). SCRUM-1318: the longest
        such prefix wins ("vdr-import" before "vdr"); two areas with the same prefix are refused."""
        best: tuple[int, str] | None = None
        for spec, area in sorted(self.areas.items()):
            for p in area["prefixes"]:
                if key == p or key.startswith(p + "-") or key.startswith(p + "."):
                    if best and best[0] == len(p) and best[1] != spec:
                        raise ConvertError(f"areas.json: the prefix '{p}' is in {best[1]} and {spec}")
                    if not best or len(p) > best[0]:
                        best = (len(p), spec)
        if best is None:
            return None
        kind, key2 = best[1].split("/", 1)
        return (kind, key2)

    def new_container(self, kind: str, module: str, slug: str, head: tuple[str, str] | None) -> tuple[str, str]:
        key = module if kind == "module" else f"{module}.{slug}"
        if (kind, key) in self.containers and head is not None and kind != "module":
            longer = f"{module}.{head[1]}"
            self.notes.append(f"{head[0]} `{head[1]}`: the container key `{key}` is taken by {' '.join(self.containers[(kind, key)]['head'] or ())}, "
                              f"so it is `{longer}`.")
            key = longer
        if (kind, key) in self.containers:
            raise ConvertError(f"container {kind}/{key} twice")
        self.containers[(kind, key)] = {"module": module, "head": head, "members": defaultdict(list)}
        if head:
            self.owner[head] = (kind, key)
        return (kind, key)

    def ensure_module(self, module: str) -> tuple[str, str]:
        if ("module", module) not in self.containers:
            self.new_container("module", module, "", None)
        return ("module", module)

    def place(self, old: tuple[str, str], container: tuple[str, str], rule: str) -> None:
        section = KIND_MEMBER[old[0]]
        self.containers[container]["members"][section].append(old[1])
        self.owner[old] = container
        self.rule[old] = rule

    # -- references
    def refs(self, doc: dict) -> set[tuple[str, str]]:
        """The forms, data sources, actions and pages a document names: by address (/p /f /d /a) or by a reference property."""
        out = set()
        page_like = doc["kind"] in ("page", "screen")

        def walk(o, prop=None):
            if isinstance(o, dict):
                for k, v in o.items():
                    walk(v, k)
            elif isinstance(o, list):
                for v in o:
                    walk(v, prop)
            elif isinstance(o, str):
                for m in URL.finditer(o):
                    key = m.group(2).rstrip(".")
                    if (URL_KIND[m.group(1)], key) in self.docs:
                        out.add((URL_KIND[m.group(1)], key))
                kind = PROP_KIND.get(prop) or ("action" if prop == "action" and page_like else None)
                if kind and (kind, o) in self.docs:
                    out.add((kind, o))
        walk(doc.get("payload"))
        out.discard((doc["kind"], doc["key"]))
        return out

    # -- the run
    def run(self) -> None:
        docs = self.docs
        model_of_rt: dict[str, tuple[str, str]] = {}
        # heads: modules, models, record types, workflows (flows), screens
        for (kind, key) in sorted(docs):
            if kind == "module":
                self.new_container("module", key, "", (kind, key))
        for (kind, key) in sorted(k for k in docs if k[0] == "model"):
            module, slug = self.split(key)
            model_of_rt[key] = self.new_container("model", module, slug, (kind, key))
        for (kind, key) in sorted(k for k in docs if k[0] == "record-type"):
            module, slug = self.split(key)
            model_of_rt[key] = self.new_container("model", module, slug, (kind, key))
        for (kind, key) in sorted(k for k in docs if k[0] == "workflow" and "." in k[1]):
            module, slug = self.split(key)
            self.new_container("flow", module, slug, (kind, key))
        for (kind, key) in sorted(k for k in docs if k[0] == "workflow" and "." not in k[1]):
            module, slug = self.split(key)
            self.new_container("flow", module, slug, (kind, key))
        for (kind, key) in sorted(k for k in docs if k[0] == "screen"):
            module, slug = self.split(key)
            self.new_container("screen", module, slug, (kind, key))

        refs = {k: self.refs(d) for k, d in docs.items() if k[0] in ("page", "screen", "form", "data-source", "action", "record-type", "model")}

        # rule 1: a form, data source or action that names a record type (recordType, or a form via actionKey) -> that model. An action
        # key {recordType}-{verb} or {module}.{model}.{verb} with no file is the record type's derived action (ActionConventions.TryParse).
        def convention(key: str) -> tuple[str, str] | None:
            m = CONVENTION.match(key) or MODEL_CONVENTION.match(key)
            return model_of_rt.get(m.group("type")) if m else None

        def rule1(old) -> tuple[str, str] | None:
            doc = docs[old]
            if old[0] in ("data-source", "action"):
                rt = (doc["payload"].get("parameters") or {}).get("recordType")
                if isinstance(rt, str):
                    return model_of_rt.get(rt)
                return convention(old[1]) if old[0] == "action" and doc["payload"].get("kind") == "convention" else None
            if old[0] == "form":
                keys = action_keys(doc["payload"])
                targets = {(rule1(("action", k)) if ("action", k) in docs else convention(k)) for k in keys}
                if len(targets) == 1 and None not in targets:
                    return targets.pop()
            return None

        by_hand = {tuple(spec.split("/", 1)) for spec in self.placements}
        members = [k for k in sorted(docs) if k[0] in ("form", "data-source", "action") and k not in by_hand]
        for old in members:
            target = rule1(old)
            if target:
                self.place(old, target, "1")

        # rule 2: a page whose data sources and forms all belong to one model -> that model; every other page heads its own screen
        for old in sorted(k for k in docs if k[0] == "page" and k not in by_hand):
            used = [r for r in refs[old] if r[0] in ("data-source", "form")]
            owners = {self.owner.get(r) for r in used}
            if used and len(owners) == 1 and None not in owners and next(iter(owners))[0] == "model":
                self.place(old, next(iter(owners)), "2")
            else:
                module, slug = self.split(old[1])
                self.place(old, self.new_container("screen", module, slug, old), "screen")

        # the placements by hand (tools/unify/placements.json), once every head has its container
        for spec, target in self.placements.items():
            kind, key = spec.split("/", 1)
            tkind, tkey = target["container"].split("/", 1)
            if (kind, key) not in docs:
                raise ConvertError(f"placements.json: {spec} is not an old file")
            if (tkind, tkey) not in self.containers and tkind == "module":
                self.ensure_module(tkey)
            if (tkind, tkey) not in self.containers:
                raise ConvertError(f"placements.json: {target['container']} is not a container")
            self.place((kind, key), (tkind, tkey), "placed by hand")

        # rule 3: what one container's documents reference -> that container (repeated until nothing changes)
        referrers = defaultdict(set)
        for src, targets in refs.items():
            for t in targets:
                referrers[t].add(src)
        changed = True
        while changed:
            changed = False
            for old in members:
                if old in self.owner:
                    continue
                by = referrers.get(old, set())
                if not by or any(b not in self.owner for b in by):
                    continue
                owners = {self.owner[b] for b in by}
                if len(owners) == 1:
                    self.place(old, owners.pop(), "3")
                    changed = True
        # the cycles left (a form posts to an action that redirects back to the form): decide on the referrers already placed, again until
        # nothing changes; the referrers not placed yet are inside the same cycle and follow
        changed = True
        while changed:
            changed = False
            for old in members:
                if old in self.owner:
                    continue
                owners = {self.owner[b] for b in referrers.get(old, set()) if b in self.owner}
                if len(owners) == 1:
                    self.place(old, owners.pop(), "3")
                    changed = True

        # rule 4: the module named by the key prefix, the permission names, or the appKey (core); permission sets by their module name
        for old in sorted(k for k in docs if k not in self.owner and k[0] in KIND_MEMBER):
            doc = docs[old]
            module = self.module_of_key(old[1])
            if not module and old[0] == "permission-set" and isinstance(doc["payload"].get("module"), str):
                named = kebab(doc["payload"]["module"])
                module = named if named in self.modules else None
            if not module:
                module = self.module_of_permission(doc)
            if old[0] == "reference-data":   # the seed of its one target model, else of the module
                targets = {model_of_rt.get(l.get("recordType")) for l in doc["payload"].get("lists", []) if isinstance(l, dict)}
                targets.add(model_of_rt.get(doc["payload"].get("recordType")) if doc["payload"].get("recordType") else None)
                targets.discard(None)
                if len(targets) == 1:
                    self.place(old, targets.pop(), "seed")
                    continue
            if not module:
                module = doc.get("appKey") if isinstance(doc.get("appKey"), str) else None
            if not module:   # rule 5
                self.exceptions.append(f"{old[0]} `{old[1]}`: no model, page, module or appKey names it")
                continue
            self.place(old, self.ensure_module(module), "4")

        # SCRUM-1316: the areas of the module core: a form, data source or action rule 4 put in the module core goes to the container of its area
        # (tools/unify/areas.json), so the module core stays far below the store limit; a key no area names stays in the module core.
        # SCRUM-1318 (W0-2): an area is a headless screen of the module core ("screen/core.<slug>") or a module ("module/<key>"): a module with a
        # module file takes the members in its shared sections, any other module is made headless with the area's title. Every module area is
        # made, even with no member yet: it is the home of a later wave's definitions.
        core = ("module", "core")
        for old in sorted(k for k, c in self.owner.items() if c == core and self.rule.get(k) == "4" and k[0] in ("form", "data-source", "action")):
            area = self.area_of(old[1])
            if area is None:
                continue
            self.area_container(area)
            self.containers[core]["members"][KIND_MEMBER[old[0]]].remove(old[1])
            self.place(old, area, "area")
        for spec in sorted(self.areas):
            if spec.startswith("module/"):
                self.area_container(tuple(spec.split("/", 1)))

        missing = [k for k in docs if k not in self.owner]
        if missing and not self.exceptions:
            raise ConvertError(f"not placed: {missing[:5]}")

    def area_container(self, area: tuple[str, str]) -> None:
        """SCRUM-1316/1318: the container of an area, made on first use: a headless screen of the module core, or a module (headless unless a module
        file made it)."""
        spec = f"{area[0]}/{area[1]}"
        if area in self.containers:
            c = self.containers[area]
            if "area" not in c and not (area[0] == "module" and c["head"] is not None and area[1] != "core"):
                raise ConvertError(f"areas.json: {spec} is taken by another container")
            return
        if area[0] == "screen" and area[1].startswith("core."):
            self.new_container("screen", "core", area[1].split(".", 1)[1], None)
        elif area[0] == "module" and area[1] != "core" and re.fullmatch(r"[a-z][a-z0-9]*(?:-[a-z0-9]+)*", area[1]):
            self.new_container("module", area[1], "", None)
        else:
            raise ConvertError(f"areas.json: {spec} is neither a screen of the module core nor a module")
        self.containers[area]["area"] = self.areas[spec]

    # -- the containers
    def head_sections(self, container_key: str, module: str, old_kind: str, old_key: str, doc: dict) -> dict:
        new_kind = NEW_KIND_OF[old_kind]
        head = HEAD[new_kind]
        sections: dict[str, object] = {head: {}}
        payload = doc["payload"]
        if old_kind == "page":
            sections[head] = {"module": module, "slug": container_key.split(".", 1)[1], "origin": {"kind": "page", "key": old_key}}
            return sections
        derived = {}
        if new_kind in ("model", "screen"):
            derived = {"module": module, "slug": container_key.split(".", 1)[1]}
        if new_kind == "module":
            derived = {"slug": old_key}
        sections[head].update(derived)
        mapping = HEAD_MAP[old_kind]
        for prop, value in payload.items():
            section, sub = ("screen", prop) if mapping is None else mapping.get(prop, (None, None))
            if section is None:
                raise ConvertError(f"{old_kind} {old_key}: the payload property '{prop}' has no section (add it to HEAD_MAP and chapter 14)")
            if sub is None:
                if section in sections:
                    raise ConvertError(f"{old_kind} {old_key}: the section '{section}' is filled twice")
                sections[section] = value
            else:
                target = sections.setdefault(section, {})
                if not isinstance(target, dict) or sub in target:
                    raise ConvertError(f"{old_kind} {old_key}: {section}.{sub} is filled twice")
                target[sub] = value
        # what the converter adds (never a payload property: origin.props lists those)
        if old_kind == "record-type":
            if "legacy" in sections[head]:
                raise ConvertError(f"record-type {old_key}: model.legacy is filled twice")
            sections[head]["legacy"] = {"recordType": old_key}
        if old_kind == "workflow" and "legacy" not in sections:
            stages = payload.get("stages") if isinstance(payload.get("stages"), list) else []
            legacy = {"workflow": old_key}
            users = sorted(k for (k2, k) in self.docs if k2 == "record-type" and any(
                isinstance(f, dict) and f.get("workflow") == old_key for f in self.docs[(k2, k)]["payload"].get("fields", [])))
            if len(users) == 1:
                legacy["recordType"] = users[0]
            legacy["stages"] = {s["key"]: s["key"] for s in stages if isinstance(s, dict) and isinstance(s.get("key"), str)}
            sections["legacy"] = legacy
        if "origin" in sections[head]:
            raise ConvertError(f"{old_kind} {old_key}: origin is a payload property")
        sections[head]["origin"] = {"kind": old_kind, "key": old_key, "props": list(payload.keys())}
        return sections

    def build(self) -> dict[str, dict]:
        """(path relative to the definitions folder) -> container document."""
        out = self._build()
        for path, doc in sorted(out.items()):
            size = len(dump(doc).encode("utf-8"))
            if size > MAX_BYTES:
                self.exceptions.append(f"container `{path}` is {size} bytes, over the store's limit of {MAX_BYTES}: place some of its members "
                                       "by hand in another container")
        return out

    def _build(self) -> dict[str, dict]:
        out = {}
        contents = defaultdict(lambda: {"models": [], "flows": [], "screens": []})
        for (kind, key), c in self.containers.items():
            if kind != "module":
                contents[c["module"]][kind + "s"].append(key)
        for (kind, key), c in sorted(self.containers.items()):
            head = c["head"]
            if head:
                hdoc = self.docs[head]
                sections = self.head_sections(key, c["module"], head[0], head[1], hdoc)
                env = {k: v for k, v in hdoc.items() if k not in ("kind", "key", "payload")}
            elif "area" in c and kind == "module":   # SCRUM-1318: a module made for an area (no module file: it holds the moved members)
                sections = {"module": {"slug": key}}
                title = c["area"]["title"]
                env = {"appKey": "core", "version": 1, "title": title,
                       "description": {"en": f"The definitions of {title['en'].lower()}, moved from the shared definitions of the platform by their old keys.",
                                       "fa": f"تعریف‌های {title['fa']}، منتقل‌شده از تعریف‌های مشترک سامانه با کلیدهای قدیمی‌شان."}}
            elif "area" in c:   # SCRUM-1316: an area screen of the module core (no head: it only holds shared members)
                sections = {"screen": {"module": c["module"], "slug": key.split(".", 1)[1]}}
                title = c["area"]["title"]
                env = {"appKey": "core", "version": 1, "title": title,
                       "description": {"en": f"Shared definitions of the platform ({title['en'].split(': ', 1)[-1]}), by their old keys.",
                                       "fa": f"تعریف‌های مشترک سامانه ({title['fa'].split(': ', 1)[-1]})، با کلیدهای قدیمی‌شان."}}
            else:   # a module with no module file of its own (the appKey core)
                sections = {"module": {"slug": key}}
                env = {"appKey": "core", "version": 1, "title": CORE_TITLE, "description": CORE_DESCRIPTION}
            app = env.get("appKey", "core")
            if kind == "module":
                listed = {k: sorted(v) for k, v in contents[key].items() if v}
                if listed:
                    sections["contents"] = listed
                if key in self.menus:
                    sections["menu"] = self.menus[key]
            for section, keys in c["members"].items():
                if not keys:
                    continue
                if section in sections:
                    raise ConvertError(f"{kind} {key}: the section '{section}' is filled twice")
                group = {}
                for old_key in sorted(keys):
                    doc = self.docs[(MEMBER_KIND[section], old_key)]
                    group[old_key] = {k: v for k, v in doc.items() if k not in ("kind", "key") and not (k == "appKey" and v == app)}
                sections[section] = group
            order = SECTION_ORDER[kind]
            unknown = [s for s in sections if s not in order]
            if unknown:
                raise ConvertError(f"{kind} {key}: sections {unknown} are not in the spec")
            payload = {s: sections[s] for s in order if s in sections}
            doc = {"kind": kind, "key": key, "appKey": app, "version": env.get("version", 1), "title": env.get("title")}
            if "description" in env:
                doc["description"] = env["description"]
            for k, v in env.items():
                if k not in doc:
                    doc[k] = v
            doc["payload"] = payload
            out[f"{kind}/{app}/{key}.json"] = doc
        return out


def convert(docs, menus=None, placements=None, areas=None) -> Converter:
    conv = Converter(docs, menus, placements, areas)
    conv.run()
    return conv


# ------------------------------------------------------------------------------------------------------------------------ unpacking

DEFAULT_ORIGIN = {"model": "model", "flow": "workflow", "screen": "screen", "module": "module"}   # DefinitionSections.cs: DefaultOrigin
HEAD_OWN = {"module", "slug", "origin", "replaces"}


def origin_of(container: dict) -> dict:
    """What the head of a container was made from: its `origin`, or without one its own kind's document under its key (DefinitionSections.cs: Head); empty when that document has no property."""
    kind, payload = container["kind"], container["payload"]
    head = payload.get(HEAD[kind])
    if not isinstance(head, dict) or "origin" in head:
        return (head or {}).get("origin") or {}
    old, props, taken = DEFAULT_ORIGIN[kind], [], set()
    if HEAD_MAP[old] is None:
        props = [name for name in head if name not in HEAD_OWN]
    for prop, (section, sub) in (HEAD_MAP[old] or {}).items():
        held = payload.get(section) if sub is None else (payload.get(section) or {}).get(sub)
        if held is not None and (section, sub) not in taken and not (prop == "stages" and "model" in head):
            taken.add((section, sub))
            props.append(prop)
    return {"kind": old, "key": container["key"], "props": props} if props else {}


def origin_is_spare(container: dict) -> bool:
    """Whether the container gives the same head without its `origin`."""
    head = container["payload"].get(HEAD[container["kind"]])
    if not isinstance(head, dict) or "origin" not in head:
        return False
    said = head["origin"]
    left = origin_of({**container, "payload": {**container["payload"], HEAD[container["kind"]]: {k: v for k, v in head.items() if k != "origin"}}})
    if said["kind"] == "page":
        return not left   # a page heads its own screen, and so it does without an origin when the screen section says nothing else
    if not left or (said["kind"], said["key"]) != (left["kind"], left["key"]):
        return False
    # every place of the mapping is read with or without a name in props; only a flow reads its statuses and its legacy by what props says
    return said["kind"] != "workflow" or all((prop in said["props"]) == (prop in left["props"]) for prop in ("stages", "legacy"))


def unpack(container: dict) -> list[dict]:
    """The old documents a container holds, rebuilt: the head from its sections (origin.props), the members whole."""
    out = []
    container = model_sections.titled(derived_words.whole(grant_shapes.whole(step_shapes.whole(shared_pieces.whole(container)))))
    kind, payload = container["kind"], model_sections.whole(container["payload"])
    origin = origin_of({**container, "payload": payload})
    app = container.get("appKey", "core")
    if origin and origin["kind"] != "page":
        mapping = HEAD_MAP[origin["kind"]]
        old_payload = {}
        for prop in origin["props"]:
            section, sub = ("screen", prop) if mapping is None else mapping[prop]
            old_payload[prop] = payload[section] if sub is None else payload[section][sub]
        doc = {"kind": origin["kind"], "key": origin["key"]}
        doc.update({k: v for k, v in container.items() if k not in ("kind", "key", "payload")})
        doc["payload"] = old_payload
        out.append(doc)
    for section, old_kind in MEMBER_KIND.items():
        for old_key, member in (payload.get(section) or {}).items():
            if section in model_sections.HELD and "payload" not in member:
                continue   # a short entry (SCRUM-1429): below, with what it gives
            doc = {"kind": old_kind, "key": old_key}
            if "appKey" not in member:
                doc["appKey"] = app
            doc.update(member)
            out.append(doc)
    # SCRUM-1328: what the entries of list, detail, views and form give, and the short entries of the member sections
    out += [{"kind": MEMBER_KIND[section], "key": key, "appKey": app, **member} for section, key, member, _ in model_sections.expand(container["key"], container)]
    return out


def self_check(old_docs: dict[tuple[str, str], dict], containers: dict[str, dict]) -> list[str]:
    """Every old file comes back exactly once, identical after normalisation."""
    problems, seen = [], defaultdict(list)
    for path, c in containers.items():
        for doc in unpack(c):
            seen[(doc["kind"], doc["key"])].append((path, doc))
    for old, doc in sorted(old_docs.items()):
        found = seen.get(old, [])
        if len(found) != 1:
            problems.append(f"{old[0]} {old[1]}: in {len(found)} containers {[p for p, _ in found]}")
        elif norm(found[0][1]) != norm(doc):
            problems.append(f"{old[0]} {old[1]}: changed in {found[0][0]}")
    for extra in sorted(set(seen) - set(old_docs)):
        problems.append(f"{extra[0]} {extra[1]}: in a container but not an old file")
    return problems


# --------------------------------------------------------------------------------------------------------------------------- report

def counts(old_docs, containers, conv: Converter) -> dict:
    files_in = defaultdict(int)
    for (kind, _) in old_docs:
        files_in[kind] += 1
    out_ = defaultdict(int)
    for path in containers:
        out_[path.split("/")[0]] += 1
    rules = defaultdict(int)
    for old, r in conv.rule.items():
        rules[f"{old[0]} by rule {r}"] += 1
    return {"in": dict(sorted(files_in.items())), "out": dict(sorted(out_.items())), "rules": dict(sorted(rules.items())),
            "exceptions": len(conv.exceptions)}


def write_exceptions(conv: Converter, placements: dict) -> str:
    lines = ["# Exceptions of the four-kinds conversion (SCRUM-1313)", "",
             "Written by `tools/unify/convert.py`. Rule 5 of the ownership rules (docs/guidelines/14-four-kinds-structure.md): what no rule "
             "could place is listed here, and an agent places it by hand in `tools/unify/placements.json`, with the reason. The next run honours "
             "the placement and lists it under *Placed by hand*.", "", "## Not placed", ""]
    lines += [f"- {e}" for e in conv.exceptions] or ["None."]
    lines += ["", "## Placed by hand", ""]
    lines += [f"- {k} -> `{v['container']}`: {v['reason']}" for k, v in sorted(placements.items())] or ["None."]
    lines += ["", "## Container keys that differ from the default", ""]
    lines += [f"- {n}" for n in conv.notes] or ["None."]
    return "\n".join(lines) + "\n"


def oversize(files: dict[str, bytes]) -> list[str]:
    """SCRUM-1316: the containers over MAX_SHARE of the store limit (the size guard)."""
    limit = int(MAX_BYTES * MAX_SHARE)
    return [f"{path}: {len(data)} bytes, over {int(MAX_SHARE * 100)}% of the store limit ({limit} of {MAX_BYTES}); move members to another container"
            for path, data in files.items() if len(data) > limit]


def load_inputs(source_ref: str | None) -> tuple[dict, dict]:
    files = read_ref(source_ref) if source_ref else read_tree(ROOT)
    if source_ref:
        menus_text = git("show", f"{source_ref}:{MENUS_FILE}")
    else:   # SCRUM-1250: the menus live in the module containers now; the working tree has no menu file
        menus_text = (ROOT / MENUS_FILE).read_text(encoding="utf-8") if (ROOT / MENUS_FILE).exists() else ""
    return parse_docs(files), (read_menus(menus_text) if menus_text else {})


# SCRUM-1250 (N1): a module's menu section is the source of its sidebar section (MenuSection.cs reads it); these are the properties it reads
MENU_SECTION_PROPS = {"order", "titleKey", "title", "icon", "rule", "badge", "activeControllers", "activeArea", "hidden", "menuTitle", "servedAs", "linkSuffix", "items"}
MENU_ITEM_PROPS = {"key", "parent", "kind", "order", "titleKey", "title", "icon", "rule", "page", "form", "url", "newTab", "badge", "activeControllers",
                   "activeArea", "hidden", "permission", "roles"}
# SCRUM-1387: a model or a screen writes its place: { in, order }, or links with several places (MenuSection.PlaceProperties)
MENU_TARGETS = ("page", "form", "model", "screen", "url")
MENU_PLACE_PROPS = {"in", "key", "order", "title", "icon", "hidden", "badge", "newTab", "permission", "roles", *MENU_TARGETS}


def menu_problems(path: str, menu, pages: set[str]) -> list[str]:
    """SCRUM-1250 (N1): what is wrong with the menu section of a module container: a property nothing reads, an item that is not an object, a link
    without a title whose page no container holds (the sidebar would lose it), a key used twice. An item without a title that names no page is left
    out of the sidebar, as the menus written in code did."""
    if not isinstance(menu, dict):
        return [f"{path}: the menu is not an object"]
    out = [f"{path}: menu.{p} is not a property of a module menu" for p in menu if p not in MENU_SECTION_PROPS]
    keys = set()
    for i, item in enumerate(menu.get("items") or []):
        if not isinstance(item, dict):
            out.append(f"{path}: menu.items[{i}] is not an object")
            continue
        out += [f"{path}: menu.items[{i}].{p} is not a property of a menu item" for p in item if p not in MENU_ITEM_PROPS]
        page = item.get("page")
        if "title" not in item and "titleKey" not in item and isinstance(page, str) and page not in pages:
            out.append(f"{path}: menu.items[{i}] has no title and no published page to take it from")   # an item with neither is left out, as before
        key = item.get("key") or (page + (menu.get("linkSuffix") or "") if isinstance(page, str) else None)
        if key in keys:
            out.append(f"{path}: menu.items[{i}] uses the key {key} twice")
        keys.add(key)
    return out


def place_problems(path: str, doc: dict, pages: set[str], submenus: set[str], used: dict[str, str]) -> list[str]:
    """SCRUM-1387: what is wrong with the place of a model or a screen in the side menu: a property nothing reads, a submenu no module has, a page
    no container holds, a key another entry has (`used`: key -> where)."""
    menu = doc["payload"]["menu"]
    links = menu.get("links", [menu]) if isinstance(menu, dict) else None
    if not isinstance(links, list) or not all(isinstance(p, dict) for p in links):
        return [f"{path}: menu is a place {{ in, order }} or {{ links: [places] }}"]
    out = []
    for i, place in enumerate(links):
        at = f"{path}: menu.links[{i}]" if "links" in menu else f"{path}: menu"
        out += [f"{at}.{p} is not a property of a place" for p in place if p not in MENU_PLACE_PROPS]
        if "in" in place and place["in"] not in submenus:
            out.append(f"{at}: no module has the submenu {place['in']}")
        if not isinstance(place.get("order"), int):
            out.append(f"{at}: order is a whole number")
        own = model_sections.own_page(doc["kind"], doc["payload"])
        target = next((t for t in MENU_TARGETS if t in place), None)
        opened = place[target] if target else own or doc["key"]
        if (target == "page" or target is None and own) and opened not in pages:
            out.append(f"{at}: no container holds the page {opened}")
        key = place.get("key", opened)
        if key in used:
            out.append(f"{at}: the key {key} is already in {used[key]}")
        used[key] = path
    return out


def menus_of(files: dict[str, str]) -> dict[str, dict]:
    """The containers with a menu section, by path (a file that is not valid JSON is told elsewhere)."""
    out = {}
    for path, text in sorted(files.items()):
        try:
            doc = json.loads(text)
        except json.JSONDecodeError:
            continue
        if isinstance(doc, dict) and isinstance(doc.get("payload"), dict) and doc["payload"].get("menu") is not None:
            out[path] = doc
    return out


def contents_problems(files: dict[str, str]) -> list[str]:
    """SCRUM-1417: the module of a container is the module that lists it in `contents` (the module switch goes by it), so every model, flow and
    screen is listed by exactly one module, and a module lists only what there is."""
    listed, there = defaultdict(list), set()
    for path, text in sorted(files.items()):
        kind, _, name = path.split("/", 2)
        if kind != "module":
            there.add((kind, name.removesuffix(".json")))
            continue
        try:
            contents = json.loads(text)["payload"].get("contents") or {}
            for of in ("model", "flow", "screen"):
                for key in contents.get(of + "s") or []:
                    listed[(of, key)].append(name.removesuffix(".json"))
        except (json.JSONDecodeError, KeyError, TypeError, AttributeError):
            continue   # named by the checks above
    problems = [f"{of} {key}: {'in the contents of no module' if key_modules == [] else f'in the contents of {len(key_modules)} modules {key_modules}'}"
                for (of, key) in sorted(there) if len(key_modules := listed.get((of, key), [])) != 1]
    return problems + [f"module {', '.join(modules)}: lists the {of} {key}, which is not there" for (of, key), modules in sorted(listed.items()) if (of, key) not in there]


def check_containers(files: dict[str, str], menus: dict[str, dict] | None = None) -> list[str]:
    """SCRUM-1318 (W0-3): the checks that hold however the containers are edited, on the container files (path relative to the definitions folder
    -> text): each file is a container of the four kinds at its path, with known sections; each old (kind, key) is held by exactly one container
    (by unpack, the self-check's own rule); each module menu is well formed (SCRUM-1250: the menu section is its source now; a menu given in
    `menus` is compared too, as the one-shot conversion did); no file is over the size guard."""
    problems, held = [], defaultdict(list)
    for path, text in sorted(files.items()):
        try:
            doc = json.loads(text)
        except json.JSONDecodeError as ex:
            problems.append(f"{path}: not valid JSON ({ex})")
            continue
        kind, key, app = doc.get("kind"), doc.get("key"), doc.get("appKey", "core")
        if kind not in NEW_KINDS or not isinstance(key, str) or path != f"{kind}/{app}/{key}.json":
            problems.append(f"{path}: not a container of the four kinds at {kind}/{app}/{key}.json")
            continue
        payload = doc.get("payload")
        if not isinstance(payload, dict) or not isinstance(payload.get(HEAD[kind]), dict):
            problems.append(f"{path}: the payload has no '{HEAD[kind]}' section")
            continue
        unknown = [name for name in payload if name not in SECTION_ORDER[kind]]
        if unknown:
            problems.append(f"{path}: sections {unknown} are not in the spec of a {kind} (docs/guidelines/14-four-kinds-structure.md)")
        for section in MEMBER_KIND:
            members = payload.get(section)
            if members is None or section not in SECTION_ORDER[kind]:
                continue
            if not isinstance(members, dict) or not all(isinstance(m, dict) and isinstance(m.get("payload"), (dict, list)) or section in model_sections.HELD and isinstance(m, dict) and not {"payload", "appKey"} & {*m} for m in members.values()):
                problems.append(f"{path}: the section '{section}' is not an object of old documents, or of short entries, by old key")
                break
        else:
            try:
                for old in unpack(doc):
                    held[(old["kind"], old["key"])].append(path)
            except (KeyError, TypeError, AttributeError, IndexError) as ex:
                problems.append(f"{path}: the head does not give back its old document by origin.props, or an entry of a section its page or form ({ex!r})")
    for (kind, key), paths in sorted(held.items()):
        if len(paths) > 1:
            problems.append(f"{kind} {key}: held by {len(paths)} containers {paths}")
    problems += contents_problems(files)
    pages = {key for (kind, key) in held if kind == "page"}
    placed = menus_of(files)
    submenus, used = set(), {}
    for path, doc in placed.items():
        if path.startswith("module/"):
            problems += menu_problems(path, doc["payload"]["menu"], pages)
            menu = doc["payload"]["menu"] if isinstance(doc["payload"]["menu"], dict) else {}
            submenus.update([doc["key"], *(i.get("key") for i in menu.get("items") or [] if isinstance(i, dict) and i.get("kind", "link") != "link")])
    for path, doc in placed.items():
        if not path.startswith("module/"):
            problems += place_problems(path, doc, pages, submenus, used)
    for module, menu in sorted((menus or {}).items()):
        path = f"module/core/{module}.json"
        try:
            ok = path in files and json.loads(files[path])["payload"].get("menu") == menu
        except (json.JSONDecodeError, KeyError, TypeError, AttributeError):
            ok = False
        if not ok:
            problems.append(f"menu of {module}: not the same as {MENUS_FILE}")
    problems += oversize({p: t.encode("utf-8") for p, t in sorted(files.items())})
    return problems


def read_containers(root: Path) -> dict[str, str]:
    base = root / DEFS
    return {p.relative_to(base).as_posix(): p.read_text(encoding="utf-8-sig") for k in NEW_KINDS for p in sorted((base / k).rglob("*.json"))}


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--source-ref", help="the one-shot conversion: read the old files from this git revision (tools/unify/source-ref.txt)")
    ap.add_argument("--check", action="store_true", help="check the containers on disk (unique keys, sections, menus, size guard); write nothing")
    a = ap.parse_args(argv)
    sys.stdout.reconfigure(encoding="utf-8")
    if a.check:
        files = read_containers(ROOT)
        problems = check_containers(files)   # SCRUM-1250: the menus are checked as they are in the module containers
        for p in problems:
            print("PROBLEM " + p)
        print(f"{len(files)} containers checked, {len(problems)} problems")
        return 1 if problems else 0
    placements = json.loads(PLACEMENTS_FILE.read_text(encoding="utf-8")) if PLACEMENTS_FILE.exists() else {}
    areas = json.loads(AREAS_FILE.read_text(encoding="utf-8")).get("areas", {}) if AREAS_FILE.exists() else {}
    try:
        docs, menus = load_inputs(a.source_ref)
        if not docs:
            raise ConvertError(f"no old files in the working tree: the conversion is one-shot, give --source-ref (the ref of 2026-12-14 is in {SOURCE_REF_FILE.name})")
        conv = convert(docs, menus, placements, areas)
        containers = conv.build()
    except ConvertError as ex:
        print(f"convert: {ex}", file=sys.stderr)
        return 2
    problems = self_check(docs, containers)
    for module, menu in menus.items():
        path = f"module/core/{module}.json"
        if path not in containers or containers[path]["payload"].get("menu") != menu:
            problems.append(f"menu of {module}: not the same as {MENUS_FILE}")
    EXCEPTIONS_FILE.write_text(write_exceptions(conv, placements), encoding="utf-8", newline="\n")
    base = ROOT / DEFS
    problems += oversize({p: dump(doc).encode("utf-8") for p, doc in sorted(containers.items())})
    for path, doc in containers.items():
        f = base / path
        f.parent.mkdir(parents=True, exist_ok=True)
        f.write_text(dump(doc), encoding="utf-8", newline="\n")
    for path in sorted(set(read_containers(ROOT)) - set(containers)):
        print(f"NOTE {path}: on disk, not made by this conversion (a later container, or one this run emptied: delete it by hand)")
    c = counts(docs, containers, conv)
    print(json.dumps(c, indent=2))
    for p in problems:
        print("PROBLEM " + p)
    if conv.exceptions:
        print(f"{len(conv.exceptions)} exceptions: see {EXCEPTIONS_FILE.relative_to(ROOT).as_posix()}")
    print(f"{sum(c['in'].values())} files in, {len(containers)} containers out, {len(problems)} problems")
    return 1 if problems or conv.exceptions else 0


if __name__ == "__main__":
    sys.exit(main())
