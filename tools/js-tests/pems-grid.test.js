// The rules of the data grid that need no page: columns and kept layouts, the query, the addresses of row actions, badge colours, bulk conditions, shortcuts.
'use strict';
const assert = require('assert');
const page = require('./page.js');

const window = { location: { search: '?status=Open&type=' } };
const world = page.run({ window, URLSearchParams, Intl, document: { documentElement: { lang: 'en' }, querySelector: () => null } },
    'pems-grid-columns.js', 'pems-grid-data.js', 'pems-grid-cells.js', 'pems-grid-actions.js', 'pems-grid-bulk.js', 'pems-grid-keys.js');
const Grid = window.PemsGridParts;
const plain = (v) => JSON.parse(JSON.stringify(v));   // objects of the page have other prototypes

// a layout or view saved under the former key of a column is kept for the column
const columns = [{ key: 'number' }, { key: 'statusText', formerKey: 'status' }];
const saved = {
    cols: [{ key: 'status', visible: false }, { key: 'number' }], sort: [{ key: 'status', desc: true }], filters: { status: 'Open', number: '7' }, search: 'x',
};
assert.deepStrictEqual(plain(Grid.presentKeys(saved, columns)), {
    cols: [{ key: 'statusText', visible: false }, { key: 'number' }], sort: [{ key: 'statusText', desc: true }], filters: { statusText: 'Open', number: '7' }, search: 'x',
});
// a key that is a column of its own again is not renamed, and a view without parts stays usable
assert.strictEqual(Grid.presentKeys({ cols: [{ key: 'status' }] }, columns.concat([{ key: 'status' }])).cols[0].key, 'status');
assert.deepStrictEqual(plain(Grid.presentKeys({}, columns)), { cols: [], sort: [], filters: {} });

// a kept layout orders the columns it knows; a new column comes last
const cfg = { idField: 'id', pageSize: 20, rowHeight: 40, columns: [{ key: 'a' }, { key: 'b', width: 90 }, { key: 'act', type: 'actions', actions: [] }] };
const grid = () => ({ cfg, cols: cfg.columns.map((c) => Grid.columnOf(c, cfg)), state: { sort: [], filters: {}, search: 's', density: 'compact' } });
const g = grid();
assert.strictEqual(g.cols[2].pinned, 'end', 'a narrow action column is always in view');
Grid.applyView(g, { cols: [{ key: 'b', visible: true, pinned: 'start' }, { key: 'gone' }], filters: { a: '1' } }, true);
assert.deepStrictEqual(plain(Grid.layoutOf(g.cols)).map((c) => [c.key, c.pinned, c.width]), [['b', 'start', 90], ['a', null, 140], ['act', 'end', 140]]);
assert.deepStrictEqual([plain(g.state.filters), g.state.search], [{}, 's'], 'the layout alone leaves the query');
assert.strictEqual(Grid.rowHeight(g), 29);

// the query: an operator only in a column of numbers or dates
const asks = grid();
asks.cols = [{ key: 'qty', type: 'number' }, { key: 'name', type: 'text' }];
asks.state = { sort: [{ key: 'qty', desc: true }, { key: 'name' }], search: 'pump', filters: { qty: '>= 5', name: '>= 5', old: ' ' } };
assert.strictEqual(decodeURIComponent(Grid.query(asks, 2).toString()), 'page=2&pageSize=20&sort=-qty,name&q=pump&f.qty=gte:5&f.name=>=+5');
assert.strictEqual(Grid.query(asks, 0).get('page'), null);

// the address of an action: encoded values of the row; a whole address from the row only when it stays on this site
const row = { id: 'a/b', no: 'x&y', list: [1], own: '/p/1', far: '//host/1' };
const url = (address) => Grid.actionUrl(g, { url: address }, row);
assert.strictEqual(url('/p/doc?id={id}&no={raw.no}&none={raw.none}&list={raw.list}'), '/p/doc?id=a%2Fb&no=x%26y&none=&list=');
assert.deepStrictEqual(['{raw.own}', '{raw.far}', '{raw.none}'].map(url), ['/p/1', '', '']);
assert.strictEqual(url('/f/doc/{id}?no={no}&none={none}'), '/f/doc/a%2Fb?no=x%26y&none=', 'a value of the row by its name alone');
assert.deepStrictEqual(['{own}', '{far}'].map(url), ['/p/1', '']);

// the colour of a badge comes from the definition, never from the words of its value
const tone = (column, value, item) => Grid.toneOf(column, item || {}, value);
['Inactive', 'Not Approved', 'Approved', 'Overdue', 'غیرفعال'].forEach((word) => assert.strictEqual(tone({}, word), ''));
assert.strictEqual(tone({ tones: { Alert: 'danger' } }, 'Alert'), 'danger');
assert.strictEqual(tone({ tones: { true: 'success' } }, true), 'success');
const translated = { tones: { open: 'info' }, toneField: 'status' };
['Open', 'باز'].forEach((text) => assert.strictEqual(tone(translated, text, { status: 'open' }), 'info'));
assert.strictEqual(tone(translated, 'open', {}), '');

