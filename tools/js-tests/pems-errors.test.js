// The one way of all requests (pems-errors.js): what it sends, what a refusal is, and that an ended session is told in one place and never read as "saved".
'use strict';
const assert = require('assert');
const fs = require('fs');
const path = require('path');
const page = require('./page.js');

const toasts = [], sent = [];
let status = 200, body = {};
const element = (values) => ({ values, remove() {}, appendChild: (child) => toasts.push(child.values.message), querySelector: () => ({ addEventListener() {} }) });
const window = { PemsTemplate: { clone: () => element(), fill: (el, values) => Object.assign(el, { values }) } };
const context = page.run({
    window, AbortController, setTimeout: () => 0, clearTimeout() {}, location: { href: 'http://host/p/work' },
    document: {
        readyState: 'loading', addEventListener() {}, documentElement: { lang: 'en' }, body: { getAttribute: () => null, appendChild() {}, contains: () => true },
        querySelector: () => ({ value: 'check' }), querySelectorAll: () => []
    },
    fetch: (url, options) => {
        sent.push({ url, options });
        if (status === 0) return Promise.reject(Object.assign(new Error('stopped'), { name: 'AbortError' }));
        return Promise.resolve({ ok: status < 300, status, url, headers: { get: (name) => (name === 'X-Trace-Id' ? 't1' : 'application/json') }, json: () => Promise.resolve(body), text: () => Promise.resolve('') });
    }
});
const { PemsFetch, PemsDom } = window;
const last = () => sent[sent.length - 1].options;
const refused = (run) => run().then(() => 'answered', (e) => e.status || e.name || e);

(async () => {
    // a script says that it is one, and an unsafe request has the token of the page; the caller's own choices pass through
    await PemsFetch.answer('/a/x', { method: 'POST', body: 'b', keepalive: true, headers: { Accept: 'application/json' } });
    assert.deepStrictEqual({ ...last(), headers: { ...last().headers } }, {
        credentials: 'same-origin', method: 'POST', body: 'b', keepalive: true,
        headers: { 'X-Requested-With': 'XMLHttpRequest', Accept: 'application/json', RequestVerificationToken: 'check' }
    });
    await PemsFetch.answer('/api/v1/x', { method: 'DELETE' });
    assert.strictEqual(last().headers['X-CSRF-TOKEN'], 'check');
    await PemsFetch.answer('/d/x');
    assert.strictEqual(last().headers.RequestVerificationToken, undefined);

    // a refusal is an answer: the caller shows its reason, no toast; a request the caller stopped keeps the name the callers ask for
    status = 400; body = { error: 'closed' };
    assert.strictEqual((await (await PemsFetch.answer('/a/x', { method: 'POST' })).json()).error, 'closed');
    assert.strictEqual(await refused(() => PemsDom.getJson('/d/x')), 400);
    status = 0;
    assert.strictEqual(await refused(() => PemsDom.getJson('/d/x')), 'AbortError');
    assert.deepStrictEqual(toasts, []);

    // the session ended: every way rejects and the user is told, a quiet one too; the same news twice in a row is one toast
    status = 401;
    let now = 0;
    context.Date = { now: () => (now += 5000) };
    for (const run of [() => PemsFetch.answer('/a/x', { method: 'POST' }), () => PemsFetch.request('/d/x', { quiet: true }), () => PemsDom.getJson('/d/x'), () => PemsDom.postJson('/a/x', {})])
        assert.strictEqual(await refused(run), 401);
    assert.deepStrictEqual(toasts, Array(4).fill('Sign in again to continue.'));
    context.Date = { now: () => now };
    await refused(() => PemsDom.getJson('/d/x'));
    assert.strictEqual(toasts.length, 4);

    // no script of ours goes past it
    const root = path.join(__dirname, '..', '..'), own = [];
    ['PEMS.UI/wwwroot', 'PEMS.Web/wwwroot/js', 'PEMS.Web/wwwroot/js/views'].forEach((folder) => fs.readdirSync(path.join(root, folder))
        .filter((name) => name.endsWith('.js') && name !== 'pems-errors.js' && /(^|[^.\w])fetch\(|window\.fetch/m.test(fs.readFileSync(path.join(root, folder, name), 'utf8')))
        .forEach((name) => own.push(folder + '/' + name)));
    assert.deepStrictEqual(own, [], 'use PemsFetch');
    console.log('pems-errors: ok');
})().catch((e) => { console.error(e); process.exit(1); });
