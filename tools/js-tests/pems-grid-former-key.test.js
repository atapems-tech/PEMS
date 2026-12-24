// SCRUM-1385: a layout or view saved under the former key of a column is kept for the column. Runs presentKeys of pems-grid.js; Node 18+, no packages.
'use strict';
const fs = require('fs');
const path = require('path');
const vm = require('vm');
const assert = require('assert');

const source = fs.readFileSync(path.join(__dirname, '..', '..', 'PEMS.UI', 'wwwroot', 'pems-grid.js'), 'utf8').replace(/\r\n/g, '\n');
const helper = source.match(/ {4}function presentKeys\([\s\S]*?\n {4}\}\n/);
assert.ok(helper, 'presentKeys is in pems-grid.js');
const context = {};
vm.createContext(context);
vm.runInContext(helper[0], context);
const moved = (view, columns) => JSON.parse(JSON.stringify(context.presentKeys(view, columns)));

const columns = [{ key: 'number' }, { key: 'statusText', formerKey: 'status' }];
assert.deepStrictEqual(moved({ cols: [{ key: 'status', visible: false }, { key: 'number' }], sort: [{ key: 'status', desc: true }], filters: { status: 'Open', number: '7' }, search: 'x' }, columns),
    { cols: [{ key: 'statusText', visible: false }, { key: 'number' }], sort: [{ key: 'statusText', desc: true }], filters: { statusText: 'Open', number: '7' }, search: 'x' });
// a key that is a column of its own again is not renamed
assert.strictEqual(moved({ cols: [{ key: 'status' }] }, columns.concat([{ key: 'status' }])).cols[0].key, 'status');
// a view without parts stays usable
assert.deepStrictEqual(moved({}, columns), { cols: [], sort: [], filters: {} });
console.log('ok');
