// The pure helpers of the file-preview pins, exported through the module.exports guard of pems-annotate.js.
// clamp keeps a pin on the page (0..100 percent), mirror flips x in RTL (the layer mirrors the value, the page does not),
// pageSrc points the PDF frame at one page (#page=). In a page (no module) the script still registers window.PemsAnnotate.
'use strict';
const assert = require('assert');
const page = require('./page.js');
const A = require('../../PEMS.UI/wwwroot/pems-annotate.js');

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
expect('pageSrc adds #page= to the file address', () => assert.strictEqual(A.pageSrc('/a/m.x.file?key=a&id=3', 2), '/a/m.x.file?key=a&id=3#page=2'));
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
    const context = page.run({ window, document, MutationObserver }, 'pems-annotate.js');
    assert.strictEqual(typeof window.PemsAnnotate, 'object');
    assert.strictEqual(typeof window.PemsAnnotate.init, 'function');
    assert.strictEqual(typeof window.PemsAnnotate.scan, 'function');
    assert.strictEqual(context.module, undefined);
});

// the pins in a page: the focus stays with the note, and an answer that comes late touches only its own note
async function pinsInPage() {
    const smallDom = require('./small-dom.js');
    const cfg = { listUrl: '/d/pins', saveUrl: '/a/pin-save', deleteUrl: '/a/pin-delete', fileId: 7, texts: { previous: 'p', next: 'n', page: 'pg', annotate: 'an', note: 'nt', save: 's', remove: 'r', cancel: 'c' } };
    const dom = smallDom.create('<div class="pems-file-preview" data-pems-variant="modal" data-pems-open="Open"><iframe title="plan.pdf" src="/f/1"></iframe></div>'), doc = dom.document;
    doc.querySelector('.pems-file-preview').setAttribute('data-pems-annotate', JSON.stringify(cfg));
    const sent = [], waiting = [], settled = () => new Promise((done) => setTimeout(done, 5));
    const answer = (value) => ({ ok: true, status: 200, json: () => Promise.resolve(value) });
    page.run({
        window: { PemsTemplate: dom.PemsTemplate }, document: doc, MutationObserver: dom.MutationObserver, getComputedStyle: () => ({ direction: 'ltr' }),
        fetch: (url, o) => {
            if (url === '/d/pins') return Promise.resolve(answer({ items: [{ id: 1, page: 1, x: 10, y: 10, note: 'one' }, { id: 2, page: 1, x: 20, y: 20, note: 'two' }] }));
            sent.push(JSON.parse(o.body));
            return new Promise((done) => waiting.push(() => done(answer({ id: 9 }))));
        }
    }, 'pems-annotate.js');
    const pins = () => doc.querySelectorAll('.pems-file-preview__pin'), form = () => doc.querySelector('.pems-file-preview__note'), at = (name) => doc.querySelector('[data-slot="' + name + '"]');
    const dialog = doc.querySelector('dialog'), opener = doc.querySelector('.pems-file-preview__trigger'), focused = () => doc.activeElement;
    const write = (text) => { form().querySelector('textarea').value = text; form().send('submit'); };

    // the window over the page is a dialog of the browser: it holds the focus and gives it back
    opener.focus();
    opener.click();
    await settled();
    assert.deepStrictEqual([dialog.open, dialog.getAttribute('aria-label'), pins().length], [true, 'plan.pdf', 2]);

    // Cancel and Escape: the focus is on the pin again, and the window stays open
    pins()[1].click();
    assert.strictEqual(form().send('keydown', { key: 'Escape' }).prevented, true);
    assert.ok(focused() === pins()[1] && !form());

    // a note saved while the user is on another page keeps its page, and leaves a form that is open there alone
    pins()[0].click();
    write('one, changed');
    at('next').click();
    at('annotate').click();
    at('layer').send('keydown', { key: 'Enter' });
    const other = form();
    waiting.shift()();
    await settled();
    assert.deepStrictEqual([sent[0].page, sent[0].note, form() === other], [1, 'one, changed', true]);
    write('new');
    waiting.shift()();
    await settled();
    assert.strictEqual(sent[1].page, 2);
    assert.ok(!form() && focused() === pins()[0] && focused().title === 'new', 'a new pin has the focus');

    // a removed note has no pin: the focus is where the next one is put
    pins()[0].click();
    form().querySelector('[data-slot="remove"]').click();
    waiting.shift()();
    await settled();
    assert.deepStrictEqual([pins().length, focused() === at('layer')], [0, true]);
    dialog.querySelector('[data-slot="close"]').click();
    assert.ok(!dialog.open && focused() === opener);
}

pinsInPage().catch((e) => { failed++; console.error('FAIL the pins in a page -> ' + e.stack); }).then(() => {
    if (failed) { console.error(failed + ' of ' + total + ' checks failed'); process.exit(1); }
    console.log('annotate helpers ok: ' + total);
});
