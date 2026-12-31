// The check under a field: the found text says how many rows fit, and "20+" when there are more than the answer holds.
'use strict';
const assert = require('assert');
const page = require('./page.js');

/** The texts under a field whose check answers these rows of this total. */
async function shown(items, total) {
    const texts = [];
    const node = () => ({ children: [], classList: { add() {} }, appendChild(child) { this.children.push(child); this.firstChild = child; } });
    const clone = (name, values) => { if (values && name === 'fw-note') texts.push(values.text); return node(); };
    const input = {
        value: 'P-1', addEventListener() {}, parentNode: { insertBefore() {} }, matches: () => true,
        getAttribute: () => JSON.stringify({ check: { source: '/d/parts?q={value}', columns: ['code'], found: '{0} parts fit:' } })
    };
    page.run({
        window: { PemsTemplate: { clone: (name) => Object.assign(node(), { name }), fill: (el, values) => { clone(el.name, values); return el; } } },
        fetch: () => Promise.resolve({ ok: true, json: () => Promise.resolve({ items, total }) }),
        setTimeout: (run) => setTimeout(run, 0), clearTimeout, URLSearchParams, MutationObserver: function () { this.observe = () => {}; },
        document: { readyState: 'complete', body: {}, documentElement: { lang: 'en' }, querySelectorAll: () => [input], querySelector: () => null }
    }, 'pems-field-watch.js');
    await new Promise((done) => setTimeout(done, 30));
    return texts;
}

(async () => {
    const two = [{ code: 'P-1' }, { code: 'P-10' }];
    assert.deepStrictEqual(await shown(two, 2), ['2 parts fit:']);
    assert.deepStrictEqual(await shown(two, 9), ['2+ parts fit:']);
    console.log('pems-field-watch: ok');
})().catch((e) => { console.error(e); process.exit(1); });
