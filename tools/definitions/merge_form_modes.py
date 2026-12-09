"""SCRUM-1225: merge each {base}-create / {base}-edit form pair into one form {base} with modes.

Usage: python -I tools/definitions/merge_form_modes.py <repo> [--write] [--report out.json]
A second pass (run once, 2026-12-09) gave the links the first pass left on an old key an explicit formMode (editUrl: the plain key).
Without --write it only reports. Every merged form is checked: applying each mode gives back the original payload (apart from "id"),
so the screens stay the same. Pairs that cannot be expressed exactly are skipped and listed.
"""
import copy, json, os, re, sys, collections

R = sys.argv[1]
WRITE = '--write' in sys.argv
SYS = os.path.join(R, 'PEMS.Persistence', 'Definitions', 'System')
FORMS = os.path.join(SYS, 'form', 'core')


def load(p):
    with open(p, encoding='utf-8') as f:
        return json.load(f)


def dump(p, obj):
    with open(p, 'w', encoding='utf-8', newline='\n') as f:
        f.write(json.dumps(obj, ensure_ascii=False, indent=2) + '\n')


# ---- the engine's Apply, in Python (PEMS.Application/Definitions/FormModes.cs) ----
FIXED = {'id', 'permission', 'modes'}


def merge_patch(target, name, value):
    if value is None:
        target.pop(name, None); return
    if isinstance(value, dict) and isinstance(target.get(name), dict):
        for k, v in value.items(): merge_patch(target[name], k, v)
        return
    target[name] = copy.deepcopy(value)


def apply(payload, mode):
    if not isinstance(payload.get('modes'), dict): return payload
    r = copy.deepcopy(payload); modes = r.pop('modes')
    patch = modes.get(mode)
    if not isinstance(patch, dict): return r
    for name, value in patch.items():
        if name in FIXED: continue
        if name == 'fields':
            if not isinstance(value, dict) or not isinstance(r.get('fields'), list): continue
            out = []
            for f in r['fields']:
                n = f.get('name') if isinstance(f, dict) else None
                if n in value:
                    if value[n] is None: continue
                    if isinstance(value[n], dict):
                        for k, v in value[n].items(): merge_patch(f, k, v)
                out.append(f)
            r['fields'] = out
            continue
        merge_patch(r, name, value)
    return r


# ---- merging ----
def union_order(a, b):
    """The names of a and b in one order that keeps the order of each; None when they conflict."""
    if [x for x in a if x in b] != [x for x in b if x in a]: return None
    out, i, j = [], 0, 0
    while i < len(a) or j < len(b):
        if i < len(a) and a[i] not in b: out.append(a[i]); i += 1
        elif j < len(b) and b[j] not in a: out.append(b[j]); j += 1
        else: out.append(a[i]); i += 1; j += 1
    return out


def split(c, e):
    """base, create patch, edit patch for two objects (top level only)."""
    base, pc, pe = {}, {}, {}
    for k in list(dict.fromkeys(list(c) + list(e))):
        if k in c and k in e and c[k] == e[k]: base[k] = copy.deepcopy(c[k])
        else:
            if k in c: pc[k] = copy.deepcopy(c[k])
            if k in e: pe[k] = copy.deepcopy(e[k])
    return base, pc, pe


def merge_pair(b, cdoc, edoc):
    c, e = cdoc['payload'], edoc['payload']
    if c.get('permission') != e.get('permission'): return None, 'permission differs'
    cf = {f['name']: f for f in c.get('fields', [])}; ef = {f['name']: f for f in e.get('fields', [])}
    if len(cf) != len(c.get('fields', [])) or len(ef) != len(e.get('fields', [])): return None, 'duplicate field names'
    order = union_order(list(cf), list(ef))
    if order is None: return None, 'field order conflicts'
    ctop = {k: v for k, v in c.items() if k not in ('fields', 'id')}
    etop = {k: v for k, v in e.items() if k not in ('fields', 'id')}
    base, mc, me = split(ctop, etop)
    for k in list(mc) + list(me):   # a property only one mode has must be removed in the other mode... merge patch adds, so the other mode simply lacks it
        pass
    fields, fc, fe = [], {}, {}
    for n in order:
        if n in cf and n in ef:
            fb, pc, pe = split(cf[n], ef[n])
            fields.append(fb)
            # a property the other mode lacks: the base lacks it too, so a mode that lacks it needs nothing
            if pc: fc[n] = pc
            if pe: fe[n] = pe
        elif n in cf:
            fields.append(copy.deepcopy(cf[n])); fe[n] = None
        else:
            fields.append(copy.deepcopy(ef[n])); fc[n] = None
    payload = {'id': b}
    payload.update(base)
    payload['fields'] = fields
    if fc: mc['fields'] = fc
    if fe: me['fields'] = fe
    modes = {}
    if mc: modes['create'] = mc
    if me: modes['edit'] = me
    payload['modes'] = modes or {'create': {}, 'edit': {}}
    # the identity check: each mode gives the original form back
    for mode, orig in (('create', c), ('edit', e)):
        got = apply(payload, mode); got.pop('id', None); got.pop('pageTitle', None)
        want = {k: v for k, v in orig.items() if k != 'id'}
        if json.dumps(got, sort_keys=True, ensure_ascii=False) != json.dumps(want, sort_keys=True, ensure_ascii=False): return None, f'{mode} does not round-trip'
    # the page title was the definition title; with modes it is the payload title of the mode, or its pageTitle when the two differ
    for mode, doc in (('create', cdoc), ('edit', edoc)):
        if doc.get('title') != doc['payload'].get('title'):
            if 'pageTitle' in doc['payload']: return None, f'{mode}: pageTitle already used'
            payload['modes'].setdefault(mode, {})['pageTitle'] = copy.deepcopy(doc['title'])
    extra = set(cdoc) | set(edoc) - {'kind', 'key', 'appKey', 'version', 'title', 'description', 'payload'}
    if extra - {'kind', 'key', 'appKey', 'version', 'title', 'description', 'payload'}: return None, 'envelope has more properties'
    ct, et = cdoc['title'], edoc['title']
    envelope = {
        'kind': 'form', 'key': b, 'appKey': cdoc.get('appKey', 'core'), 'version': 1,
        'title': ct,
        'description': {'en': f"{ct.get('en', '')} / {et.get('en', '')} (one form, create and edit modes)",
                        'fa': f"{ct.get('fa', '')} / {et.get('fa', '')} (یک فرم، حالت ایجاد و ویرایش)"},
        'payload': payload,
    }
    return envelope, None


