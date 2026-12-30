// The Jalali date field (PEMS.UI/wwwroot/pems-date.js): what a field does on a page, and an exhaustive check of PemsDate.jalaliToIso against PEMS.Tests/TestData/jalali-year-starts.json: every day of the Jalali years 1300 to 1500 (SCRUM-225).
// Run: node tools/js-tests/pems-date.test.js   (needs Node 18+ with ICU; PEMS.Tests JalaliDateTests runs it when node is on the PATH)
const assert = require('assert');
const fs = require('fs');
const path = require('path');
const root = path.resolve(__dirname, '..', '..');
const page = require('./page.js');

/** A page with these dates; its library is what `picker` gives. */
function dates(fields, picker) {
  const listeners = {}, heard = [], added = [];
  const pair = ({ time }) => {
    const marks = { 'data-jdp': '', 'data-pems-date-target': '#x-iso', ...(time && { 'data-pems-date-time': '' }) };
    const hidden = { value: '', name: 'x', getAttribute: () => 'x', hasAttribute: (k) => k === 'data-pems-date-iso', dispatchEvent: () => { heard.push(hidden.value); }, parentNode: { removeChild(el) { el.gone = true; } } };
    const visible = {
      hidden, value: '', form: { querySelector: () => hidden }, nodeType: 1, closest: () => null, classList: { toggle(k, on) { this[k] = on; } }, setCustomValidity(text) { this.problem = text; },
      matches: (s) => s.startsWith('input[data-jdp]') && 'data-jdp' in marks, querySelectorAll: () => [],
      getAttribute: (k) => marks[k] ?? null, setAttribute: (k, v) => { marks[k] = v; }, removeAttribute: (k) => { delete marks[k]; }, hasAttribute: (k) => k in marks, marks
    };
    return visible;
  };
  const all = fields.map(pair);
  const context = {
    Intl, Date, Event: function (type) { this.type = type; }, jalaliDatepicker: picker,
    MutationObserver: function (run) { this.observe = () => added.push(run); },
    document: { readyState: 'complete', body: { getAttribute: () => 'Not a date' }, querySelectorAll: () => all.filter((v) => 'data-jdp' in v.marks), addEventListener(type, run) { listeners[type] = run; } }
  };
  context.window = context;
  page.run(context, 'pems-date.js');
  return {
    all, heard, api: context.PemsDate,
    type(visible, text) { visible.value = text; listeners.change({ target: visible }); return [visible.value, visible.hidden.value, visible.problem]; },
    add(field) { const v = pair(field); all.push(v); added.forEach((run) => run([{ addedNodes: [v] }])); return v; }
  };
}

const started = [], here = dates([{}, { time: true }], { startWatch: (o) => started.push(o) }), [day, moment] = here.all;
assert.deepStrictEqual(here.type(day, '۱۴۰۴/۱/۱'), ['1404/01/01', '2025-03-21', '']);
assert.deepStrictEqual(here.type(moment, '1403/12/30 14:30'), ['1403/12/30 14:30', '2025-03-20T14:30', '']);
assert.deepStrictEqual(here.type(day, '1404/12/30'), ['1404/12/30', '', 'Not a date']);
assert.deepStrictEqual(here.heard, ['2025-03-21', '2025-03-20T14:30', '']);   // who follows the field hears of each new value, once
here.api.setValue(day.hidden, '2025-03-20T00:00:00');
assert.deepStrictEqual([day.value, day.hidden.value, day.problem], ['1403/12/30', '2025-03-20', '']);
// a date put into the page later is a date of this page too, with the one start of the library
assert.deepStrictEqual(here.type(here.add({}), '1404/01/01'), ['1404/01/01', '2025-03-21', '']);
assert.strictEqual(started.length, 1);
assert.strictEqual(started[0].selector, 'input[data-jdp]:not([readonly])');
// without the library each date, the later one too, is the control of the browser
const bare = dates([{ time: true }], undefined), later = bare.add({});
assert.deepStrictEqual([bare.all[0].marks.type, later.marks.type, later.marks.name, later.hidden.gone], ['datetime-local', 'date', 'x', true]);

const T = here.api;
// a day picked for a date of a filter panel is no click beside the panel: the picker stands at the end of the page
const click = (...names) => ({ composedPath: () => names.map((localName) => ({ localName })) });
assert.deepStrictEqual([click('div', 'jdp-container', 'body'), click('div', 'body', undefined)].map(T.inPicker), [true, false]);
const starts = JSON.parse(fs.readFileSync(root + '/PEMS.Tests/TestData/jalali-year-starts.json', 'utf8')).starts;
const iso = ms => new Date(ms).toISOString().slice(0, 10);
let ok = 0, bad = 0, rejected = 0, wrongReject = 0;
for (let y = 1300; y < 1500; y++) {
  const s = Date.parse(starts[y] + 'T00:00:00Z'), next = Date.parse(starts[y + 1] + 'T00:00:00Z');
  const len = (next - s) / 86400000;
  for (let m = 1; m <= 12; m++) {
    const dim = m <= 6 ? 31 : m <= 11 ? 30 : (len === 366 ? 30 : 29);
    for (let d = 1; d <= 31; d++) {
      const got = T.jalaliToIso(y, m, d);
      if (d <= dim) {
        const doy = (m <= 6 ? (m - 1) * 31 : 186 + (m - 7) * 30) + d;
        const want = iso(s + (doy - 1) * 86400000);
        if (got === want) ok++; else { bad++; if (bad < 5) console.log('MISMATCH', y, m, d, got, want); }
      } else { if (got === '') rejected++; else { wrongReject++; if (wrongReject < 5) console.log('ACCEPTED IMPOSSIBLE', y, m, d, got); } }
    }
  }
}
const summary = { validDaysChecked: ok, mismatches: bad, impossibleRejected: rejected, impossibleAccepted: wrongReject };
console.log(summary);
console.log('typed:', T.parseTyped('۱۴۰۳/۱۲/۳۰'), T.parseTyped('1403-12-30'), T.parseTyped('1403.1.5'), T.parseTyped('03/12/30'), T.parseTyped('abc'));
console.log('1403/12/30 ->', T.jalaliToIso(1403, 12, 30), '| 1404/12/30 ->', JSON.stringify(T.jalaliToIso(1404, 12, 30)), '| 1407/12/30 ->', JSON.stringify(T.jalaliToIso(1407, 12, 30)), '| 1408/12/30 ->', T.jalaliToIso(1408, 12, 30));
const typedOk = JSON.stringify(T.parseTyped('۱۴۰۳/۱۲/۳۰')) === '[1403,12,30]' && T.parseTyped('03/12/30') === null && T.parseTyped('abc') === null;
const leapOk = T.jalaliToIso(1403, 12, 30) === '2025-03-20' && T.jalaliToIso(1404, 12, 30) === '' && T.jalaliToIso(1407, 12, 30) === '' && T.jalaliToIso(1408, 12, 30) === '2030-03-20';
if (bad || wrongReject || ok !== 73049 || !typedOk || !leapOk) { console.error('pems-date conversion test FAILED'); process.exit(1); }
console.log('pems-date conversion test passed');
