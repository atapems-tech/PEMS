// SCRUM-1297 (E2 IB6a): the pure helpers of the file-preview pins, exported through the module.exports guard of pems-annotate.js.
// clamp keeps a pin on the page (0..100 percent), mirror flips x in RTL (the layer mirrors the value, the page does not),
// pageSrc points the PDF frame at one page (#page=). In a page (no module) the script still registers window.PemsAnnotate. Node 18+, no packages.
'use strict';
const fs = require('fs');
const path = require('path');
const vm = require('vm');
const assert = require('assert');

const file = path.join(__dirname, '..', '..', 'PEMS.UI', 'wwwroot', 'pems-annotate.js');
const A = require(file);

let failed = 0, total = 0;
function expect(label, run) {
    total++;
    try { run(); } catch (e) { failed++; console.error('FAIL ' + label + ' -> ' + e.message); }
}

expect('exports the pure helpers', () => {
    assert.strictEqual(typeof A.clamp, 'function');
    assert.strictEqual(typeof A.mirror, 'function');
    assert.strictEqual(typeof A.pageSrc, 'function');
});

// clamp: percent coordinates stay on the page
expect('clamp keeps a value inside 0..100', () => {
    assert.strictEqual(A.clamp(0), 0);
    assert.strictEqual(A.clamp(42.5), 42.5);
    assert.strictEqual(A.clamp(100), 100);
});
expect('clamp lifts a negative value to 0', () => assert.strictEqual(A.clamp(-7), 0));
expect('clamp cuts a value over 100 to 100', () => assert.strictEqual(A.clamp(130), 100));

// mirror: the stored x is from the left; an RTL layer draws it from the right
expect('mirror keeps x in LTR', () => {
    assert.strictEqual(A.mirror(20, false), 20);
    assert.strictEqual(A.mirror(0, false), 0);
});
expect('mirror flips x in RTL', () => {
    assert.strictEqual(A.mirror(20, true), 80);
    assert.strictEqual(A.mirror(0, true), 100);
    assert.strictEqual(A.mirror(100, true), 0);
    assert.strictEqual(A.mirror(50, true), 50);
});
expect('mirror twice gives the stored value back', () => {
    [0, 12.5, 33.3, 100].forEach((x) => assert.strictEqual(A.mirror(A.mirror(x, true), true), x));
});

// pageSrc: the page bar points the frame at one page
expect('pageSrc adds #page= to the file address', () => assert.strictEqual(A.pageSrc('/rf/m.x.file?key=a&id=3', 2), '/rf/m.x.file?key=a&id=3#page=2'));
expect('pageSrc replaces an earlier #page=', () => assert.strictEqual(A.pageSrc('/f/doc.pdf#page=4', 7), '/f/doc.pdf#page=7'));

// in a page there is no module: the script registers window.PemsAnnotate and exports nothing
expect('in a page the script registers window.PemsAnnotate', () => {
    const window = {};
    const document = {
        readyState: 'complete',
        body: {},
        querySelectorAll() { return []; },
    };
    function MutationObserver() { this.observe = function () {}; }
    const context = { window, document, MutationObserver };
    vm.createContext(context);
    vm.runInContext(fs.readFileSync(file, 'utf8'), context, { filename: file });
    assert.strictEqual(typeof window.PemsAnnotate, 'object');
    assert.strictEqual(typeof window.PemsAnnotate.init, 'function');
    assert.strictEqual(typeof window.PemsAnnotate.scan, 'function');
    assert.strictEqual(context.module, undefined);
});

if (failed) { console.error(failed + ' of ' + total + ' checks failed'); process.exit(1); }
console.log('annotate helpers ok: ' + total);
