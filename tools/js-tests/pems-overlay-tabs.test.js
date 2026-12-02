// SCRUM-907: the tab strip's arrow keys, Home and End move only among the tabs that are shown; a tab hidden after load (an empty dataset)
// is never selected. Runs pems-overlay.js against a fake page; Node 18+, no packages.
'use strict';
const fs = require('fs');
const path = require('path');
const vm = require('vm');
const assert = require('assert');

const source = fs.readFileSync(path.join(__dirname, '..', '..', 'PEMS.UI', 'wwwroot', 'pems-overlay.js'), 'utf8');

function makeTab(name, hidden) {
    const handlers = {};
    const tab = {
        name, hidden, tabIndex: -1, attrs: { 'aria-controls': 'panel-' + name, 'aria-selected': 'false' },
        getAttribute(n) { return this.attrs[n]; }, setAttribute(n, v) { this.attrs[n] = String(v); },
        addEventListener(type, fn) { handlers[type] = fn; }, closest() { return null; },
        focus() { context.focused = this; },
        key(k) { let prevented = false; handlers.keydown({ key: k, preventDefault() { prevented = true; } }); return prevented; },
    };
    return tab;
}

const tabs = [makeTab('overview', false), makeTab('instrument', true), makeTab('documents', false), makeTab('mechanical', true)];
tabs[0].attrs['aria-selected'] = 'true';
const root = { dataset: {}, querySelectorAll: (sel) => (sel === '[role="tab"]' ? tabs : []) };
const panels = {};
const context = {
    focused: null,
    window: {},
    navigator: {},
    getComputedStyle: (el) => ({ direction: el === root ? context.dir : 'ltr', display: el.hidden ? 'none' : 'inline-block' }),
    dir: 'ltr',
    document: {
        readyState: 'complete', documentElement: { dataset: {} },
        addEventListener() {}, getElementById: (id) => (panels[id] = panels[id] || { hidden: true }),
        querySelectorAll: (sel) => (sel === '[data-pems-tabs]' ? [root] : []),
    },
    CustomEvent: function () {},
};
vm.createContext(context);
vm.runInContext(source, context);

const selected = () => tabs.filter((t) => t.attrs['aria-selected'] === 'true').map((t) => t.name);

// ArrowRight from the first tab skips the hidden one and wraps over the hidden last one
tabs[0].key('ArrowRight');
assert.deepStrictEqual(selected(), ['documents']);
assert.strictEqual(context.focused.name, 'documents');
tabs[2].key('ArrowRight');
assert.deepStrictEqual(selected(), ['overview'], 'wraps to the first shown tab');
tabs[0].key('ArrowLeft');
assert.deepStrictEqual(selected(), ['documents'], 'ArrowLeft wraps backwards over the hidden last tab');
tabs[2].key('Home');
assert.deepStrictEqual(selected(), ['overview']);
tabs[0].key('End');
assert.deepStrictEqual(selected(), ['documents'], 'End is the last shown tab, not the hidden one');

// right to left: ArrowLeft goes forward
context.dir = 'rtl';
tabs[2].key('ArrowLeft');
assert.deepStrictEqual(selected(), ['overview']);

// a tab shown again later takes part again
tabs[1].hidden = false;
context.dir = 'ltr';
tabs[0].key('ArrowRight');
assert.deepStrictEqual(selected(), ['instrument']);
assert.strictEqual(panels['panel-instrument'].hidden, false, 'its panel is shown');

console.log('pems-overlay-tabs: ok');
