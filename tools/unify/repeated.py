"""The blocks that stand several times in a container; `shared_pieces.py --blocks` lists them."""
from __future__ import annotations

import json
from collections import defaultdict

from shared_pieces import SHARED


def blocks(container: dict, least: int = 8):
    """The blocks of at least `least` values that stand in several places: their size and their pointers, without the ones inside a larger one."""
    places = defaultdict(list)

    def count(node, pointer: str) -> int:
        inner = node.items() if isinstance(node, dict) else enumerate(node) if isinstance(node, list) else ()
        size = 1 + sum(count(v, f"{pointer}/{str(k).replace('~', '~0').replace('/', '~1')}") for k, v in inner)
        if size >= least and isinstance(node, (dict, list)):
            places[json.dumps(node, sort_keys=True, ensure_ascii=False)].append((size, pointer))
        return size
    for section, node in container["payload"].items():
        if section != SHARED:
            count(node, "/" + section)
    found = sorted(((p[0][0], [x[1] for x in p]) for p in places.values() if len(p) > 1), key=lambda f: -f[0] * (len(f[1]) - 1))
    seen: list[str] = []
    for size, pointers in found:
        if not all(any(p.startswith(s + "/") for s in seen) for p in pointers):
            seen += pointers
            yield size, pointers
