"""Typed Baseline screen audit (owner decision 2026-12-02): compares every baseline view (commit 1cb3670a) with the current
definition its old address routes to, and lists what the baseline showed that the current screen does not.

Usage: python tools/rebaseline/screen-audit.py [--baseline 1cb3670a] [--out docs/audit-snapshots/SCRUM-900]

Static and offline (git show + the definition files). For each baseline view (with the partials it includes) it collects:
visible texts (Localizer keys -> English text of the baseline resource file), shown model properties (@Model.X, asp-for, item.X),
tabs, modals, charts, view scripts; and for the current page (plus the /f/ forms it opens) the English texts, the keys and
values, and the tabs. A baseline text or property that the current definition does not contain is a candidate loss; the
browser comparison of the rebaselining Task decides. Output: screen-drift-audit.md (per module and screen) and .json.
"""
import argparse, difflib, json, os, re, subprocess, sys, glob, collections
import xml.etree.ElementTree as ET

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
DEFS = os.path.join(ROOT, 'PEMS.Persistence', 'Definitions', 'System')


def git(*a):
    return subprocess.run(['git', *a], cwd=ROOT, capture_output=True, text=True, encoding='utf-8', errors='replace').stdout


def resx(rev, path):
    root = ET.fromstring(git('show', f'{rev}:{path}').lstrip('﻿'))
    return {d.get('name'): (d.findtext('value') or '') for d in root.iter('data')}


def norm(s):
    s = re.sub(r'\{\d+\}', ' ', s or '').lower()
    return re.sub(r'[^0-9a-z؀-ۿ]+', ' ', s).strip()


GENERIC = set(norm(x) for x in '''save cancel back edit delete close search export excel new create view details actions action status
yes no ok submit reset filter filters clear all none more more actions refresh print download upload previous next page of total
loading name code description title date type notes remarks open add remove apply confirm select'''.split('\n') for x in [x])
GENERIC |= set(norm(w) for w in 'save cancel back edit delete close search export new create view details actions action status yes no ok submit reset filter clear all none refresh print download upload previous next add remove apply confirm select open'.split())

PROP_IGNORE = {'id', 'count', 'any', 'value', 'length', 'tostring', 'hasvalue', 'name', 'items', 'model', 'key', 'title'}


def view_files(rev):
    files = [f for f in git('ls-tree', '-r', '--name-only', rev, '--', 'PEMS.Web').splitlines() if f.endswith('.cshtml')]
    return files


def features(rev, path, files, loc, depth=0, seen=None):
    seen = seen if seen is not None else set()
    if path in seen or depth > 2:
        return collections.defaultdict(set)
    seen.add(path)
    src = git('show', f'{rev}:{path}')
    f = collections.defaultdict(set)
    for k in re.findall(r'Localizer\["([A-Za-z0-9_.]+)"\]', src):
        if k in loc and loc[k].strip():
            f['texts'].add((k, loc[k].strip()))
    for p in re.findall(r'@Model\.([A-Z][A-Za-z0-9]+)', src) + re.findall(r'asp-for="([A-Za-z0-9.]+)"', src) + re.findall(r'\b(?:item|row|x|r|d|i|e)\.([A-Z][A-Za-z0-9]+)', src):
        p = p.split('.')[-1]
        if p.lower() not in PROP_IGNORE:
            f['props'].add(p)
    f['tabs'] |= set(re.findall(r'(?:data-bs-target|href|aria-controls)="#?([A-Za-z0-9_-]+)"[^>]*(?:data-bs-toggle="(?:tab|pill)"|role="tab")', src))
    f['tabs'] |= set(re.findall(r'(?:data-bs-toggle="(?:tab|pill)"|role="tab")[^>]*(?:data-bs-target|href|aria-controls)="#?([A-Za-z0-9_-]+)"', src))
    f['tabs'] |= set(re.findall(r'<pems-(?:nav-)?tab\b[^>]*(?:target|key|id)="#?([A-Za-z0-9_-]+)"', src))
    f['modals'] |= set(re.findall(r'id="([A-Za-z0-9_-]*[Mm]odal[A-Za-z0-9_-]*)"', src))
    if re.search(r'<canvas|pems-chart|Chart\(', src):
        f['charts'].add('chart')
    f['scripts'] |= set(re.findall(r'src="~/js/(?:views/)?([A-Za-z0-9_.-]+\.js)"', src))
    f['actions'] |= set(re.findall(r'asp-action="([A-Za-z0-9]+)"', src))
    folder = os.path.dirname(path)
    for name in set(re.findall(r'(?:partial name=|PartialAsync\(|Partial\()"([A-Za-z0-9_./~-]+)"', src)):
        base = os.path.basename(name).replace('.cshtml', '') + '.cshtml'
        cands = [folder + '/' + base] + [x for x in files if x.endswith('/Shared/' + base)]
        for c in cands:
            if c in files:
                sub = features(rev, c, files, loc, depth + 1, seen)
                for k, v in sub.items():
                    f[k] |= v
                break
    return f


