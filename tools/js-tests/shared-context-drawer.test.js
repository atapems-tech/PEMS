// The help drawer (shared-context-drawer.js): the skeleton the server drew stands there again while the next article is read.
'use strict';
const assert = require('assert');
const fs = require('fs');
const path = require('path');
const vm = require('vm');
const smallDom = require('./small-dom.js');

const dom = smallDom.create('<div id="pemsContextDrawer"><div id="pemsContextDrawerBody"><div class="pems-skeleton"></div></div></div>'), doc = dom.document;
const drawer = doc.getElementById('pemsContextDrawer'), body = doc.getElementById('pemsContextDrawerBody'), waiting = [];
body.childNodes = body.children;
body.replaceChildren = (...nodes) => { body.children.forEach((c) => c.remove()); nodes.forEach((n) => body.appendChild(n)); };
Object.assign(drawer.dataset, { contextUrl: '/x/help', textError: 'Not read.' });
const file = path.join(__dirname, '..', '..', 'PEMS.Web', 'wwwroot', 'js', 'views', 'shared-context-drawer.js');
vm.runInNewContext(fs.readFileSync(file, 'utf8'), {
    document: doc, PemsTemplate: dom.PemsTemplate, PemsFetch: { answer: () => new Promise((done, fail) => waiting.push(fail)) }
});
const open = (key) => drawer.send('show.bs.offcanvas', { relatedTarget: { getAttribute: () => key } }), skeleton = () => !!body.querySelector('.pems-skeleton');

(async () => {
    open('a');
    assert.strictEqual(skeleton(), true);
    waiting.shift()(new Error('offline'));
    await new Promise((done) => setTimeout(done, 5));
    assert.deepStrictEqual([skeleton(), body.textContent], [false, 'Not read.']);
    open('b');
    assert.deepStrictEqual([skeleton(), body.children.length], [true, 1]);
    console.log('help drawer: ok');
})().catch((e) => { console.error(e); process.exit(1); });
