// The suggestion of a field (pems-field-watch.js): only the answer of the text that stands there fills the form, and what it filled goes with it.
'use strict';
const assert = require('assert');
const page = require('./page.js');

const part = (values) => ({ values, kids: [], runs: {}, hidden: false, classList: { add() {} }, remove() {},
    appendChild(kid) { this.kids.push(kid); this.firstChild = kid; }, addEventListener(type, run) { this.runs[type] = run; }, set textContent(_) { this.kids = []; this.firstChild = null; },
    matches: () => true, querySelector() { return this; } });
const control = (value) => ({ value, tagName: 'INPUT', runs: {}, dispatchEvent() {}, addEventListener(type, run) { this.runs[type] = run; } });
const target = control('mine'), input = Object.assign(control(''), {
    getAttribute: () => JSON.stringify({ suggest: { source: '/d/classes?text={value}', fill: { cls: 'id' }, ambiguous: '{0} fit' }, failed: 'No answer' }),
    parentNode: { insertBefore: (box) => { input.box = box; } }, form: { elements: { namedItem: (name) => (name === 'cls' ? target : null) } }
});
const name = control(''), code = Object.assign(control(''), {
    name: 'code', getAttribute: () => JSON.stringify({ suggest: { source: '/d/parts?q={value}', fill: { code: 'id', title: 'id' }, ambiguous: 'Parts' } }),
    parentNode: { insertBefore: (box) => { code.box = box; } }, form: { elements: { namedItem: (n) => ({ code, title: name })[n] || null } }
});
const waiting = [], timers = [];
page.run({
    window: { PemsTemplate: { clone: () => part(), fill: (el, values) => Object.assign(el, { values }) } }, Event: function () {}, MutationObserver: function () { this.observe = () => {}; },
    setTimeout: (run) => timers.push(run), clearTimeout() { timers.length = 0; },
    document: { readyState: 'complete', documentElement: { lang: 'en' }, body: {}, querySelectorAll: () => [input, code] },
    fetch: () => new Promise((give) => waiting.push(give))
}, 'pems-field-watch.js');

const type = (text) => { input.value = text; input.runs.input(); };
const ask = () => timers.splice(0).forEach((run) => run());
const answer = async (items) => { waiting.shift()(items ? { ok: true, json: () => ({ items: items.map((id) => ({ id })) }) } : { ok: false, status: 500 }); await new Promise((done) => setTimeout(done, 5)); };

(async () => {
    type('PUMP'); ask(); await answer(['p1']);
    assert.strictEqual(target.value, 'p1');
    type('PUMP CENTR'); ask(); await answer(['p2']);
    assert.strictEqual(target.value, 'p2');
    type('PUMP CENTRIFUGAL SEAL'); ask(); await answer([]);          // nothing fits any more: what the user had before the suggestions
    assert.strictEqual(target.value, 'mine');

    type('VALVE'); ask();
    type('VALVE STEM');                                               // still typing: the answer for the shorter text is old already
    await answer(['v1']);
    assert.strictEqual(target.value, 'mine');
    ask(); await answer(['s1', 's2']);
    input.box.kids[0].kids[1].runs.click();                           // the user picks one, so it stays
    assert.strictEqual(target.value, 's2');
    type('VALVE STEM 2'); ask(); await answer(null);
    assert.deepStrictEqual([target.value, input.box.kids.map((k) => k.values.text)], ['s2', ['No answer']]);

    // a code that is filled too: a part of it only offers its rows, the whole code fills the rest, and a pick writes the code
    const write = (text) => { code.value = text; code.runs.input(); };
    write('P-1'); ask(); await answer(['P-10']);
    assert.deepStrictEqual([code.value, name.value, code.box.kids.length], ['P-1', '', 1]);
    code.box.kids[0].kids[0].runs.click();
    assert.deepStrictEqual([code.value, name.value], ['P-10', 'P-10']);
    write('p-1'); ask(); await answer(['P-1', 'P-10']);
    assert.deepStrictEqual([name.value, code.box.hidden], ['P-1', true]);
    console.log('field watch: ok');
})().catch((e) => { console.error(e); process.exit(1); });
