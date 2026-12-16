"""SCRUM-767: turns source/stepN/*.json (the shape of PEMS.Persistence/Definitions/System) into the definition import files
(format pems.definitions/1) that the definition workbench of the vendor instance imports. The content hash is the one of
DefinitionService: SHA-256 (lower-case hex) of the payload as compact JSON with the property names sorted (ordinal).
Run: python make_import_files.py   (no build; standard library only)"""
import hashlib, json, pathlib, sys

HERE = pathlib.Path(__file__).resolve().parent

def canonical(payload):
    # property names sorted ordinal, compact, non-ASCII kept (UnsafeRelaxedJsonEscaping); the sources use no control or format characters
    return json.dumps(payload, ensure_ascii=False, sort_keys=True, separators=(",", ":"))

def check(text, where):
    for ch in text:
        if ord(ch) < 0x20 or 0x200B <= ord(ch) <= 0x200F or ord(ch) in (0x2028, 0x2029, 0xFEFF):
            sys.exit(f"{where}: U+{ord(ch):04X} would be escaped by the server; the content hash would not match")

for step in sorted(p for p in (HERE / "source").iterdir() if p.is_dir()):
    items = []
    for f in sorted(step.glob("*.json")):
        d = json.loads(f.read_text(encoding="utf-8"))
        c = canonical(d["payload"])
        check(c, f.name)
        items.append({"kind": d["kind"], "key": d["key"], "appKey": d.get("appKey", "core"), "title": d["title"],
                      "description": d.get("description"), "payload": d["payload"],
                      "contentHash": hashlib.sha256(c.encode("utf-8")).hexdigest(), "versionNumber": d.get("version", 1)})
    out = HERE / f"rehearsal-767-{step.name}.pems-definitions.json"
    out.write_text(json.dumps({"format": "pems.definitions/1", "exportedAt": "2026-12-09T00:00:00Z", "items": items}, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
    print(out.name, len(items), "items")
