// The scripts that draw rows without a pager: the organization chart gets the rows of all pages, the chat always its newest messages.
'use strict';
const assert = require('assert');
const page = require('./page.js');

let total = 0, asked = [];
/** A list of the numbers 1 to total that answers page, pageSize and "-id". */
function fetch(url) {
    const q = new URL(url, 'http://localhost').searchParams, size = +q.get('pageSize'), from = (q.get('page') - 1) * size;
    asked.push(url);
    const items = Array.from({ length: Math.max(0, Math.min(size, total - from)) }, (_, i) => from + i + 1)
        .map((n) => (q.get('sort') === '-id' ? total + 1 - n : n)).map((id) => ({ id, title: 'n' + id, content: 'm' + id }));
    return Promise.resolve({ ok: true, json: () => Promise.resolve({ items, total }) });
}
const settled = () => new Promise((done) => setTimeout(done, 30));

/** An element that makes its parts when it is asked for them. */
function element(attributes) {
    const parts = {}, el = {
        attributes: attributes || {}, dataset: {}, style: {}, value: '', textContent: '', options: [], children: [], classList: { add() {}, toggle() {} },
        matches: () => false, addEventListener() {}, appendChild: (child) => el.children.push(child), replaceChildren() {},
        querySelector: (s) => parts[s] = parts[s] || element(), querySelectorAll: () => [],
        getAttribute: (k) => (k in el.attributes ? el.attributes[k] : null), setAttribute: (k, v) => { el.attributes[k] = v; }, hasAttribute: (k) => k in el.attributes
    };
    return el;
}

/** Starts a script on its one element. */
async function start(root, more, ...scripts) {
    const window = Object.assign({ PemsTemplate: { clone: () => element(), fill: (el, values) => Object.assign(el, { values }) } }, more);
    asked = [];
    page.run(Object.assign({
        window, URLSearchParams, fetch, MutationObserver: function () { this.observe = () => {}; },
        document: { readyState: 'complete', body: {}, documentElement: { lang: 'en' }, querySelectorAll: () => [root] }
    }, more), ...scripts);
    await settled();
}

async function chartDrawsAllRows() {
    let drawn = [];
    const chart = new Proxy({}, { get: (_, name) => (value) => { if (name === 'data') drawn = value; return chart; } });
    const root = element({
        'data-rows': '{"id":"id","parent":"parent","title":"title"}', 'data-rows-url': '/d/rows', 'data-limited-text': 'Only {0} of {1}'
    });
    const missing = () => root.querySelector('[data-org="missing"]').textContent;
    total = 501;
    await start(root, { d3: { OrgChart: function () { return chart; } } }, 'pems-org-chart-logic.js', 'pems-org-chart.js');
    assert.strictEqual(drawn.length, 502);   // with the node above the first ones
    assert.strictEqual(missing(), '');
    assert.strictEqual(asked.length, 2);
}

async function chatShowsTheNewest() {
    const root = element({ 'data-config': JSON.stringify({ texts: { limited: 'Newest {0} of {1}', empty: 'None' }, fields: { content: 'content' }, history: '/d/history', height: 100 }) });
    total = 502;
    await start(root, {}, 'pems-chat.js');
    const shell = root.children[0], log = shell.querySelector('[data-slot="log"]').children;
    assert.deepStrictEqual([log.length, log[0].values.text, log[499].values.text], [500, 'm3', 'm502']);
    assert.strictEqual(shell.querySelector('[data-slot="status"]').textContent, 'Newest 500 of 502');
}

chartDrawsAllRows().then(chatShowsTheNewest).then(() => console.log('all rows ok')).catch((e) => { console.error(e); process.exitCode = 1; });
