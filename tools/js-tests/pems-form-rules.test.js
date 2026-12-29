// The conditions of a stored form (pems-form-rules.js) on fake elements: what is shown, required and typed. A field may be called as a member of the
// browser's own collection of controls ("item", "length"): it is still the field.
'use strict';
const assert = require('assert');
const page = require('./page.js');

const input = (value) => ({ tagName: 'INPUT', type: 'text', value });
let asked = null;   // a text area shown as rows takes the requirement itself: the browser cannot point at a hidden control
const controls = { item: input('reissue'), kind: input('set-field'), own: input(''), rows: { ...input(''), pemsRequire: (on) => { asked = on; } }, roles: input(''), agreed: [{ type: 'checkbox', checked: false }, { type: 'checkbox', checked: true }] };
const elements = { length: 6, item: () => null, namedItem: (name) => (Object.prototype.hasOwnProperty.call(controls, name) ? controls[name] : null) };
const cells = {}, listeners = {}, attributes = {
    'data-pems-rules': JSON.stringify({
        user: {}, request: {},
        fields: [
            { name: 'item', kind: 'text' }, { name: 'kind', kind: 'select' }, { name: 'agreed', kind: 'checkbox' }, { name: 'gone', kind: 'text' },
            { name: 'own', kind: 'textArea', visible: "values.kind == 'set-field' and values.item == 'reissue'", requiredWhen: "values.kind == 'set-field'" },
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
    querySelector: (s) => (cells[/data-field="(\w+)"/.exec(s)[1]] ||= { hidden: false }),
};
const context = {
    Promise,
    document: { readyState: 'complete', documentElement: { lang: 'en' }, body: {}, querySelector: () => null, querySelectorAll: () => [form] },
    MutationObserver: function () { this.observe = () => {}; },
};
context.window = context;
page.run(context, 'pems-expr-values.js', 'pems-expr-functions.js', 'pems-expr-parse.js', 'pems-expr.js', 'pems-form-rules.js');

assert.deepStrictEqual([cells.own.hidden, controls.own.required], [false, true]);
assert.deepStrictEqual([cells.roles.hidden, asked], [true, false]);

controls.kind.value = 'notify';
listeners.change();
assert.deepStrictEqual([cells.own.hidden, controls.own.required, cells.roles.hidden], [true, false, false]);
assert.deepStrictEqual([asked, controls.rows.required], [true, undefined]);
console.log('pems-form-rules: ok');
