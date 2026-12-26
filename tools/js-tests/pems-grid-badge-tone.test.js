// SCRUM-1417: the tone of a badge comes from the definition, never from the words of its value. Runs toneOf of pems-grid.js; Node 18+, no packages.
'use strict';
const fs = require('fs');
const path = require('path');
const vm = require('vm');
const assert = require('assert');

const source = fs.readFileSync(path.join(__dirname, '..', '..', 'PEMS.UI', 'wwwroot', 'pems-grid.js'), 'utf8');
const helper = source.match(/function toneOf\([^)]*\) \{.*\}\r?\n/);
assert.ok(helper, 'toneOf is in pems-grid.js');
const context = {};
vm.createContext(context);
vm.runInContext(helper[0], context);
const tone = (column, value, row) => context.toneOf(column, row || {}, value);

// nothing said: no colour, also for words that were guessed until now ("Inactive" was green, "Not Approved" too)
['Inactive', 'Not Approved', 'Approved', 'Overdue', 'غیرفعال'].forEach((word) => assert.strictEqual(tone({}, word), ''));
// the value says it
assert.strictEqual(tone({ tones: { Alert: 'danger' } }, 'Alert'), 'danger');
assert.strictEqual(tone({ tones: { Alert: 'danger' } }, 'Active'), '');
assert.strictEqual(tone({ tones: { true: 'success' } }, true), 'success');
// a translated text: the property of the row says it, in every language
const translated = { tones: { open: 'info' }, toneField: 'status' };
['Open', 'باز'].forEach((text) => assert.strictEqual(tone(translated, text, { status: 'open' }), 'info'));
assert.strictEqual(tone(translated, 'open', { status: 'undone' }), '');
assert.strictEqual(tone(translated, 'open', {}), '');

console.log('pems-grid badge tones: ok');
