// The conditions of a stored form (pems-form-rules.js) on fake elements: what is shown, required and typed. A field may be called as a member of the
// browser's own collection of controls ("item", "length"): it is still the field.
'use strict';
const assert = require('assert');
const page = require('./page.js');

const input = (value) => ({ tagName: 'INPUT', type: 'text', value, readOnly: false, hasAttribute: () => false });
let asked = null;   // a text area shown as rows takes the requirement itself: the browser cannot point at a hidden control
// a Jalali date posts a hidden input; a person sees the one beside it
const dueShown = { ...input(''), getAttribute: (name) => (name === 'data-pems-date-target' ? '#due-iso' : null) };
const due = { ...input(''), type: 'hidden', hasAttribute: (name) => name === 'data-pems-date-iso' };
const controls = { due, item: input('reissue'), kind: input('set-field'), own: input(''), rows: { ...input(''), pemsRequire: (on) => { asked = on; } }, roles: input(''), agreed: [false, true].map((checked) => ({ ...input(''), type: 'checkbox', checked })) };
const elements = { length: 6, item: () => null, namedItem: (name) => (Object.prototype.hasOwnProperty.call(controls, name) ? controls[name] : null) };
const cells = {}, listeners = {}, attributes = {
    'data-pems-rules': JSON.stringify({
        user: {}, request: {},
        fields: [
            { name: 'item', kind: 'text' }, { name: 'kind', kind: 'select' }, { name: 'agreed', kind: 'checkbox' }, { name: 'gone', kind: 'text' },
            { name: 'own', kind: 'textArea', visible: "values.kind == 'set-field' and values.item == 'reissue'", requiredWhen: "values.kind == 'set-field'" },
            { name: 'due', kind: 'datetime', requiredWhen: "values.kind == 'notify'", readOnlyWhen: "values.kind == 'set-field'" },
            { name: 'rows', kind: 'textArea', requiredWhen: "values.kind == 'notify'" },
            { name: 'roles', kind: 'text', visible: "values.kind == 'notify' and values.agreed == true" },
        ],
    }),
};
const form = {
    elements,
    getAttribute: (name) => (name in attributes ? attributes[name] : null),
    setAttribute: (name, value) => { attributes[name] = value; },
    addEventListener: (name, run) => { listeners[name] = run; },
    querySelector: (s) => (cells[/data-field="(\w+)"/.exec(s)[1]] ||= { hidden: false, classList: { toggle(name, on) { this[name] = on; } } }),
};
const context = {
    Promise, Intl, jalaliDatepicker: { startWatch() {} },
    document: {
        addEventListener() {}, readyState: 'complete', documentElement: { lang: 'en' }, body: {}, querySelector: (s) => (s === '#due-iso' ? due : null),
        querySelectorAll: (s) => (s.startsWith('form') ? [form] : [dueShown]) },
    MutationObserver: function () { this.observe = () => {}; },
};
context.window = context;
page.run(context, 'pems-expr-values.js', 'pems-expr-functions.js', 'pems-expr-parse.js', 'pems-expr.js', 'pems-date.js', 'pems-form-rules.js');

assert.deepStrictEqual([cells.own.hidden, controls.own.required], [false, true]);
assert.deepStrictEqual([cells.roles.hidden, asked], [true, false]);
assert.deepStrictEqual([dueShown.required, dueShown.readOnly, cells.due.classList['is-required']], [false, true, false]);

controls.kind.value = 'notify';
listeners.change();
assert.deepStrictEqual([cells.own.hidden, controls.own.required, cells.roles.hidden], [true, false, false]);
assert.deepStrictEqual([asked, controls.rows.required], [true, undefined]);
assert.deepStrictEqual([dueShown.required, dueShown.readOnly, due.required, cells.due.classList['is-required']], [true, false, undefined, true]);
console.log('pems-form-rules: ok');