def load_defs(kind):
    out = {}
    for p in glob.glob(os.path.join(DEFS, kind, 'core', '*.json')):
        d = json.load(open(p, encoding='utf-8'))
        out[d['key']] = d
    return out


def walk(node, texts, tokens, tabs, links):
    if isinstance(node, dict):
        if 'en' in node and isinstance(node['en'], str):
            texts.add(norm(node['en']))
        if isinstance(node.get('tab'), dict) and node['tab'].get('key'):
            tabs.add(node['tab']['key'])
        for k, v in node.items():
            tokens.add(k.lower())
            walk(v, texts, tokens, tabs, links)
    elif isinstance(node, list):
        for v in node:
            walk(v, texts, tokens, tabs, links)
    elif isinstance(node, str):
        for t in re.split(r'[^A-Za-z0-9]+', node):
            if t:
                tokens.add(t.lower())
        links |= set(re.findall(r'/f/([a-z0-9-]+)', node))


def current(target, pages, forms):
    texts, tokens, tabs, links = set(), set(), set(), set()
    kind, key = target.strip('/').split('/')[0], target.strip('/').split('/')[1].split('?')[0] if '/' in target.strip('/') else ''
    d = pages.get(key) if kind == 'p' else forms.get(key) if kind == 'f' else None
    if d is None:
        return None
    walk(d, texts, tokens, tabs, links)
    for fk in list(links):
        if fk in forms:
            walk(forms[fk], texts, tokens, set(), set())
    return {'key': f'{kind}/{key}', 'texts': texts, 'tokens': tokens, 'tabs': tabs, 'forms': sorted(links)}


def present(text, cur_texts):
    n = norm(text)
    if not n or n in GENERIC or len(n) < 3:
        return True
    if n in cur_texts:
        return True
    for c in cur_texts:
        if n in c or (len(c) > 6 and c in n):
            return True
    return bool(difflib.get_close_matches(n, list(cur_texts), n=1, cutoff=0.82))


def routes():
    out = []
    for p in glob.glob(os.path.join(DEFS, 'route', 'core', '*.json')):
        d = json.load(open(p, encoding='utf-8'))
        out.append((d['payload']['pattern'], d['payload']['target']))
    return out