// how late a due date is, in the texts of the grid
const T = { dayOverdue: '{0} day over', daysOverdue: '{0} days over', dueToday: 'today', dayLeft: '{0} day left', daysLeft: '{0} days left' };
const due = (days, soon) => Grid.dueText(T, days, soon);
assert.deepStrictEqual([due(-1), due(-12), due(0, true), due(1, true), due(2, true), due(9, false)], ['1 day over', '12 days over', 'today', '1 day left', '2 days left', '']);

// the page a row opens: the first shown link that says it opens the row
const opens = { cfg: { idField: 'id', columns: [{ key: 'n' }, { key: 'x', actions: [
    { key: 'open', url: '/p/no' }, { key: 'done', url: '/a/x', method: 'post', opensRow: true }, { key: 'sheet', url: '/p/sheet?id={id}', opensRow: true }] }] } };
assert.strictEqual(Grid.rowTarget(opens, { id: 7 }), '/p/sheet?id=7');

// a bulk action may ask for values in the address of the page
assert.deepStrictEqual([null, 'status=open', 'status!=open', 'status!=closed&type=', 'type=x', 'other!=x'].map(Grid.fitsPage), [true, true, false, true, false, true]);

// a shortcut works by the letter, and by its place with a Persian keyboard
assert.ok(Grid.isKey('j', { key: 'J' }) && Grid.isKey('j', { key: 'ت', code: 'KeyJ' }) && !Grid.isKey('j', { key: 'k', code: 'KeyK' }));
assert.ok(Grid.isKey('/', { key: '/', code: 'Slash', shiftKey: false }) && !Grid.isKey('/', { key: '؟', code: 'Slash', shiftKey: true }));
assert.ok(Grid.isKey('?', { key: '؟', code: 'Slash', shiftKey: true }));

// a focused field takes every key, a focused link or button Enter and Space, so a shortcut never presses for it
const focused = (kind) => ({ closest: (selector) => selector.split(', ').includes(kind) });
assert.deepStrictEqual([['input', 'j'], ['button', 'Enter'], ['a[href]', ' '], ['button', 'j'], ['div', 'Enter']].map(([kind, key]) => Grid.takesKey(focused(kind), key)),
    [true, true, true, false, false]);

// a day and its time follow the calendar and the digits of the page
assert.strictEqual(Grid.plainText({ type: 'datetime' }, '2026-12-29T08:05:00'), '2026-12-29 08:05');
assert.strictEqual(Grid.plainText({ type: 'month' }, '2026-12'), '2026-12');

// "select all" reads every page of the query; the ids are posted in parts, and the first refusal stops the rest with its reason
(async () => {
    const posts = [], pages = [];
    const answer = (ok, body) => Promise.resolve({ ok, json: () => Promise.resolve(body) });
    let refuseFrom = 9;
    world.fetch = (address, options) => {
        if (options && options.method === 'POST') {
            posts.push(JSON.parse(options.body).ids.length);
            return posts.length < refuseFrom ? answer(true, { message: 'saved' }) : answer(false, { error: 'closed' });
        }
        const n = Number(/page=(\d+)/.exec(address)[1]);
        pages.push(n);
        return answer(true, { total: 620, items: Array.from({ length: n === 1 ? 500 : 120 }, (_, i) => ({ id: n * 1000 + i })) });
    };
    const told = [];
    Object.assign(Grid, { reloadAndTell: (_, text) => told.push(text), asked: (_, a, run) => run() });
    const many = () => Object.assign(grid(), { T: { showing: '{0}-{1}/{2}', error: 'failed', tooMany: 'max {0}' }, el: { status: {} }, selection: {}, allMatching: true });
    cfg.url = '/d/x';
    await Grid.runBulk(many(), { key: 'read', url: '/a/x' });
    assert.deepStrictEqual([pages, posts, told], [[1, 2], [100, 100, 100, 100, 100, 100, 20], ['saved']]);
    posts.length = 0; refuseFrom = 3;
    await Grid.runBulk(many(), { key: 'read', url: '/a/x' });
    assert.deepStrictEqual([posts, told[1]], [[100, 100, 100], 'saved closed']);
    const form = many();
    await Grid.runBulk(form, { key: 'assign', formUrl: '/f/x' });
    assert.strictEqual(form.el.status.textContent, 'max 500', 'an address holds only so many ids');

    // a refusal that tells the user why stands in the status line; any other one is the common word
    for (const [body, said] of [[{ error: 'x', told: 'not searched' }, 'not searched'], [{ error: 'Unknown field' }, 'failed']]) {
        world.fetch = () => answer(false, body);
        const one = Object.assign(many(), { pages: {}, inflight: {}, generation: 1 });
        one.el.scroller = { setAttribute: () => { } };
        Grid.fetchPage(one, 1);
        await new Promise((r) => setTimeout(r, 0));
        assert.strictEqual(one.el.status.textContent, said);
    }
    console.log('pems-grid: ok');
})().catch((e) => { console.error(e); process.exit(1); });
