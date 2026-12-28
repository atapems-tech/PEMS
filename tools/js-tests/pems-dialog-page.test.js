// A page in the dialog: its heading and name, which links open there, and where a form's answer goes. Runs pems-dialog.js on fake elements.
'use strict';
const assert = require('assert');
const page = require('./page.js');

const listeners = {};
let assigned = null, reloads = 0, modal = null;
function element(attrs) {
    const on = {};
    return {
        attrs: attrs || {}, on, dataset: {}, style: {},
        getAttribute(n) { return n in this.attrs ? this.attrs[n] : null; }, setAttribute(n, v) { this.attrs[n] = v; }, hasAttribute(n) { return n in this.attrs; },
        addEventListener(type, run) { on[type] = run; }, matches: () => false, closest: () => null, focus() { this.focused = true; }, remove() { this.removed = true; },
    };
}
const location = { origin: 'http://host', pathname: '/p/list', assign: (url) => { assigned = url; }, reload: () => { reloads++; } };
const window = { location, innerHeight: 800 };
window.self = window.top = window;
window.PemsTemplate = {
    clone: (name) => { modal = element(); modal.name = name; const parts = { frame: element(), close: element() }; modal.querySelector = (s) => parts[/"(.*)"/.exec(s)[1]]; return modal; },
    fill: (el, values) => { el.values = values; return el; },
};
page.run({
    window, setTimeout: () => {}, Promise,
    document: {
        readyState: 'complete', body: Object.assign(element({ 'data-pems-dialog-forms': 'note order/create' }), { appendChild() {} }),
        querySelectorAll: () => [], querySelector: () => null, removeEventListener() {},
        addEventListener: (type, run) => { (listeners[type] = listeners[type] || []).push(run); },
    },
}, 'pems-dialog.js');

// a click on a link; tells whether the dialog took it
function click(href, attrs) {
    const a = Object.assign(element(Object.assign({ href }, attrs)), { textContent: attrs && attrs.text || '' });
    a.closest = (s) => (s.indexOf('a[href^="/f/"]') === 0 && (href.startsWith('/f/') || a.hasAttribute('data-pems-modal')) ? a : null);
    let taken = false;
    modal = null;
    listeners.click[listeners.click.length - 1]({ target: a, preventDefault() { taken = true; } });
    return taken;
}

// the heading is the text of the link, or the label of a link that shows only its icon; the dialog is named by it
click('/f/note', { text: '  New product ', title: 'ignored' });
assert.deepStrictEqual([modal.name, modal.values.title, modal.attrs['aria-label']], ['dg-modal', 'New product', 'New product']);
click('/f/note', { 'aria-label': 'محصول جدید', title: 'x' });
assert.strictEqual(modal.values.title, 'محصول جدید');
click('/f/note');
assert.deepStrictEqual([modal.values.title, modal.attrs['aria-label']], ['', undefined], 'no label: no empty name');

// only a form that says so, in the mode that says so, or a link that asks for it
[['/f/note', true], ['/f/note/7', true], ['/f/order', true], ['/f/order?formMode=edit', false], ['/f/order/7', false], ['/f/order/7?formMode=create', true],
    ['/f/other', false], ['/f/%E0%A4%A', false]].forEach(([href, opens]) => assert.strictEqual(click(href), opens, href));
assert.ok(click('/p/any', { 'data-pems-modal': '1' }));

// after a save: another page takes the window, the page behind the dialog only closes it and is read again
function answer(pathname) {
    click('/f/note');
    const frame = modal.querySelector('"frame"');
    frame.contentWindow = { location: { origin: 'http://host', pathname, search: '?a=1', hash: '' } };
    frame.on.load();
    return modal.removed === true;
}
assert.strictEqual(answer('/f/note'), false, 'the form itself stays open');
assert.strictEqual(answer('/p/record'), false);
assert.strictEqual(assigned, '/p/record?a=1');
assert.strictEqual(reloads, 0);
assert.strictEqual(answer('/p/list'), true);
assert.strictEqual(reloads, 1);

// the page in the dialog is marked, the sheet leaves its content; the title of a form is the title of the dialog
function shown(href) {
    click(href, { 'data-pems-modal': '1' });
    const frame = modal.querySelector('"frame"'), title = element(), root = element();
    frame.contentWindow = { location: { origin: 'http://host', pathname: href, search: '', hash: '' } };
    frame.contentDocument = { documentElement: root, body: element(), querySelector: () => null, querySelectorAll: () => [title] };
    frame.on.load();
    return [root.hasAttribute('data-framed'), title.style.display];
}
assert.deepStrictEqual(shown('/f/note'), [true, 'none']);
assert.deepStrictEqual(shown('/p/any'), [true, undefined]);

console.log('pems-dialog pages: ok');
