// The form shell (pems-form.js): a background save counts only when the same form comes back, and only then the leave guard is off.
'use strict';
const assert = require('assert');
const page = require('./page.js');

const attributes = { 'data-pems-autosave': 'draft', 'data-pems-autosave-seconds': '10', 'data-pems-autosave-saved': 'Saved', 'data-pems-autosave-failed': 'Not saved', action: '/f/letter' };
const status = { textContent: '' }, runs = {};
const form = {
    id: 'letter', dataset: {}, changed() { runs.change.forEach((run) => run()); }, hasAttribute: (name) => name in attributes || name === 'data-pems-dirty-guard',
    getAttribute: (name) => (name in attributes ? attributes[name] : null), setAttribute: (name, value) => { attributes[name] = value; },
    addEventListener: (type, run) => (runs[type] = runs[type] || []).push(run), querySelector: (s) => (s.includes('status') ? status : null)
};
const formOf = (id, action, refused) => ({ id, getAttribute: () => action, querySelector: () => (refused ? {} : null), querySelectorAll: () => [] });
const pageWith = (answer) => ({ getElementById: (id) => (id === answer.id ? answer : null), querySelector: () => answer });
let answer = null, redirected = false, save = null;
const window = { addEventListener() {} }, heard = {};
page.run({
    window, URL, location: { href: 'http://host/f/letter', origin: 'http://host' }, history: { state: null, replaceState() {} }, clearTimeout() {}, setTimeout() {},
    setInterval: (run) => { save = run; }, File: function () {}, FormData: function () { return new Map(); }, DOMParser: function () { this.parseFromString = () => pageWith(answer); },
    document: { readyState: 'complete', addEventListener: (type, run) => { heard[type] = run; }, querySelector: () => null, querySelectorAll: () => [form], documentElement: { lang: 'en' } },
    fetch: (url) => Promise.resolve({ ok: true, status: 200, redirected, url: 'http://host' + url, text: () => Promise.resolve('') })
}, 'pems-form.js');
const saved = async (what) => { answer = what; form.changed(); save(); await new Promise((done) => setTimeout(done, 5)); return [status.textContent, attributes.action, window.PemsForm.isDirty()]; };

(async () => {
    assert.deepStrictEqual(await saved(formOf('', '/Account/Login')), ['Not saved', '/f/letter', true]);        // another page with a form
    assert.deepStrictEqual(await saved(formOf('letter', '/f/letter?id=7', true)), ['Not saved', '/f/letter', true]);   // refused
    assert.deepStrictEqual(await saved(formOf('letter', '/f/letter?id=7')), ['Saved', '/f/letter?id=7', false]);
    redirected = true;   // the save leads to another page: saved, and this form stays as it is
    assert.deepStrictEqual(await saved(formOf('', '/f/search')), ['Saved', '/f/letter?id=7', false]);
    // a submit a field of the form refused leaves the leave guard on
    form.changed();
    runs.submit.forEach((run) => run({ defaultPrevented: true }));
    assert.strictEqual(window.PemsForm.isDirty(), true);
    // a field that is not filled in two folded parts: both open, so the browser can show its message
    const parts = [{ open: false }, { open: false }];
    heard.invalid({ target: { closest: (s) => (s.startsWith('details') ? parts.find((p) => !p.open) || null : null) } });
    assert.deepStrictEqual(parts.map((p) => p.open), [true, true]);
    console.log('pems-form: ok');
})().catch((e) => { console.error(e); process.exit(1); });
