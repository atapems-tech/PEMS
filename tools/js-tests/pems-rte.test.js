// The text editor (pems-rte.js): a stored text is written again only after a change, a table and a line go through whole, and an empty required field says so.
'use strict';
const assert = require('assert');
const page = require('./page.js');

const words = { required: 'Needed', size: 'Size', 'size.usual': 'Normal size', 'size.of': '{0} px' };
/** A piece of the page that knows its attributes, listeners and slots. */
function element(more) {
    const el = Object.assign({
        attributes: {}, dataset: {}, style: {}, runs: {}, parts: {}, textContent: '', classes: new Set(), appendChild() {}, insertBefore() {},
        classList: { add: (c) => el.classes.add(c), contains: (c) => el.classes.has(c), toggle: (c, on) => (on ? el.classes.add(c) : el.classes.delete(c)) },
        getAttribute: (k) => (k in el.attributes ? el.attributes[k] : null), setAttribute: (k, v) => { el.attributes[k] = v; },
        addEventListener: (type, run) => { el.runs[type] = run; }, dispatchEvent: (e) => { (el.told = el.told || []).push(e.type); },
        querySelector: (s) => (el.parts[s] = el.parts[s] || element()), querySelectorAll: () => [], closest: () => null
    }, more);
    return el;
}
let items;   // the entries of the size list
const lists = { '.ql-picker': [] };
const size = element({ className: 'ql-picker ql-size', querySelectorAll: () => items });
items = [null, '20px'].map((v) => element({ attributes: v ? { 'data-value': v } : {} }));
items[0].classes.add('ql-selected');
lists['.ql-picker'].push(size);

const kept = {};
function Quill() {
    Object.assign(this, {
        root: element({ innerHTML: '', querySelector: () => null }), container: element(), text: '', history: { clear() {} }, update() {}, formatLine() {}, focus() { this.focused = true; },
        getText: () => this.text, on: (_, run) => { this.type = (text) => { this.text = text; this.root.innerHTML = '<p>' + text + '</p>'; run(); }; },
        getModule: () => ({ container: element({ querySelectorAll: (s) => lists[s] || [] }), addHandler() {} }),
        clipboard: { dangerouslyPasteHTML: (html) => { this.pasted = html; this.text = html; } }
    });
}
Quill.import = (name) => (name === 'blots/block/embed' ? class {} : {});
Quill.register = (part) => { if (part.tagName) kept[part.blotName] = part; };

const form = element(), field = (value) => element({ value, required: true, form, tagName: 'TEXTAREA', parentNode: element() });
const stored = field('<p>a</p><table></table>'), empty = field('');
const table = element({ outerHTML: '<table></table>' });
const window = { Quill, PemsTemplate: { clone: () => element() } };
page.run({
    window, Event: function (type) { this.type = type; },
    DOMParser: function () { this.parseFromString = (html) => ({ body: { innerHTML: html }, querySelectorAll: () => [table], querySelector: (tag) => tag + ' of ' + html }); },
    document: {
        readyState: 'complete', documentElement: { lang: 'en', getAttribute: () => 'ltr' }, importNode: (node) => node,
        querySelector: (s) => (s === '[data-pems-rte-texts]' ? { getAttribute: () => JSON.stringify(words) } : null),
        querySelectorAll: (s) => (s === 'textarea[data-pems-rte]' ? [stored, empty] : [])
    }
}, 'pems-rte.js');

setTimeout(() => {
    const submit = () => { const e = { preventDefault() { this.defaultPrevented = true; } }; form.runs.submit(e); return e; };
    const a = stored.quillEditor, b = empty.quillEditor;

    // what the editor cannot write itself goes in marked, comes out as it was; the same from elsewhere is not taken whole
    assert.deepStrictEqual(Object.keys(kept), ['table', 'hr']);
    assert.strictEqual(table.attributes.contenteditable, 'false');
    assert.strictEqual(kept.table.value(table), '<table></table>');
    assert.strictEqual(kept.table.value(element({ outerHTML: '<table>x</table>' })), null);
    assert.strictEqual(kept.table.create('<table></table>'), 'table of <table></table>');

    // an empty required field stops the submit, says why, and lets its closed tab open; the stored text beside it is untouched
    assert.strictEqual(submit().defaultPrevented, true);
    assert.deepStrictEqual([empty.told, b.focused, b.root.attributes['aria-invalid']], [['invalid'], true, 'true']);
    assert.strictEqual(stored.value, '<p>a</p><table></table>');
    b.type('x');
    assert.deepStrictEqual([empty.value, b.root.attributes['aria-invalid']], ['<p>x</p>', 'false']);
    assert.strictEqual(submit().defaultPrevented, undefined);
    a.type('b');
    assert.strictEqual(stored.value, '<p>b</p>');

    // every size has its own name, and the closed box shows the one in use
    assert.deepStrictEqual(items.map((i) => i.attributes['data-label']), ['Normal size', '20 px']);
    assert.strictEqual(size.parts['.ql-picker-label'].attributes['data-label'], 'Normal size');
    console.log('pems-rte: ok');
}, 20);
