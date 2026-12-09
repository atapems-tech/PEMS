"""SCRUM-1217 (guideline 10 section 0.4a): convert stored definitions from one "options" list per rendered component to
"settings" (how it looks and behaves) and "inputs" (what it shows), with the same sorting as ComponentSettings.Split in C#
(PEMS.UI.Abstractions/component-settings.json). Idempotent: an already converted file is left as it is.

    python tools/definitions/split_settings_inputs.py [folder]      (default PEMS.Persistence/Definitions)
"""
import glob, json, os, sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
CFG = json.load(open(os.path.join(ROOT, 'PEMS.UI.Abstractions', 'component-settings.json'), encoding='utf-8'))
SHARED, NAMES, COMPS = set(CFG['shared']), set(CFG['settings']), CFG.get('components', {})


def is_setting(component, option):
    own = COMPS.get(component, {})
    if option in own.get('settings', []): return True
    if option in own.get('inputs', []): return False
    return option in SHARED or option in NAMES


def split(node):
    count = 0
    if isinstance(node, list):
        for item in node: count += split(item)
    elif isinstance(node, dict):
        component, options = node.get('component'), node.get('options')
        if isinstance(component, str) and isinstance(options, dict):
            ref = component.startswith('def:')
            settings = {k: v for k, v in options.items() if not ref and is_setting(component, k)}
            inputs = {k: v for k, v in options.items() if k not in settings}
            rebuilt = {}
            for k, v in node.items():
                if k != 'options': rebuilt[k] = v; continue
                if settings: rebuilt['settings'] = settings
                if inputs: rebuilt['inputs'] = inputs
            node.clear(); node.update(rebuilt); count += 1
        for v in list(node.values()): count += split(v)
    return count


def main(folder):
    files = changed = instances = 0
    for path in glob.glob(os.path.join(folder, '**', '*.json'), recursive=True):
        raw = open(path, encoding='utf-8-sig').read()
        if '"options"' not in raw: continue
        files += 1
        text = raw.replace('\r\n', '\n')
        data = json.loads(text)
        indent = next((i for i in (2, 4) if json.dumps(data, indent=i, ensure_ascii=False) == text.rstrip('\n')), 2)
        n = split(data)
        if not n: continue
        out = json.dumps(data, indent=indent, ensure_ascii=False) + ('\n' if text.endswith('\n') else '')
        if '\r\n' in raw: out = out.replace('\n', '\r\n')
        open(path, 'w', encoding='utf-8', newline='').write(out)
        changed += 1; instances += n
    print(f'{files} files with options, {changed} converted, {instances} rendered components split')


if __name__ == '__main__':
    main(sys.argv[1] if len(sys.argv) > 1 else os.path.join(ROOT, 'PEMS.Persistence', 'Definitions'))
