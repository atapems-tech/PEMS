// The tree picker (pems-tree-select.js): a read that fails says so, and not that nothing was found; the tree opened again is asked again.
// A required tree without a node holds the form back and says so.
'use strict';
const assert = require('assert');
const page = require('./page.js');

function element(attributes) {
    const parts = {}, runs = {}, el = {
        attributes: attributes || {}, textContent: '', value: '', hidden: true, focus() {}, appendChild() {},
        querySelector: (s) => (s[0] === ':' || s[0] === '[' && s !== '[data-pems-tree-select-value]' ? null : parts[s] = parts[s] || element()), querySelectorAll: () => [],
        getAttribute: (k) => (k in el.attributes ? el.attributes[k] : null), setAttribute: (k, v) => { el.attributes[k] = v; },
        removeAttribute: (k) => { delete el.attributes[k]; }, hasAttribute: (k) => k in el.attributes,
        classList: { toggle(name, on) { this[name] = on; } },
        addEventListener: (type, run) => { runs[type] = run; }, run: (type, e) => runs[type](e || {})
    };
    return el;
}
const root = element({ 'data-url': '/d/nodes', 'data-loading': 'Loading', 'data-no-results': 'Nothing', 'data-error': 'Failed' });
let online = false, asked = 0;
const posted = root.querySelector('[data-pems-tree-select-value]'), form = posted.form = element();
page.run({
    window: {}, URLSearchParams, MutationObserver: function () { this.observe = () => {}; },
    document: { readyState: 'complete', body: {}, querySelectorAll: () => [root], addEventListener() {} },
    fetch: () => { asked++; return Promise.resolve({ ok: online, status: 503, json: () => Promise.resolve({ items: [] }) }); }
}, 'pems-tree-select.js');

/** Opens the tree and closes it again; gives what it said. */
async function opened() {
    const button = root.querySelector('.pems-tree-select__button');
    button.run('click');
    await new Promise((done) => setTimeout(done, 20));
    button.run('click');
    return root.querySelector('.pems-tree-select__status').textContent;
}
(async () => {
    assert.strictEqual(await opened(), 'Failed');
    online = true;
    assert.strictEqual(await opened(), 'Nothing');
    await opened();
    assert.strictEqual(asked, 2);

    const button = root.querySelector('.pems-tree-select__button');
    /** Submits the form; gives whether it was held back and whether the button is marked. */
    function submitted(required, value) {
        let held = false;
        Object.assign(posted, { required, value });
        form.run('submit', { preventDefault() { held = true; } });
        return [held, button.classList['is-invalid'], button.getAttribute('aria-invalid')];
    }
    assert.deepStrictEqual(submitted(true, ''), [true, true, 'true']);
    assert.deepStrictEqual(submitted(true, '7'), [false, false, null]);
    assert.deepStrictEqual(submitted(false, ''), [false, false, null]);   // the rules of the form ask it no longer
    console.log('tree select ok');
})().catch((e) => { console.error(e); process.exitCode = 1; });
