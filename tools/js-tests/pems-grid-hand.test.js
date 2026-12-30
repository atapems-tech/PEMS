// What a user has in hand in a data grid: the focus and the open menu live through a new draw, columns move by buttons, and a refused view says why.
'use strict';
const assert = require('assert');
const page = require('./page.js');

const document = { readyState: 'complete', documentElement: { lang: 'en' }, body: {}, activeElement: null, querySelector: () => null, querySelectorAll: () => [] };
/** An element that knows its children, its slots and the focus; what it is comes from its kind. */
function node(kind, slots) {
    const el = {
        kind, slots: slots || {}, children: [], attributes: {}, dataset: {}, style: { setProperty() {} }, runs: {}, value: '', open: false, disabled: false,
        classList: { add() {}, toggle() {}, replace() {}, contains: () => false }, getAttribute: (k) => (k in el.attributes ? el.attributes[k] : null),
        setAttribute: (k, v) => { el.attributes[k] = v; }, addEventListener: (type, run) => { el.runs[type] = run; }, focus: () => { if (!el.disabled) document.activeElement = el; },
        appendChild: (child) => { el.children.push(child); return child; }, all: () => el.children.concat(...el.children.map((c) => c.all())),
        contains: (x) => x === el || el.all().includes(x), matches: () => false, closest: () => null, click: () => el.runs.click && el.runs.click({}),
        querySelector: (s) => el.querySelectorAll(s)[0] || null,
        querySelectorAll: (s) => (/^\[data-slot/.test(s) ? [el.slots[/"(.*)"/.exec(s)[1]]].filter(Boolean) : s === 'a[href]' ? el.all().filter((c) => c.kind === 'a')
            : /^details/.test(s) ? el.all().filter((c) => c.kind === 'details' && (c.open || s === 'details')) : el.all().filter((c) => /^(a|input|button)$/.test(c.kind)))
    };
    Object.defineProperty(el, 'textContent', { set(t) { el.text = t; el.children = []; if (el.lose) { document.activeElement = document.body; } }, get: () => el.text || '' });
    return el;
}
const MADE = {   // the templates in use, with their slots
    'dg-check': () => { const box = node('input'), cell = node('div', { check: box }); cell.appendChild(box); return cell; },
    'dg-hcheck': () => node('div', { check: node('input') }), 'dg-hcell': () => node('div', { label: node('button'), resize: node('span') }),
    'dg-fcell': () => node('div', { input: node('input') }),
    'dg-menu-item': () => { const parts = {}; ['box', 'back', 'on', 'pin', 'width'].forEach((n) => { parts[n] = node('button'); }); const el = node('div', parts); Object.values(parts).forEach(el.appendChild); return el; },
    'dg-view-item': () => node('div', { name: node('button'), remove: node('button') }), 'dg-view-save': () => node('div', { input: node('input'), button: node('button') }),
    'dg-view-scope': () => node('div', { scope: node('select') })
};
let asked = [], posts = [], answer = null;
const window = {
    localStorage: { setItem() {}, getItem: () => null }, PemsTemplate: { clone: (name) => (MADE[name] || (() => node('div')))(), fill: (el, values) => Object.assign(el, { values }) },
    PemsDialog: { confirm: (text) => { asked.push(text); return Promise.resolve(true); } }
};
page.run({
    window, document, URLSearchParams, Intl, MutationObserver: function () { this.observe = () => {}; },
    fetch: (url, o) => {
        if (!o.method) return Promise.resolve({ ok: true, json: () => ({ items: [] }) });
        posts.push(url);
        return answer ? Promise.resolve({ ok: false, status: 400, json: () => Promise.resolve({ error: answer }) }) : Promise.reject(new Error('offline'));
    }
}, 'pems-grid-columns.js', 'pems-grid-data.js', 'pems-grid-actions.js', 'pems-grid-bulk.js', 'pems-grid-rows.js', 'pems-grid-views.js');
const Grid = window.PemsGridParts, settled = () => new Promise((done) => setTimeout(done, 10));

const T = { selectRow: 'Select row {0}', replaceRoleView: 'Replace {0}?', deleteRoleView: 'Delete {0}?', viewNotSaved: 'Not saved.', viewKeptHere: 'Kept here.', viewNotDeleted: 'Not deleted.', columnOn: 'On {0}' };
const el = {}; ['scroller', 'rows', 'spacer', 'status', 'pager', 'head', 'panel', 'search', 'filters', 'pgInfo', 'prevBtn', 'nextBtn', 'firstBtn', 'lastBtn'].forEach((n) => { el[n] = node('div'); });
el.rows.lose = true;   // a browser drops the focus with the element that had it
Object.assign(el.scroller, { scrollTop: 0, clientHeight: 100 });
const columns = ['a', 'b', 'act'].map((key) => ({ key, header: key.toUpperCase(), visible: true, width: 100, type: key === 'act' ? 'actions' : 'text' }));
const g = {
    singleRow: false,     T, el, cfg: { idField: 'id', columns, pageSize: 20, rowHeight: 36, selectable: true, bulkActions: [], url: '/d/x', viewsKey: 'k' }, cols: columns, state: { sort: [], filters: {} }, offsets: {},
    root: Object.assign(node('div'), { closest: () => null }), pages: { 1: [{ id: 1 }, { id: 2 }, { id: 3 }] }, inflight: {}, total: 3, selection: {}, server: { views: [], roles: [], loaded: true }
};
Object.assign(Grid, {
    cellFor: () => { const cell = node('div'), menu = node('details'); cell.appendChild(node('a')); cell.appendChild(menu); return cell; },
    rowTarget: () => null, paneOn: () => false, drawChips() {}, drawBulk() {}, holds: () => true
});

(async () => {
    Grid.draw(g);
    const row = (i) => el.rows.children[i], box = (i) => row(i).children[0].children[0];
    assert.strictEqual(box(1).attributes['aria-label'], 'Select row 2');
    const before = box(1);
    before.focus();
    row(0).querySelector('details').open = true;
    Grid.draw(g);
    assert.ok(document.activeElement === box(1) && box(1) !== before, 'the same box of the new row');
    assert.deepStrictEqual([0, 1].map((i) => row(i).querySelector('details').open), [true, false]);

    // rows that are read again: the list has the focus meanwhile, then the row
    Object.assign(g, { pages: {}, total: null });
    Grid.draw(g);
    assert.strictEqual(document.activeElement, el.scroller);
    Object.assign(g, { pages: { 1: [{ id: 1 }, { id: 2 }, { id: 3 }] }, total: 3 });
    Grid.draw(g);
    assert.strictEqual(document.activeElement, box(1));

    // a column moves by one place, never past the actions, and the focus stays on an arrow that still works
    el.panel.hidden = true;
    Grid.openPanel(g, 'columns');
    el.panel.children[0].slots.on.click();
    assert.deepStrictEqual(g.cols.map((c) => c.key), ['b', 'a', 'act']);
    assert.strictEqual(document.activeElement, el.panel.children[1].slots.back);
    assert.strictEqual(el.panel.children[1].slots.on.disabled, true);

    // a view of a role: asked before it is replaced or deleted, a refusal says its reason and keeps nothing; the user's own is kept here
    g.server.views = [{ name: 'v', scope: 'role:R', state: '{}' }];
    g.server.loaded = true;
    answer = 'At most 50.';
    const save = async (name, scope) => {
        g.server.views = [{ name: 'v', scope: 'role:R', state: '{}' }];
        g.server.loaded = el.panel.hidden = true;
        Grid.openPanel(g, 'views');
        const parts = el.panel.children, form = parts[parts.length - 1];
        parts.filter((p) => p.slots.scope)[0].slots.scope.value = scope;
        form.slots.input.value = name;
        form.slots.button.click();
        await settled();
        return el.status.textContent;
    };
    assert.strictEqual(await save('v', 'role:R'), 'Not saved. At most 50.');
    assert.strictEqual(await save('new', 'role:R'), 'Not saved. At most 50.');
    assert.deepStrictEqual([asked, posts.length], [['Replace v?'], 2]);
    answer = null;
    assert.strictEqual(await save('mine', 'user'), 'Not saved. Kept here.');
    console.log('grid in hand: ok');
})().catch((e) => { console.error(e); process.exit(1); });