def main():
    files = sorted(f[:-5] for f in os.listdir(FORMS) if f.endswith('.json'))
    before = len(files)
    pairs = [k[:-7] for k in files if k.endswith('-create') and k[:-7] + '-edit' in files]
    merged, skipped = {}, {}
    for b in pairs:
        if b in files: skipped[b] = 'the merged key exists'; continue
        env, why = merge_pair(b, load(os.path.join(FORMS, b + '-create.json')), load(os.path.join(FORMS, b + '-edit.json')))
        if env is None: skipped[b] = why
        else: merged[b] = env

    # ---- references: /f/{old} in every definition, "form": "{old}" in menus ----
    old_create = {b + '-create': b for b in merged}; old_edit = {b + '-edit': b for b in merged}
    keys = sorted(list(old_create) + list(old_edit), key=len, reverse=True)
    url = re.compile(r'/f/(' + '|'.join(map(re.escape, keys)) + r')(?![a-z0-9._-])([^"\s]*)') if keys else None
    menu = re.compile(r'("form"\s*:\s*")(' + '|'.join(map(re.escape, keys)) + r')(")') if keys else None
    repointed = collections.Counter(); kept = collections.Counter(); touched = collections.defaultdict(list)

    def repl_url(m):
        key, rest = m.group(1), m.group(2)
        if 'id=' in rest or FORM_MODE in rest: kept['url ' + key.rsplit('-', 1)[1]] += 1; return m.group(0)   # the alias keeps the mode
        if key in old_create and not rest.startswith('/'): repointed['url create'] += 1; return '/f/' + old_create[key] + rest
        if key in old_edit and rest.startswith('/'): repointed['url edit'] += 1; return '/f/' + old_edit[key] + rest
        kept['url ' + key.rsplit('-', 1)[1]] += 1; return m.group(0)

    def repl_menu(m):
        if m.group(2) in old_create: repointed['menu create'] += 1; return m.group(1) + old_create[m.group(2)] + m.group(3)
        kept['menu edit'] += 1; return m.group(0)

    for kind in sorted(os.listdir(SYS)):
        folder = os.path.join(SYS, kind, 'core')
        if not os.path.isdir(folder) or not url: continue
        for f in sorted(os.listdir(folder)):
            if not f.endswith('.json'): continue
            if kind == 'form' and (f[:-5] in old_create or f[:-5] in old_edit): continue   # deleted below
            p = os.path.join(folder, f)
            with open(p, encoding='utf-8') as fh: t = fh.read()
            n = url.sub(repl_url, t)
            if kind == 'menu': n = menu.sub(repl_menu, n)
            if n != t:
                touched[kind].append(f[:-5])
                if WRITE:
                    with open(p, 'w', encoding='utf-8', newline='') as fh: fh.write(n)

    if WRITE:
        for b, env in merged.items():
            dump(os.path.join(FORMS, b + '.json'), env)
            os.remove(os.path.join(FORMS, b + '-create.json')); os.remove(os.path.join(FORMS, b + '-edit.json'))
    after = len([f for f in os.listdir(FORMS) if f.endswith('.json')])

    print(f'forms before: {before} (create {sum(k.endswith("-create") for k in files)}, edit {sum(k.endswith("-edit") for k in files)}), pairs {len(pairs)}')
    print(f'merged: {len(merged)}  skipped: {len(skipped)}')
    for b, why in sorted(skipped.items()): print('  skip', b, '-', why)
    print('identical field sets merged:', sum(1 for b, env in merged.items() if 'fields' not in env['payload']['modes'].get('create', {}) and 'fields' not in env['payload']['modes'].get('edit', {})))
    print('references repointed:', dict(repointed), ' kept on the old key (alias):', dict(kept))
    for kind, fs in touched.items(): print(f'  {kind}: {len(fs)} files')
    print(f'forms after: {after if WRITE else before - len(merged)}' + ('' if WRITE else ' (expected)'))
    if '--report' in sys.argv:
        with open(sys.argv[sys.argv.index('--report') + 1], 'w', encoding='utf-8') as fh:
            json.dump({'touched': touched, 'merged': sorted(merged), 'skipped': skipped}, fh, indent=1)


FORM_MODE = 'formMode='
main()
