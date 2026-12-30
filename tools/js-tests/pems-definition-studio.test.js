// The scripts behind the graphical definition editor: which links a side panel takes and what it does after a save, where a dropped card goes,
// the zoom and the join address of a step diagram, and the select column of item rows.
'use strict';
const fs = require('fs');
const path = require('path');
const vm = require('vm');
const assert = require('assert');
const page = require('./page.js');

const folder = path.join(__dirname, '..', '..', 'PEMS.UI', 'wwwroot');
const panel = require(path.join(folder, 'pems-side-panel.js'));
const cards = require(path.join(folder, 'pems-card-list.js'));
const steps = require(path.join(folder, 'pems-step-diagram.js'));

// the side panel takes a link to a form of this host, whatever stands behind it
assert.strictEqual(panel.formKey('/f/some-form?ref=core%3Amodel%3Aa.b&slug=x'), 'some-form');
assert.strictEqual(panel.formKey('/f/some-form'), 'some-form');
assert.strictEqual(panel.formKey('/p/some-form'), '');
assert.strictEqual(panel.formKey('https://elsewhere.example/f/some-form'), '');
assert.strictEqual(panel.formKey(null), '');

// a form in the answer is a refusal or the next step; everything else is the page after the save
assert.strictEqual(panel.next('http://host/f/some-form?x=1', true), 'form');
assert.strictEqual(panel.next('http://host/p/page?x=1', true), 'page');
assert.strictEqual(panel.next('http://host/f/some-form', false), 'page');

// the open tab stays after a save, what the answer adds is asked for, and another record or page is followed
const here = 'http://host/p/studio?key=a.b&part=list';
assert.strictEqual(panel.pageAfter('http://host/p/studio?key=a.b', here), '/p/studio?key=a.b&part=list');
assert.strictEqual(panel.pageAfter('http://host/p/studio?key=a.b&done=published', here), '/p/studio?key=a.b&part=list&done=published');
assert.strictEqual(panel.pageAfter('http://host/p/studio?key=a.c', here), '');
assert.strictEqual(panel.pageAfter('http://host/p/other?key=a.b', here), '');

// a card leaves its place before it takes the new one
assert.strictEqual(cards.placeOf(0, 2, false), 1);
assert.strictEqual(cards.placeOf(0, 2, true), 2);
assert.strictEqual(cards.placeOf(3, 1, false), 1);
assert.strictEqual(cards.placeOf(3, 1, true), 2);

// the picture fits its frame and is never drawn larger than it is; the zoom has its ends
assert.strictEqual(steps.zoomTo('fit', 1, 500, 1000), 0.5);
assert.strictEqual(steps.zoomTo('fit', 1, 2000, 1000), 1);
assert.strictEqual(steps.zoomTo('in', 2, 0, 0), 2);
assert.strictEqual(steps.zoomTo('out', 0.4, 0, 0), 0.4);
assert.strictEqual(steps.joinUrl('/f/step?ref=r&from={from}&to={to}', 'in-review', 'a&b'), '/f/step?ref=r&from=in-review&to=a%26b');

// a card that is held near an end of what is seen scrolls on; in between nothing moves
assert.ok(cards.edgeStep(10, 0, 600) < 0 && cards.edgeStep(590, 0, 600) > 0);
assert.strictEqual(cards.edgeStep(300, 0, 600), 0);

