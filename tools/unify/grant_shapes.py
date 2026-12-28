#!/usr/bin/env python3
"""SCRUM-1446: one grant for every permission the same roles get, the same rule as PEMS.Application/Definitions/GrantShapes.cs.

    python tools/unify/grant_shapes.py --write [module ...]    # writes the grants of the permission sets short (of every module when none is named)
    python tools/unify/grant_shapes.py --check [module ...]    # answers 1 when grants could be shorter

`{ "roles": [...], "permissions": ["a", "b"] }` is a grant of each of the permissions. The order of the grants of a set says nothing, so here they stand by
permission. Standard library only.
"""
from __future__ import annotations

import sys

import model_sections as ms

ONE, MANY, GRANTS = "permission", "permissions", "grants"


def whole_grants(grants: list) -> list:
    """One grant for each permission, by permission."""
    if not all(isinstance(g, dict) and (isinstance(g.get(ONE), str) or isinstance(g.get(MANY), list)) for g in grants):
        return grants   # the check of the set says what is wrong
    each = [{ONE: p, **{k: v for k, v in g.items() if k not in (ONE, MANY)}} for g in grants for p in (g[MANY] if MANY in g else [g[ONE]])]
    return sorted(each, key=lambda g: g[ONE])


def short_grants(grants: list) -> list:
    """The permissions the same roles get in one grant."""
    groups: dict[str, list[dict]] = {}
    for g in whole_grants(grants):
        groups.setdefault(ms.norm({k: v for k, v in g.items() if k != ONE}) if isinstance(g, dict) and ONE in g else ms.norm(g), []).append(g)
    return [same[0] if len(same) == 1 else {**{k: v for k, v in same[0].items() if k != ONE}, MANY: [g[ONE] for g in same]} for same in groups.values()]


def whole(doc: dict) -> dict:
    """The container with every grant written out."""
    return changed(doc, whole_grants)


def short(doc: dict) -> dict:
    """The container with the permissions of the same roles together."""
    return changed(doc, short_grants)


def changed(doc: dict, change) -> dict:
    sets = doc["payload"].get("permissions")
    if not isinstance(sets, dict) or not any(isinstance((s.get("payload") or {}).get(GRANTS), list) for s in sets.values()):
        return doc
    new = {k: {**s, "payload": {**s["payload"], GRANTS: change(s["payload"][GRANTS])}} if isinstance((s.get("payload") or {}).get(GRANTS), list) else s
        for k, s in sets.items()}
    return {**doc, "payload": {**doc["payload"], "permissions": new}}


if __name__ == "__main__":
    import shorten
    sys.exit(shorten.shape_files(short, "grants", __doc__))
