// The addresses of the side panel: which form a link opens, and which page is read again after a save.
'use strict';
const assert = require('assert');
const panel = require('../../PEMS.UI/wwwroot/pems-side-panel.js');

assert.strictEqual(panel.formKey('/f/field?ref=a'), 'field');
assert.strictEqual(panel.formKey('/p/field'), '');
assert.strictEqual(panel.next('http://host/f/step', true), 'form');
assert.strictEqual(panel.next('http://host/f/step', false), 'page');
assert.strictEqual(panel.next('http://host/p/work', true), 'page');
assert.strictEqual(panel.next('/f/step', true, 'http://host/p/work'), 'form');   // a local address counts from the page the user is on

// the same page keeps its open tab and takes what the answer adds; another page or another record is not read into this one
assert.strictEqual(panel.pageAfter('http://host/p/work?id=1&published=1', 'http://host/p/work?id=1&tab=b'), '/p/work?id=1&tab=b&published=1');
assert.strictEqual(panel.pageAfter('http://host/p/work?id=2', 'http://host/p/work?id=1'), '');
assert.strictEqual(panel.pageAfter('http://host/p/other', 'http://host/p/work'), '');
console.log('side panel ok');
