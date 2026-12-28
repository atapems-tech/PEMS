"""A key that stands twice in one object of a shipped definition or of the catalog: a reader keeps one of them or fails,
and a merge of two branches can write it."""
import json
import pathlib
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[2]
FILES = [ROOT / 'PEMS.Application/Definitions/definition-catalog.json', *sorted((ROOT / 'PEMS.Persistence/Definitions/System').rglob('*.json'))]


def double_keys(path):
    found = []

    def read(pairs):
        names = [name for name, _ in pairs]
        found.extend(sorted({name for name in names if names.count(name) > 1}))
        return dict(pairs)

    json.loads(path.read_text(encoding='utf-8-sig'), object_pairs_hook=read)
    return found


class DoubleKeys(unittest.TestCase):
    def test_no_key_stands_twice(self):
        self.assertEqual({}, {path.name: keys for path in FILES if (keys := double_keys(path))})


if __name__ == '__main__':
    unittest.main()
