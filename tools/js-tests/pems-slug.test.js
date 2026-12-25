// SCRUM-1251: the browser slug rule gives the answers of tools/js-tests/slug-cases.json, the same file PEMS.Tests runs against Slug.FromName (design §3.4d). Node 18+, no packages.
'use strict';
const fs = require('fs');
const path = require('path');
const assert = require('assert');
const PemsSlug = require('../../PEMS.UI/wwwroot/pems-slug.js');

const fixture = JSON.parse(fs.readFileSync(path.join(__dirname, 'slug-cases.json'), 'utf8'));
let failed = 0;
function expect(label, run) {
    try { run(); } catch (e) { failed++; console.error('FAIL ' + label + ' -> ' + e.message); }
}
for (const c of fixture.cases) expect(JSON.stringify(c.name), () => assert.strictEqual(PemsSlug.make(c.name), c.slug));
for (const v of fixture.valid) expect('valid ' + v, () => assert.strictEqual(PemsSlug.isValid(v), true));
for (const v of fixture.invalid) expect('invalid ' + JSON.stringify(v), () => assert.strictEqual(PemsSlug.isValid(v), false));
// every slug the rule makes is a valid slug (or empty when the name has no a-z or 0-9)
for (const c of fixture.cases) expect('made ' + JSON.stringify(c.name), () => assert.ok(c.slug === '' || PemsSlug.isValid(PemsSlug.make(c.name))));
expect('limits', () => { assert.strictEqual(PemsSlug.max, 60); assert.strictEqual(PemsSlug.lead, 'x'); });

const total = fixture.cases.length * 2 + fixture.valid.length + fixture.invalid.length + 1;
if (failed) { console.error(failed + ' of ' + total + ' checks failed'); process.exit(1); }
console.log('slug cases ok: ' + total);
