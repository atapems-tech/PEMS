// The filters and the reading pane of a data grid: a chip or a facet takes its filter off again, a facet reads only this site, the choices on the server win
// when the grid knows them, and the pane shows the row it was opened for.
'use strict';
const assert = require('assert');
const page = require('./page.js');
const { create } = require('./small-dom.js');

const made = create('<div><section id="pane" hidden><b data-slot="title"></b><i data-slot="actions"></i><iframe data-slot="frame"></iframe><a data-slot="open"></a></section></div>'
    + '<div id="chips"></div><div id="facets" hidden></div><button id="filters"></button><button id="paneBtn"></button><input id="size"/><div id="root"></div>');
const { document } = made, at = (id) => document.getElementById(id);
const asked = [], kept = {}, did = [];
const window = { PemsTemplate: made.PemsTemplate, location: { origin: 'http://x', href: 'http://x/' } };
page.run({
    window, document, URL, URLSearchParams, setTimeout, clearTimeout, MutationObserver: made.MutationObserver,
    fetch: (url) => { asked.push(url); return Promise.resolve({ ok: true, json: () => Promise.resolve({ items: [{ area: 'North', count: 3 }, { area: 'South', count: 2 }] }) }); }
}, 'pems-grid-filters.js', 'pems-grid-pane.js');
const Grid = window.PemsGridParts, settled = () => new Promise((done) => setTimeout(done, 10));
let stored = [];
Object.assign(Grid, {
    reload: () => did.push('reload'), showFilter: (g, key) => did.push('show ' + key), draw: () => did.push('draw'), rebuild: () => did.push('rebuild'),
    store: (key, value) => { if (value === undefined) return kept[key]; kept[key] = JSON.parse(JSON.stringify(value)); }, storedViews: () => Promise.resolve(stored), parsed: JSON.parse,
    postForm: (url, form) => { did.push('post ' + form.name); return Promise.resolve(); }, idOf: (g, item) => item.id, rowTarget: (g, item) => '/p/part?id=' + item.id,
    actionUrl: (g, action, item) => action.url.replace('{id}', item.id), rowAction: (g, key) => g.actions[key], holds: (when, item) => !when || item[when], icon: () => made.PemsTemplate.clone('dg-row-link'),
    name: (el, label) => el.setAttribute('aria-label', label)
});
const grid = (more) => Object.assign({
    T: { delete: 'Remove', all: 'All' }, root: at('root'), cols: [{ key: 'area', header: 'Area' }], state: { filters: {}, search: '' }, cfg: { pageSize: 50 }, pane: at('pane'),
    S: { pane: 'side', pageSizes: [20, 50], titleField: 'name', previewUrl: '/p/look?id={id}', paneActions: ['edit', 'close'] }, actions: { edit: { url: '/f/edit?id={id}', label: 'Edit' }, close: { url: '/f/close?id={id}', label: 'Close', showWhen: 'open' } },
    el: { chips: at('chips'), facets: at('facets'), filtersBtn: at('filters'), paneBtn: at('paneBtn'), pgSize: at('size') }
}, more);

(async () => {
    const g = grid();
    g.state.filters = { area: 'North', code: '  ' };
    Grid.drawChips(g);
    assert.strictEqual(at('chips').children.length, 1, 'an empty filter has no chip');
    assert.ok(at('chips').textContent.includes('Area: North'));
    assert.strictEqual(at('filters').getAttribute('data-count'), '1');
    at('chips').querySelector('[data-slot="remove"]').click();
    assert.ok(!('area' in g.state.filters));
    assert.deepStrictEqual(did.splice(0), ['show area', 'reload']);
    Grid.drawChips(g);
    assert.ok(at('chips').hidden && !at('filters').hasAttribute('data-count'));

    Grid.setUpFacets(grid({ cfg: { facets: { field: 'area', source: 'https://elsewhere.test/d/areas' } } }));
    assert.strictEqual(asked.length, 0, 'a facet reads no other site');
    const f = grid({ cfg: { facets: { field: 'area', source: '/d/areas' } } });
    Grid.setUpFacets(f);
    await settled();
    const facets = () => at('facets').children, pick = (i) => (facets()[i].matches('[data-slot="btn"]') ? facets()[i] : facets()[i].querySelector('[data-slot="btn"]')).click();
    assert.strictEqual(facets().length, 3, 'all, and one for each value');
    assert.ok(facets()[0].textContent.includes('5') && !at('facets').hidden);
    pick(1);
    assert.strictEqual(f.state.filters.area, 'North');
    pick(1);
    assert.ok(!('area' in f.state.filters), 'the same facet again takes the filter off');

    did.length = 0;
    kept['PemsGrid.settings.root'] = { pane: 'side', pageSize: 20, keys: false };
    const p = grid({ cfg: { pageSize: 50, viewsKey: 'parts' } });
    Grid.setUpPrefs(p);
    assert.deepStrictEqual([p.cfg.pageSize, p.prefs.keys, p.prefs.confirm], [20, false, true]);
    stored = [{ kind: 'view', scope: 'user', name: 'settings', state: '{"pageSize":7000,"keys":true,"pane":"all"}' }];
    Grid.loadPrefs(p);
    await settled();
    assert.deepStrictEqual([p.cfg.pageSize, p.prefs.keys, p.prefs.pane], [20, true, 'side'], 'the server wins, but not with what the grid does not offer');

    Grid.showPane(p, { id: 7, name: 'Pump', open: false });
    const slot = (name) => at('pane').querySelector('[data-slot="' + name + '"]');
    assert.ok(!at('pane').hidden && slot('title').textContent === 'Pump');
    assert.deepStrictEqual([slot('frame').getAttribute('src'), slot('open').getAttribute('href')], ['/p/look?id=7', '/p/part?id=7']);
    assert.strictEqual(slot('actions').children.length, 1, 'an action that does not fit the row is not offered');
    Grid.closePane(p);
    assert.ok(at('pane').hidden && p.paneItem === null && !slot('frame').hasAttribute('src'));
    console.log('pems-grid-side: ok');
})().catch((e) => { console.error(e); process.exit(1); });
