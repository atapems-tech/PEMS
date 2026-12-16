"""SCRUM-1247: remove inline texts that equal the engine's standard text for the same place, so the screens stay the same.

Usage: python -I tools/definitions/drop_default_texts.py <repo> [--write]

Places (the defaults live in PEMS.UI.Abstractions/DefaultTexts.cs and PEMS.Web/Definitions/ValidationMessages.cs; keep the tables below equal to them):
- form: fields[].messages.<rule> equal to the built-in message of that rule (with the field's own limits); the main submitLabel equal to Save.
  In a form with modes, a mode's text is removed only when the form itself has none for that place (else the form's text would apply instead).
- page: the columns of a data grid (a data-grid instance, or the entity-list / related-table / entity-import-review template or component):
  a header equal to the standard header of its key / actions type, a row action label equal to the standard label of its action key.
Kinds component, layout and menu are not touched (another session converts them).
"""
import json, os, sys

R = sys.argv[1]; WRITE = '--write' in sys.argv
SYS = os.path.join(R, 'PEMS.Persistence', 'Definitions', 'System')
SKIP = {'component', 'layout', 'menu'}


def T(en, fa): return {'en': en, 'fa': fa}


SAVE = T('Save', 'ذخیره')
ACTIONS = T('Actions', 'عملیات')
COLUMNS = {
    'status': T('Status', 'وضعیت'), 'code': T('Code', 'کد'), 'isActive': T('Active', 'فعال'), 'title': T('Title', 'عنوان'), 'name': T('Name', 'نام'),
    'description': T('Description', 'توضیحات'), 'priority': T('Priority', 'اولویت'), 'unit': T('Unit', 'واحد'), 'titleFa': T('Title (Persian)', 'عنوان (فارسی)'),
    'titleEn': T('Title (English)', 'عنوان (انگلیسی)'), 'discipline': T('Discipline', 'دیسیپلین'), 'reason': T('Reason', 'دلیل'), 'count': T('Count', 'تعداد'),
    'key': T('Key', 'کلید'), 'tagNumber': T('Tag', 'تگ'), 'number': T('Number', 'شماره'), 'type': T('Type', 'نوع'), 'note': T('Note', 'توضیح'),
    'order': T('Order', 'ترتیب'), 'sortOrder': T('Order', 'ترتیب'), 'date': T('Date', 'تاریخ'), 'project': T('Project', 'پروژه'),
    'equipment': T('Equipment', 'تجهیز'), 'vendor': T('Vendor', 'فروشنده'),
}
ROW_ACTIONS = {
    'edit': T('Edit', 'ویرایش'), 'toggle': T('Activate / deactivate', 'فعال / غیرفعال'), 'open': T('Open', 'باز کردن'), 'delete': T('Delete', 'حذف'),
    'remove': T('Remove', 'حذف'), 'details': T('Details', 'جزئیات'), 'reject': T('Reject', 'رد'), 'approve': T('Approve', 'تأیید'),
    'review': T('Review', 'بازبینی'), 'deactivate': T('Deactivate', 'غیرفعال‌سازی'), 'up': T('Up', 'بالا'), 'down': T('Down', 'پایین'),
}
# ValidationMessages.cs, by the name of the message in FieldMessages
REQUIRED = T('This field is required.', 'این فیلد الزامی است.')
PARAM_MESSAGES = {
    'maxLength': ('maxLength', '{max}', T('At most {max} characters.', 'حداکثر {max} نویسه مجاز است.')),
    'minLength': ('minLength', '{min}', T('At least {min} characters.', 'حداقل {min} نویسه لازم است.')),
    'min': ('min', '{min}', T('The smallest allowed value is {min}.', 'کمترین مقدار مجاز {min} است.')),
    'max': ('max', '{max}', T('The largest allowed value is {max}.', 'بیشترین مقدار مجاز {max} است.')),
}
INVALID = {'number': T('Enter a number.', 'یک عدد وارد کنید.'), 'money': T('Enter a number.', 'یک عدد وارد کنید.'),
           'date': T('Enter a valid date.', 'یک تاریخ معتبر وارد کنید.'), 'dateTime': T('Enter a valid date and time.', 'تاریخ و ساعت معتبر وارد کنید.'),
           'time': T('Enter a valid time.', 'یک ساعت معتبر وارد کنید.')}
FIXED = {'notAllowed': T('Choose one of the listed values.', 'یکی از مقدارهای فهرست را انتخاب کنید.'), 'pattern': T('The value is not in the expected format.', 'قالب مقدار درست نیست.')}
GRID_TEMPLATES = {'entity-list', 'related-table', 'entity-import-review'}
GRID_COMPONENTS = {'data-grid', 'def:entity-list', 'def:related-table', 'def:entity-import-review'}

removed = {}


def count(place): removed[place] = removed.get(place, 0) + 1


def is_text(o): return isinstance(o, dict) and set(o) == {'en', 'fa'}


