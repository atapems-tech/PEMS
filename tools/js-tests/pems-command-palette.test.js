// The search box of the top bar and the command palette: Tab passes the box, typing goes on in the palette, and closing it gives the focus back.
'use strict';
const assert = require('assert');
const page = require('./page.js');
const smallDom = require('./small-dom.js');

const dom = smallDom.create('<button id="before"></button><input id="box" data-pems-command-palette-trigger><button id="after"></button>'), doc = dom.document;
doc.currentScript = { dataset: { title: 'Search' } };
page.run({ window: { PemsTemplate: dom.PemsTemplate }, document: doc, MutationObserver: dom.MutationObserver, setTimeout: () => 0, clearTimeout() {} }, 'pems-command-palette.js');
const box = doc.getElementById('box'), palette = doc.querySelector('.pems-cp-backdrop'), input = doc.querySelector('.pems-cp-input');
const escape = () => input.send('keydown', { key: 'Escape' });

box.focus();
box.send('focus');
assert.strictEqual(palette.hidden, true, 'reached with Tab: nothing opens');

box.value = 'p';   // the first letter goes along and stands before the caret, not selected
box.send('input');
assert.deepStrictEqual([palette.hidden, input.value, input.selected, box.value], [false, 'p', [1, 1], '']);
assert.strictEqual(doc.activeElement, input);
escape();
assert.deepStrictEqual([palette.hidden, doc.activeElement === box], [true, true]);

box.click();
assert.strictEqual(palette.hidden, false);
escape();
assert.strictEqual(box.send('keydown', { key: 'Enter' }).prevented, true);
assert.strictEqual(palette.hidden, false);
escape();
assert.strictEqual(doc.activeElement, box);
console.log('command palette: ok');