// the keyboard: a card moved by an arrow keeps the focus at its new place, on the other arrow at the end of the list
{
    const button = (disabled) => ({ disabled, focused: 0, focus() { this.focused += 1; } });
    const arrows = [[button(true), button(false)], [button(false), button(false)], [button(false), button(true)]];
    const list = { querySelectorAll: () => arrows.map((pair) => ({ querySelectorAll: () => pair })) };
    global.document = { getElementById: (id) => (id === 'list' ? list : null) };
    cards.focusArrow('list', 1, true);
    cards.focusArrow('list', 2, true);
    cards.focusArrow('gone', 0, true);
    assert.deepStrictEqual(arrows.map((pair) => pair.map((b) => b.focused)), [[0, 0], [0, 1], [1, 0]]);

    // a part that is read again gives the focus back: to the same link, else to what stands at its place
    const thing = (href) => ({ focused: 0, focus() { this.focused += 1; }, getAttribute: () => href });
    const part = (things) => ({ contains: (x) => things.includes(x), querySelectorAll: (what) => (what === 'a[href]' ? things.filter((t) => t.getAttribute()) : things) });
    const [link, undo, last] = [thing('/f/a'), thing(null), thing(null)];
    global.document.activeElement = undo;
    const was = panel.focusIn(part([link, undo, last]));
    assert.deepStrictEqual(was, { href: null, at: 1 });
    const again = [thing('/f/a'), thing(null)];
    panel.focusAgain(part(again), was);
    panel.focusAgain(part(again), { href: '/f/a', at: 5 });
    panel.focusAgain(part(again), { href: '/f/gone', at: 5 });
    assert.deepStrictEqual(again.map((t) => t.focused), [1, 2]);
    assert.strictEqual(panel.focusIn(part([link])), null);
    delete global.document;
}

// a select column reads its source once, with the values of the form in it, and keeps a value nobody offers
const source = fs.readFileSync(path.join(folder, 'pems-item-rows.js'), 'utf8').replace(/\r\n/g, '\n');
const helper = source.match(/^ {4}function (optionsOf|choices|fill|follow)\([\s\S]*?\n {4}\}\n/gm);
assert.strictEqual(helper && helper.length, 4, 'optionsOf, choices, fill and follow are in pems-item-rows.js');

const asked = [];
function Option(text, value) { this.text = text; this.value = value; }
const context = {
    window: {},
    Option,
    isLocal: (url) => url.startsWith('/d/'),
    text: (v) => (v === null || v === undefined ? '' : String(v)),
    valueOf: (item, name) => item[name],
    tpl: () => null,
    slot: () => { const select = { options: [], set length(n) { this.options.length = n; } }; select.add = (o) => select.options.push(o); return select; },
    fetch: (url) => { asked.push(url); return Promise.resolve({ ok: true, json: () => ({ items: [{ value: 'amount', label: 'Amount' }] }) }); },
};
page.run(context);
context.Dom = context.window.PemsDom;
vm.runInContext(helper.join('\n'), context);
const ref = { tagName: 'INPUT', value: 'core:flow:a.b' };
const rows = { area: { form: { elements: { namedItem: (name) => (name === 'ref' ? ref : null) } } }, offered: {} };
const shown = (select) => select.options.map((o) => [o.value, o.text]);

(async function () {
    const column = { key: 'field', kind: 'select', source: '/d/fields?f.ref=eq:{ref}', valueField: 'value', labelField: 'label' };
    const first = context.choices(rows, column, 'amount');
    const second = context.choices(rows, column, 'gone');
    const fixed = context.choices(rows, { key: 'operator', kind: 'select', options: [{ value: 'is', label: 'is' }] }, '');
    await new Promise((done) => setTimeout(done, 10));
    assert.deepStrictEqual(asked, ['/d/fields?f.ref=eq:core%3Aflow%3Aa.b']);
    assert.deepStrictEqual(shown(first), [['', ''], ['amount', 'Amount']]);
    assert.deepStrictEqual(shown(second), [['', ''], ['gone', 'gone'], ['amount', 'Amount']]);
    assert.deepStrictEqual(shown(fixed), [['', ''], ['is', 'is']]);

    // the rows follow the field their source names: the new model's fields, and what was chosen of the old one is gone
    let written = 0;
    context.write = () => { written += 1; };
    rows.columns = [column];
    rows.body = { querySelectorAll: () => [first] };
    context.follow(rows, 'other');
    assert.strictEqual(written, 0);
    ref.value = 'core:model:c.d';
    context.follow(rows, 'ref');
    await new Promise((done) => setTimeout(done, 10));
    assert.strictEqual(asked[1], '/d/fields?f.ref=eq:core%3Amodel%3Ac.d');
    assert.deepStrictEqual([written, shown(first)], [1, [['', ''], ['amount', 'Amount']]]);
    console.log('ok');
})();
