// The rules of the view types: the days of the two calendars, the scale of the gantt bars and how a bar changes, groups and flags, reading all rows.
'use strict';
const assert = require('assert');
const page = require('./page.js');

process.env.TZ = 'Asia/Tehran';   // one o'clock at night of the 27th there, still the 26th in UTC
class Clock extends Date { constructor(...at) { super(...(at.length ? at : ['2026-12-26T21:30:00Z'])); } }

const window = {};
let total = 0, asked = [], online = true;
/** A data source of so many rows that serves the page it is asked for. */
function fetch(url) {
    const q = new URL(url, 'http://localhost').searchParams, from = (q.get('page') - 1) * q.get('pageSize');
    asked.push(url);
    if (!online) return Promise.reject(new Error('offline'));
    const items = Array.from({ length: Math.max(0, Math.min(+q.get('pageSize'), total - from)) }, (_, i) => ({ id: from + i }));
    return Promise.resolve({ ok: true, json: () => Promise.resolve({ items, total }) });
}
page.run({ window, Intl, Date: Clock, URLSearchParams, fetch, document: { documentElement: { lang: 'en' } } }, 'pems-views-base.js', 'pems-views-cards.js', 'pems-views-gantt.js', 'pems-views-calendar.js');
const Views = window.PemsViewParts;
const plain = (v) => JSON.parse(JSON.stringify(v));   // objects of the page have other prototypes

// Jalali months: the new year, a leap year, and the first day of a month found from its number
assert.deepStrictEqual(plain(Views.jparts(Views.dayOf('2026-03-21'))), { year: 1405, month: 1, day: 1 });
assert.deepStrictEqual(plain(Views.jparts(Views.dayOf('2025-03-20'))), { year: 1403, month: 12, day: 30 });
assert.strictEqual(Views.iso(Views.jFirst(1405, 1)), '2026-03-21');
assert.strictEqual(Views.iso(Views.jFirst(1405, 10)), '2026-12-22');

// what a calendar shows around its day; the week starts on the configured day
const view = (more) => Object.assign({ cfg: { weekStart: 6, locale: 'en' }, calendar: 'gregorian', span: 'month', anchor: Views.dayOf('2026-12-27'), F: {}, T: {} }, more);
const range = (v) => { const r = Views.rangeOf(v); return [Views.iso(r.start), r.days, r.title]; };
assert.deepStrictEqual(range(view()), ['2026-11-28', 42, 'December 2026']);
assert.deepStrictEqual(range(view({ span: 'week' })).slice(0, 2), ['2026-12-26', 7]);
assert.deepStrictEqual(range(view({ span: 'day' })).slice(0, 2), ['2026-12-27', 1]);
assert.strictEqual(range(view({ calendar: 'jalali' }))[0], '2026-12-19');
assert.strictEqual(Views.rangeOf(view()).within(Views.dayOf('2026-12-31')), true);
assert.strictEqual(Views.rangeOf(view()).within(Views.dayOf('2027-01-01')), false);

// the bars of a gantt share one scale; a row without a date has none, an end before the start counts as the start
const gantt = view({ F: { date: 'from', end: 'to' } });
const scale = Views.scaleOf(gantt, [{ from: '2026-01-05', to: '2026-01-08' }, { from: null }, { from: '2026-01-03T10:00:00', to: '2026-01-01' }]);
assert.deepStrictEqual(scale.rows.map((r) => [r.from, r.span]), [[2, 4], [0, 1]]);
assert.strictEqual(scale.days, 6);

// a bar stays inside the scale and keeps one day at least
assert.deepStrictEqual(plain(Views.changed('move', 10, { from: 2, span: 4 }, 9)), { from: 6, span: 4 });
assert.deepStrictEqual(plain(Views.changed('end', 10, { from: 2, span: 4 }, -9)), { from: 2, span: 1 });
assert.deepStrictEqual(plain(Views.changed('start', 10, { from: 2, span: 4 }, 9)), { from: 5, span: 1 });
assert.deepStrictEqual(plain(Views.changed('start', 10, { from: 2, span: 4 }, -9)), { from: 0, span: 6 });

