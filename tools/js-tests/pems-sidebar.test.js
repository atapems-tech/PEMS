// The lists with levels of pems-sidebar.js: a folded entry hides all under it, and opening it does not open what is folded further down.
'use strict';
const assert = require('assert');
const page = require('./page.js');
const smallDom = require('./small-dom.js');

const entry = (name, level, active) => `<li><a class="pems-sidenav__item pems-sidenav__item--d${level}${active ? ' pems-sidenav__item--active' : ''}" href="/${name}">${name}</a></li>`;
function start(html, stored) {
    const kept = { 'pems.sidenav.collapsed': JSON.stringify(stored) }, dom = smallDom.create(`<nav class="pems-sidenav"><ul class="pems-sidenav__list">${html}</ul></nav>`);
    const localStorage = { getItem: (k) => kept[k] || null, setItem: (k, v) => { kept[k] = v; } };
    page.run({ window: { PemsTemplate: dom.PemsTemplate }, document: dom.document, MutationObserver: dom.MutationObserver, localStorage }, 'pems-sidebar.js');
    const items = dom.document.querySelectorAll('li');
    return {
        seen: () => items.filter((li) => !li.hidden).map((li) => li.querySelector('a').textContent).join(''), kept: () => Object.keys(JSON.parse(kept['pems.sidenav.collapsed'])),
        press: (i) => items[i].querySelector('.pems-sidenav__tree-toggle').click()
    };
}

const tree = entry('a', 0) + entry('b', 1) + entry('c', 2) + entry('d', 1) + entry('e', 0);
const list = start(tree, { '/b': 1 });
assert.strictEqual(list.seen(), 'abde');      // b is folded from the last visit
list.press(0);
assert.strictEqual(list.seen(), 'ae');
list.press(0);
assert.strictEqual(list.seen(), 'abde', 'a opens, b stays folded');
list.press(1);
assert.strictEqual(list.seen(), 'abcde');
assert.deepStrictEqual(list.kept(), []);

assert.strictEqual(start(tree, { '/a': 1, '/b': 1 }).seen(), 'ae');   // folded on two levels: nothing of the inner one shows
assert.strictEqual(start(entry('a', 0) + entry('b', 1) + entry('c', 2, true), { '/a': 1, '/b': 1 }).seen(), 'abc');   // the branch of the page in view is open
console.log('sidebar: ok');