def match(view, rts):
    parts = view.split('/')
    if parts[1] == 'Areas':
        area, ctrl, action = parts[2], parts[4], parts[5][:-7]
        segs = [area, ctrl]
    else:
        area, ctrl, action = None, parts[2], parts[3][:-7]
        segs = [ctrl]
    best = None
    for pat, tgt in rts:
        ps = [s for s in pat.split('/') if s]
        if [s.lower() for s in ps[:len(segs)]] != [s.lower() for s in segs]:
            continue
        rest = ps[len(segs):]
        score = None
        if rest and rest[0].lower() == action.lower():
            score = 3
        elif action.lower() == 'index' and (not rest or rest[0].startswith('{')):
            score = 2 if not rest else 1
        elif rest and rest[0].startswith('{*'):
            score = 0
        if score is not None and (best is None or score > best[0]):
            best = (score, tgt)
    return best[1] if best else None


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--baseline', default='1cb3670a')
    ap.add_argument('--out', default=os.path.join(ROOT, 'docs', 'audit-snapshots', 'SCRUM-900'))
    a = ap.parse_args()
    loc = resx(a.baseline, 'PEMS.Web/Resources/SharedResource.resx')
    files = view_files(a.baseline)
    views = [f for f in files if '/Shared/' not in f and not os.path.basename(f).startswith('_')
             and (re.fullmatch(r'PEMS\.Web/Views/[^/]+/[^/]+\.cshtml', f) or re.fullmatch(r'PEMS\.Web/Areas/[^/]+/Views/[^/]+/[^/]+\.cshtml', f))]
    pages, forms, rts = load_defs('page'), load_defs('form'), routes()
    rows = []
    for v in sorted(views):
        f = features(a.baseline, v, files, loc)
        tgt = match(v, rts)
        cur = current(tgt, pages, forms) if tgt and tgt.startswith(('/p/', '/f/')) else None
        row = {'view': v.replace('PEMS.Web/', ''), 'target': tgt, 'current': cur['key'] if cur else None,
               'baselineTexts': len(f['texts']), 'baselineTabs': sorted(f['tabs']), 'baselineModals': sorted(f['modals']),
               'charts': bool(f['charts']), 'scripts': sorted(f['scripts'])}
        if cur:
            row['missingTexts'] = sorted({t for k, t in f['texts'] if not present(t, cur['texts'])})
            row['missingProps'] = sorted({p for p in f['props'] if p.lower() not in cur['tokens']})
            row['currentTabs'] = sorted(cur['tabs'])
            row['currentForms'] = cur['forms']
        rows.append(row)
    os.makedirs(a.out, exist_ok=True)
    json.dump(rows, open(os.path.join(a.out, 'screen-drift-audit.json'), 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
    write_md(rows, os.path.join(a.out, 'screen-drift-audit.md'), a.baseline)
    print(len(rows), 'views;', sum(1 for r in rows if r.get('current')), 'mapped')


def module(view):
    p = view.split('/')
    return (p[1] + '/' + p[3]) if p[0] == 'Areas' else p[1]


def write_md(rows, path, rev):
    by = collections.defaultdict(list)
    for r in rows:
        by[module(r['view'])].append(r)
    L = ['# Typed Baseline screen audit', '',
         f'Generated by `tools/rebaseline/screen-audit.py` from baseline `{rev}` and the current definitions. Static comparison: a missing '
         'text or property is a **candidate loss** (a label, column, field, tab, action, banner or message the baseline showed) that the '
         'rebaselining Task confirms in the browser and restores through engines, components and inputs (types, sizes and other inputs). '
         'Tab counts compare baseline tab panes with current page tabs. Views without a current address are listed as unmapped.', '',
         '| Module | Views | Mapped | Candidate missing texts | Candidate missing properties | Views with fewer tabs |', '|---|---|---|---|---|---|']
    for m in sorted(by):
        rs = by[m]
        L.append(f"| {m} | {len(rs)} | {sum(1 for r in rs if r.get('current'))} | {sum(len(r.get('missingTexts', [])) for r in rs)} | "
                 f"{sum(len(r.get('missingProps', [])) for r in rs)} | {sum(1 for r in rs if r.get('current') and len(r['currentTabs']) < len(r['baselineTabs']))} |")
    L.append('')
    for m in sorted(by):
        L += [f'## {m}', '']
        for r in by[m]:
            L.append(f"### {r['view']} -> {r['current'] or ('unmapped' if not r['target'] else r['target'])}")
            if not r.get('current'):
                L += ['', f"Baseline texts {r['baselineTexts']}, tabs {len(r['baselineTabs'])}, modals {len(r['baselineModals'])}, scripts {', '.join(r['scripts']) or '-'}.", '']
                continue
            L.append('')
            L.append(f"- Tabs: baseline {len(r['baselineTabs'])} ({', '.join(r['baselineTabs']) or '-'}), current {len(r['currentTabs'])} ({', '.join(r['currentTabs']) or '-'})")
            if r['baselineModals']:
                L.append(f"- Baseline dialogs: {', '.join(r['baselineModals'])}; current forms: {', '.join(r['currentForms']) or '-'}")
            if r['charts']:
                L.append('- Baseline has a chart')
            if r['scripts']:
                L.append(f"- Baseline view scripts: {', '.join(r['scripts'])}")
            if r['missingProps']:
                L.append(f"- Candidate missing properties ({len(r['missingProps'])}): {', '.join(r['missingProps'])}")
            if r['missingTexts']:
                L.append(f"- Candidate missing texts ({len(r['missingTexts'])}): " + '; '.join(t.replace('|', '/') for t in r['missingTexts']))
            L.append('')
    open(path, 'w', encoding='utf-8', newline='\n').write('\n'.join(L) + '\n')


if __name__ == '__main__':
    main()
