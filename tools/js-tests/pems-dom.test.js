// The helpers every script shares (pems-dom.js): texts, addresses, values of a row, requests and the start-up of components.
'use strict';
const assert = require('assert');
const page = require('./page.js');

const asked = [];
let answer = { ok: true, status: 200, json: () => Promise.resolve({ items: [1] }) };
let observed = null;
const present = [{ name: 'on the page' }];
const context = page.run({
    window: {}, Promise,
    document: {
        readyState: 'complete', documentElement: { lang: 'fa-IR' }, body: {},
        querySelector: (s) => (s.indexOf('__RequestVerificationToken') > 0 ? { value: 'form-check' } : null),
        querySelectorAll: () => present,
    },
    MutationObserver: function (run) { observed = run; this.observe = () => {}; },
    fetch: (url, options) => { asked.push({ url, options }); return Promise.resolve(answer); },
});
const Dom = context.window.PemsDom;

assert.strictEqual(Dom.fmt('{0} of {1}, {0}', 3, '7'), '۳ of 7, ۳');   // a number in the digits of the page, a text as it is
assert.strictEqual(Dom.fmt(null, 3), '');
assert.deepStrictEqual([Dom.digits('08:05'), Dom.number(1234), Dom.day('2026-03-21T10:00:00'), Dom.moment('2026-03-21T10:05:00'), Dom.moment(null)],
    ['۰۸:۰۵', '۱٬۲۳۴', '۱۴۰۵/۰۱/۰۱', '۱۴۰۵/۰۱/۰۱ ۱۰:۰۵', '']);
assert.strictEqual(Dom.text(0), '0');
assert.strictEqual(Dom.text(undefined), '');
assert.strictEqual(Dom.normalize('  مدير\u200cيك  Test '), 'مدیریک test');
assert.strictEqual(Dom.isFa(), true);

assert.strictEqual(Dom.valueOf({ Title: 'a' }, 'title'), 'a');
assert.strictEqual(Dom.valueOf({ Title: 'a', title: null }, 'title'), null);
assert.strictEqual(Dom.valueOf(null, 'title'), '');

assert.deepStrictEqual(['/', '/p/x?q=a b', '/p/خانه'].map(Dom.isLocal), [true, true, true]);
assert.deepStrictEqual(['//host/x', '/\\host', '/a\\b', '/\t/host', '/a\n', 'https://host', '', null].filter(Dom.isLocal), []);
assert.strictEqual(Dom.withQuery('/d/x', 'q=1'), '/d/x?q=1');
assert.strictEqual(Dom.withQuery('/d/x?a=2', 'q=1'), '/d/x?a=2&q=1');

// a part that is read again gives the focus back: to the same link, else to what stands at its place
const thing = (href) => ({ focused: 0, focus() { this.focused += 1; }, getAttribute: () => href });
const part = (things) => ({ contains: (x) => things.includes(x), querySelectorAll: (what) => (what === 'a[href]' ? things.filter((t) => t.getAttribute()) : things) });
const [link, undo, last] = [thing('/f/a'), thing(null), thing(null)];
context.document.activeElement = undo;
const was = Dom.focusIn(part([link, undo, last]));
assert.deepStrictEqual({ ...was }, { href: null, at: 1 });
const again = [thing('/f/a'), thing(null)];
Dom.focusAgain(part(again), was);
Dom.focusAgain(part(again), { href: '/f/a', at: 5 });
Dom.focusAgain(part(again), { href: '/f/gone', at: 5 });
assert.deepStrictEqual(again.map((t) => t.focused), [1, 2]);
assert.strictEqual(Dom.focusIn(part([link])), null);
(async () => {
    // a text is copied by the clipboard, else from the page; a no is told and leaves the text selected for the hand
    const shown = { textContent: ' key ' }, selected = [], written = [];
    let allowed = true;
    context.window.getSelection = () => ({ selectAllChildren: (el) => selected.push(el) });
    context.document.execCommand = () => allowed;
    context.navigator = { clipboard: { writeText: (t) => { written.push(t); return Promise.resolve(); } } };
    assert.strictEqual(await Dom.copy(shown), true);
    assert.deepStrictEqual([written, selected.length], [['key'], 0]);
    context.navigator = {};
    assert.strictEqual(await Dom.copy(shown), true);
    allowed = false;
    assert.strictEqual(await Dom.copy(shown), false);
    assert.deepStrictEqual(selected, [shown, shown]);

    assert.deepStrictEqual((await Dom.getJson('/d/x', { cache: 'no-store' })).items, [1]);
    assert.strictEqual(asked[0].options.cache, 'no-store');
    await Dom.postJson('/a/x', { id: 5 });
    assert.strictEqual(asked[1].options.headers.RequestVerificationToken, 'form-check');
    assert.strictEqual(asked[1].options.body, '{"id":5}');
    answer = { ok: false, status: 403 };
    await assert.rejects(() => Dom.getJson('/d/x').catch((status) => { throw new Error(status); }), /403/);
    await assert.rejects(() => Dom.postJson('/a/x', {}).catch((e) => { throw new Error(e.message); }), /403/);

    // what is on the page starts at once, what is added later too, and nothing inside the skipped part
    const started = [];
    Dom.mount('[data-x]', (el) => started.push(el.name), '.made-by-library');
    const added = (name, skipped) => ({ nodeType: 1, name, matches: () => true, closest: () => (skipped ? {} : null), querySelectorAll: () => [] });
    observed([{ addedNodes: [added('dialog', false), added('inner', true), { nodeType: 3 }] }]);
    assert.deepStrictEqual(started, ['on the page', 'dialog']);
    console.log('pems-dom: ok');
})().catch((e) => { console.error(e); process.exit(1); });
