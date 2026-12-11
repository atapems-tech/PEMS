// SCRUM-904: a create link docked into the toolbar keeps only its icon; the form dialog it opens still gets a visible heading
// and the dialog is named by it. Runs the two helpers of pems-grid.js on fake elements; Node 18+, no packages.
'use strict';
const fs = require('fs');
const path = require('path');
const vm = require('vm');
const assert = require('assert');

const source = fs.readFileSync(path.join(__dirname, '..', '..', 'PEMS.UI', 'wwwroot', 'pems-grid.js'), 'utf8');
const helper = (name) => {
    const m = source.match(new RegExp('function ' + name + '\\([^)]*\\) \\{.*\\}\\r?\\n'));
    assert.ok(m, name + ' is in pems-grid.js');
    return m[0];
};

const link = (text, attrs) => ({ textContent: text, getAttribute: (n) => (attrs || {})[n] || null });
const filled = [];
const context = {
    window: {},
    tpl: (name, values) => { filled.push({ name, values }); const a = {}; return { attrs: a, setAttribute(n, v) { a[n] = v; } }; },
};
vm.createContext(context);
vm.runInContext(helper('linkLabel') + helper('formDialog'), context);

// a link that still shows its text
assert.strictEqual(context.linkLabel(link('  New product ', { title: 'ignored' })), 'New product');
// a docked link: text cleared, the label kept in aria-label (and title)
assert.strictEqual(context.linkLabel(link('', { 'aria-label': 'محصول جدید', title: 'محصول جدید' })), 'محصول جدید');
assert.strictEqual(context.linkLabel(link('', { title: 'New product' })), 'New product');
assert.strictEqual(context.linkLabel(link('', {})), '');
assert.strictEqual(context.linkLabel(null), '');

// the dialog shows the heading and is named by it
const dialog = context.formDialog('New product');
// the values object is made in the vm realm (other prototype), so compare it as JSON
assert.strictEqual(JSON.stringify(filled.pop()), JSON.stringify({ name: 'dg-modal', values: { title: 'New product' } }));
assert.strictEqual(dialog.attrs['aria-label'], 'New product');
// no label: no empty name is set
const plain = context.formDialog('');
assert.strictEqual(plain.attrs['aria-label'], undefined);

console.log('pems-grid dialog heading: ok');