def field_messages(field, touched_by_mode):
    m = field.get('messages')
    if not isinstance(m, dict): return
    for name in list(m):
        t = m[name]
        if not is_text(t): continue
        want = None
        if name == 'required': want = REQUIRED
        elif name in FIXED: want = FIXED[name]
        elif name == 'invalid': want = INVALID.get(field.get('kind'))
        elif name in PARAM_MESSAGES and not touched_by_mode:
            prop, ph, tpl = PARAM_MESSAGES[name]
            v = field.get(prop)
            if isinstance(v, int) and not isinstance(v, bool): want = {k: s.replace(ph, str(v)) for k, s in tpl.items()}
        if want is not None and t == want: del m[name]; count('form messages.' + name)
    if not m: del field['messages']


def convert_form(p):
    fields = p.get('fields') if isinstance(p.get('fields'), list) else []
    modes = p.get('modes') if isinstance(p.get('modes'), dict) else {}
    touched = set()
    for patch in modes.values():
        if isinstance(patch, dict) and isinstance(patch.get('fields'), dict): touched |= set(patch['fields'])
    for f in fields:
        if isinstance(f, dict): field_messages(f, f.get('name') in touched)
    # a mode's field patch: its messages go only when the field itself has none of that name
    by_name = {f.get('name'): f for f in fields if isinstance(f, dict)}
    for patch in modes.values():
        if not isinstance(patch, dict) or not isinstance(patch.get('fields'), dict): continue
        for name, fp in patch['fields'].items():
            if not isinstance(fp, dict) or not isinstance(fp.get('messages'), dict): continue
            base = by_name.get(name, {}); base_msgs = base.get('messages') if isinstance(base.get('messages'), dict) else {}
            m = fp['messages']
            for k in list(m):
                if k == 'required' and k not in base_msgs and m[k] == REQUIRED: del m[k]; count('form mode messages.required')
            if not m: del fp['messages']
    if p.get('submitLabel') == SAVE: del p['submitLabel']; count('form submitLabel')
    for patch in modes.values():
        if isinstance(patch, dict) and patch.get('submitLabel') == SAVE and 'submitLabel' not in p: del patch['submitLabel']; count('form mode submitLabel')


def grid_columns(cols):
    if not isinstance(cols, list): return
    for c in cols:
        if not isinstance(c, dict) or not isinstance(c.get('key'), str): continue
        want = ACTIONS if c.get('type') == 'actions' else COLUMNS.get(c['key'])
        if want is not None and c.get('header') == want: del c['header']; count('grid column header')
        for a in c.get('actions') or []:
            if isinstance(a, dict) and isinstance(a.get('key'), str) and a.get('label') == ROW_ACTIONS.get(a['key']) and 'label' in a and a['key'] in ROW_ACTIONS:
                del a['label']; count('grid row action label')


def convert_page(node):
    if isinstance(node, dict):
        if node.get('template') in GRID_TEMPLATES and isinstance(node.get('args'), dict): grid_columns(node['args'].get('columns'))
        if node.get('component') in GRID_COMPONENTS:
            for part in ('inputs', 'settings', 'options'):
                if isinstance(node.get(part), dict): grid_columns(node[part].get('columns'))
        for v in node.values(): convert_page(v)
    elif isinstance(node, list):
        for v in node: convert_page(v)


def texts(o):
    if is_text(o): return 1
    if isinstance(o, dict): return sum(texts(v) for v in o.values())
    if isinstance(o, list): return sum(texts(v) for v in o)
    return 0


before = after = size_before = size_after = files_changed = 0
for kind in sorted(os.listdir(SYS)):
    folder = os.path.join(SYS, kind, 'core')
    if kind in SKIP or not os.path.isdir(folder): continue
    for f in sorted(os.listdir(folder)):
        if not f.endswith('.json'): continue
        path = os.path.join(folder, f)
        raw = open(path, encoding='utf-8', newline='').read()
        doc = json.loads(raw)
        size_before += len(raw.encode('utf-8')); before += texts(doc.get('payload'))
        payload = doc.get('payload')
        if kind == 'form' and isinstance(payload, dict): convert_form(payload)
        elif kind == 'page': convert_page(payload)
        n = texts(payload); after += n
        out = json.dumps(doc, ensure_ascii=False, indent=2)
        if raw.endswith('\n'): out += '\n'
        if '\r\n' in raw: out = out.replace('\n', '\r\n')
        changed = json.loads(out) != json.loads(raw)
        if changed:
            files_changed += 1
            if WRITE: open(path, 'w', encoding='utf-8', newline='').write(out)
        size_after += len((out if changed else raw).encode('utf-8'))

print(f'inline texts (kinds in scope): {before} -> {after} (removed {before - after}); size {size_before / 1e6:.2f} MB -> {size_after / 1e6:.2f} MB; files changed {files_changed}')
for k, v in sorted(removed.items(), key=lambda x: -x[1]): print(f'  {k}: {v}')
