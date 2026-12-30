// The uploader (pems-upload.js): a dropped and a removed file change the input as a choice by hand does, so the preview beside the form follows.
'use strict';
const assert = require('assert');
const page = require('./page.js');

function element(name) {
    const parts = {}, runs = {}, el = {
        name, style: {}, attributes: {}, children: [], textContent: '', classList: { add() {}, toggle() {} }, matches: () => false,
        querySelector: (s) => parts[s] = parts[s] || element(s), appendChild: (child) => el.children.push(child), setCustomValidity() {},
        getAttribute: (k) => (k in el.attributes ? el.attributes[k] : null), setAttribute: (k, v) => { el.attributes[k] = v; }, hasAttribute: (k) => k in el.attributes,
        addEventListener: (type, run) => { (runs[type] = runs[type] || []).push(run); },
        dispatchEvent: (e) => (runs[e.type] || []).forEach((run) => run(e))
    };
    return el;
}
const slotOf = (el, name) => el.querySelector('[data-slot="' + name + '"]');
const root = element('root'), input = root.querySelector('input[type="file"]'), heard = [];
input.files = [];
['input', 'change'].forEach((type) => input.addEventListener(type, () => heard.push(type + ' ' + input.files.map((f) => f.name).join())));

page.run({
    window: { PemsTemplate: { clone: element, fill: (el, values) => Object.assign(el, { values }) } }, Event: class { constructor(type) { this.type = type; } },
    DataTransfer: function () { this.files = []; this.items = { add: (f) => this.files.push(f) }; }, MutationObserver: function () { this.observe = () => {}; },
    document: { readyState: 'complete', body: {}, querySelectorAll: () => [root] }
}, 'pems-upload.js');

const shell = root.children[0], file = { name: 'scan.pdf', size: 10, type: 'application/pdf' };
slotOf(shell, 'zone').dispatchEvent({ type: 'drop', preventDefault() {}, dataTransfer: { files: [file] } });
assert.deepStrictEqual(heard, ['input scan.pdf', 'change scan.pdf']);

const row = slotOf(shell, 'list').children[0];
assert.strictEqual(row.values.name, 'scan.pdf');
slotOf(row, 'remove').dispatchEvent({ type: 'click' });
assert.deepStrictEqual(heard.slice(2), ['input ', 'change ']);
console.log('upload ok');