// rows of no known group come last under their own heading; unknown flags are left out
const board = view({ F: { group: 'g', flags: 'marks' }, T: { uncategorized: 'None' }, cfg: { flags: [{ value: 'late', tone: 'danger' }] } });
const groups = Views.grouped(board, [{ g: 'x' }, { g: 'a' }], [{ value: 'a', label: 'A' }, { value: 'b', label: 'B' }]);
assert.deepStrictEqual(groups.map((x) => [x.label, x.items.length]), [['A', 1], ['B', 0], ['None', 1]]);
assert.strictEqual(Views.grouped(board, [{ g: 'a' }], [{ value: 'a', label: 'A' }]).length, 1);
assert.strictEqual(Views.flagsOf(board, { marks: 'late, other' }).map((f) => f.value).join(), 'late');

// a view that draws its rows at once gets the rows of all pages, up to a limit it tells
function loading(rows) {
    total = rows;
    asked = [];
    const v = view({ generation: 0, el: { status: {} }, T: { loading: '...', limited: '{0} of {1}' }, cfg: { url: '/d/rows' } });
    v.read = new Promise((done) => Views.loadAll(v, { sort: 'from' }, (items) => { Views.say(v, ''); done(items); }));
    return v;
}
async function readsAllRows() {
    let v = loading(1200);
    assert.deepStrictEqual(plain(await v.read).map((r) => r.id), Array.from({ length: 1200 }, (_, i) => i));
    assert.deepStrictEqual(asked, [1, 2, 3].map((n) => '/d/rows?page=' + n + '&pageSize=500&sort=from'));
    assert.strictEqual(v.el.status.textContent, '');

    v = loading(6000);
    assert.strictEqual((await v.read).length, 5000);
    assert.strictEqual(v.el.status.textContent, '5,000 of 6,000');

    // a view that shows something else by now stops reading and draws nothing
    v = loading(1200);
    v.read.then(() => assert.fail('an old answer was drawn'));
    v.generation++;
    await new Promise((done) => setTimeout(done, 20));
    assert.strictEqual(asked.length, 1);
}

// "more" after a failed request asks the same page again, so no page is passed over
async function asksAFailedPageAgain() {
    const nodes = {};
    window.PemsTemplate = { clone: (name) => name, fill: (name) => nodes[name] = Object.assign(element(name), { remove() {} }) };
    total = 25;
    asked = [];
    const v = view({ generation: 0, el: { status: {}, body: element() }, T: { error: 'failed' }, cfg: { url: '/d/rows', pageSize: 10 } });
    Views.showCards(v);
    const settled = () => new Promise((done) => setTimeout(done, 20));
    const more = async (on) => { online = on; nodes['dv-more'].querySelector('[data-slot="button"]').run(); await settled(); };
    await settled();
    await more(false);
    assert.strictEqual(v.el.status.textContent, 'failed');
    await more(true);
    await more(true);
    assert.deepStrictEqual(asked, [1, 2, 2, 3].map((n) => '/d/rows?page=' + n + '&pageSize=10'));
}

// the day marked as today is the day of the user, in the days of a month and in the lanes of a week
function element(name, values) {
    const slots = {}, el = {
        name, values, attributes: {}, classes: new Set(), style: { setProperty() {} }, matches: () => false, addEventListener: (_, run) => { el.run = run; }, appendChild() {},
        querySelector: (s) => slots[s] = slots[s] || element(), setAttribute: (k, x) => { el.attributes[k] = x; },
        classList: { add() {}, toggle: (c, on) => { if (on) el.classes.add(c); } },
        insertBefore() {}, removeAttribute() {}
    };
    return el;
}
async function markedDays(more) {
    const made = [];
    window.PemsTemplate = { clone: (name) => name, fill: (name, values) => { made.push(element(name, values)); return made[made.length - 1]; } };
    total = 0;
    const v = view(Object.assign({ generation: 0, el: { status: {}, title: {}, body: element() }, T: {}, F: { date: 'at', group: 'g' } }, more));
    v.cfg.url = '/d/rows';
    Views.showCalendar(v);
    await new Promise((done) => setTimeout(done, 20));
    return made.filter((el) => el.classes.has('is-today')).map((el) => el.name + ' ' + (el.values.text || el.attributes['data-date']));
}
async function marksTheDayOfTheUser() {
    assert.deepStrictEqual(await markedDays(), ['dv-cal-day 2026-12-27']);
    const lanes = { weekStart: 6, locale: 'en', lanes: true, groups: [{ value: 'a', label: 'A' }] };
    assert.deepStrictEqual(await markedDays({ span: 'week', cfg: lanes }), ['dv-cal-wd 27 Sun', 'dv-cal-day 2026-12-27']);
}

readsAllRows().then(asksAFailedPageAgain).then(marksTheDayOfTheUser).then(() => console.log('views ok')).catch((e) => { console.error(e); process.exitCode = 1; });
