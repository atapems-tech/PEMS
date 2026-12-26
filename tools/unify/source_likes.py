#!/usr/bin/env python3
"""SCRUM-1446: a source that is like another source of the same container, the same rules as PEMS.Application/Definitions/SourceLikes.cs.

    python tools/unify/source_likes.py --write [module ...]    # writes the sources of the containers short (of every module when none is named)
    python tools/unify/source_likes.py --check [module ...]    # answers 1 when a source could be shorter

`"like": "letter-head"` takes every property of the source `letter-head` that this one does not write itself; null leaves one out. The key, title, description and version are never taken.
What it writes replaces the whole property, so a filter always reads as it is. The other source is written short, stands before it and is not like a third one.
A source with `stages` or `measures` needs no provider (model_sections.py), so it is not written there.
Each is kept only when it gives back the same source. Standard library only.
"""
from __future__ import annotations

import sys

import model_sections as ms
from model_sections import size

LIKE = "like"
NAMED = ("key", "title", "description", "version")   # what a source says of itself, never taken from another
LEAST = 8   # the values a `like` must save: below, two short sources read better


def whole_source(written: dict, sources: dict[str, dict]) -> dict:
    """The source with what it takes from the one it is like."""
    if LIKE not in written:
        return written
    other = sources.get(written[LIKE]) if isinstance(written[LIKE], str) else None
    if other is None or LIKE in other:
        raise ValueError(f"like: '{written[LIKE]}' is no source written here, or is like another one itself.")
    return taking(written, other, NAMED)


def taking(written: dict, other: dict, named: tuple) -> dict:
    """What is written, with every property of the other it does not write itself, but for those each one says of itself."""
    taken = {k: v for k, v in other.items() if k not in named and k not in written}
    return taken | {k: v for k, v in written.items() if k != LIKE and (v is not None or k in named)}   # a description of null says there is none


def short_like(written: dict, before: dict[str, dict], named: tuple = NAMED) -> dict:
    """What is written, like the one of `before` that says most of it, when that is worth it."""
    best = written
    for key, other in before.items():
        mine, others = ({k: v for k, v in s.items() if k not in named} for s in (written, other))
        less = {k: v for k, v in mine.items() if k not in others or not ms.same(others[k], v)} | {k: None for k in others if k not in mine}
        new = {k: written[k] for k in named if k in written} | {LIKE: key} | less
        if size(new) < size(best) and size(written) - size(new) >= LEAST and ms.same(taking(new, other, named), written):
            best = new
    return best


def whole(doc: dict) -> dict:
    """The container with every source written out."""
    all_of = ms.written_sources(doc["payload"])
    return replaced(doc, {id(s): whole_source(s, all_of) for s in all_of.values() if LIKE in s})


def short(doc: dict) -> dict:
    """The container with every source that is like one before it written so."""
    doc, before, likes = without_provider(whole(doc)), {}, {}
    for key, written in ms.written_sources(doc["payload"]).items():
        new = short_like(written, before)
        if LIKE in new:
            likes[id(written)] = new
        else:
            before[key] = written
    return replaced(doc, likes)


def without_provider(doc: dict) -> dict:
    """The container with no provider at the sources whose stages or measures say it already."""
    less = [(s, {k: v for k, v in s.items() if k != "provider"}) for s in ms.written_sources(doc["payload"]).values() if s.get("provider")]
    return replaced(doc, {id(s): new for s, new in less if ms.provider_of(new) == s["provider"]})


def replaced(doc: dict, by: dict[int, dict]) -> dict:
    """The container with other sources in the places of these (by their identity)."""
    def go(node):
        if id(node) in by:
            return by[id(node)]
        return {k: go(v) for k, v in node.items()} if isinstance(node, dict) else [go(x) for x in node] if isinstance(node, list) else node
    return {**doc, "payload": go(doc["payload"])} if by else doc


if __name__ == "__main__":
    import shorten
    sys.exit(shorten.shape_files(short, "a source", __doc__))
