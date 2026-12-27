#!/usr/bin/env python3
"""What the engine derives from a model, in one word: `access.derived` in place of the list `access.derivedOff` (PEMS.Web/Definitions/ModelOpenAccess.cs,
ModelDerivedOff).

    python tools/unify/derived_words.py --write [module ...]    # writes the word (in every module when none is named)
    python tools/unify/derived_words.py --check [module ...]    # answers 1 when a model still lists what is off

`none`, one verb the model gives (`read`), or a list of them; every other verb is off. Standard library only.
"""
from __future__ import annotations

import sys

VERBS = ["read", "create", "edit", "delete", "export", "toggle", "transition"]
OFF, GIVEN, NONE = "derivedOff", "derived", "none"


def whole(doc: dict) -> dict:
    """The model with the verbs that are off, in one order."""
    def said(access):
        given = access.get(GIVEN)
        off = access.get(OFF) or [] if given is None else [v for v in VERBS if v not in (given if isinstance(given, list) else [given])]
        return {**{k: v for k, v in access.items() if k != GIVEN}, OFF: [v for v in VERBS if v in off]}
    return changed(doc, said)


def short(doc: dict) -> dict:
    """The model with the word for what it gives."""
    def said(access):
        if GIVEN in access:
            return access
        given = [v for v in VERBS if v not in access[OFF]]
        return {(GIVEN if k == OFF else k): ((given if len(given) > 1 else given[0] if given else NONE) if k == OFF else v) for k, v in access.items()}
    return changed(doc, said)


def changed(doc: dict, change) -> dict:
    access = doc["payload"].get("access")
    return {**doc, "payload": {**doc["payload"], "access": change(access)}} if isinstance(access, dict) and (OFF in access or GIVEN in access) else doc


if __name__ == "__main__":
    import shorten
    sys.exit(shorten.shape_files(short, "a list of what is not derived", __doc__))
