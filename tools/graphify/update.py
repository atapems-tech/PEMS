"""Update the code graph, prune extractor stubs and add the UI component registry links (ADR-0013) in one step: python tools/graphify/update.py

At the START of a large task (a refactor over many files, an audit, a new engine), not after a step and not for a small task: about 2 to 4 minutes, no model
and no tokens. The graph is one for all worktrees, in the folder git shares between them, so nothing of it is ever committed."""
import os
import pathlib
import subprocess
import sys

root = pathlib.Path(__file__).resolve().parents[2]
shared = subprocess.run(["git", "rev-parse", "--path-format=absolute", "--git-common-dir"], cwd=root, capture_output=True, encoding="utf-8", check=True).stdout.strip()
out = pathlib.Path(os.environ.setdefault("GRAPHIFY_OUT", str(pathlib.Path(shared) / "graphify-out")))
# "graphify" is an extensionless launcher script that Windows cannot start from Python; the module runs the same code with this interpreter
steps = [["-m", "graphify", "update", ".", "--force"], *([str(root / "tools" / "graphify" / step), str(out / "graph.json")] for step in ("prune.py", "ui_links.py"))]
for step in steps:
    code = subprocess.call([sys.executable, *step], cwd=root)
    if code != 0:
        sys.exit(code)
print(f'ask it: graphify path "A" "B" --graph "{out / "graph.json"}"; for one class: python tools/definitions/where.py <Class>')
