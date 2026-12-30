// PEMS.UI data grid. PemsDataGrid.razor writes <div data-pems-grid data-config="{...}"> with its whole frame: the toolbar, the parts of the page that stand
// in it, the pager. This script fills the rows and answers the buttons; every column comes from the config.
// The rows are read from cfg.url one page at a time (GET ?page=&pageSize=&sort=&q=&f.col=op:value -> { items, total }) and only the rows in view are
// written, so 100,000 rows stay smooth (the scroll height is total x row height; browsers hold about 10 million pixels, some 250,000 rows).
// What it adds is a registered script template (dg-*). Logical properties only, so the same grid works right to left.
//
// This file starts a grid and is loaded after its parts, which share window.PemsGridParts. Every part function takes the grid `g`: its definition (cfg,
// texts T, settings S), its elements (el), its columns (cols) and its state (the query in `state`, the loaded pages, the selection, the cursor).
//   -columns  columns, header, kept layout      -data     query, pages, requests       -rows    the rows in view, height, status, pager
//   -cells    one maker per column type         -cards    the variant "cards"
//   -actions  row actions, opening a row        -bulk     selection and bulk actions   -filters search, chips, facets
//   -views    panels and saved views            -pane     reading pane, settings       -keys    shortcuts
(function () {
    'use strict';

    var Dom = window.PemsDom, slot = Dom.slot;
    var Grid = window.PemsGridParts;

    // the parts of the frame by their data-slot; a list has only the buttons its look and its definition give it
    var PARTS = ['scroller', 'head', 'filters', 'spacer', 'rows', 'status', 'panel', 'bulk', 'search', 'searchWrap', 'chips', 'facets', 'pager', 'pgInfo',
        'pgSize', 'prevBtn', 'nextBtn', 'firstBtn', 'lastBtn', 'searchBtn', 'pageFiltersBtn', 'filtersBtn', 'columnsBtn', 'exportBtn', 'paneBtn', 'pane'];

    /** The grid object of an element: its definition and its state before the first answer. */
    function gridOf(root) {
        var cfg = JSON.parse(root.getAttribute('data-config'));
        var g = {
            root: root, shell: root.querySelector('.pems-grid__shell'), el: {}, cfg: cfg, T: cfg.texts, S: cfg.settings || null,
            singleRow: cfg.pageSize === 1, fitViewport: cfg.fit === 'viewport', bulkBottom: cfg.bulkPosition === 'bottom',
            stateKey: 'PemsGrid.state.' + root.id, viewsKey: cfg.viewsKey ? 'PemsGrid.views.' + cfg.viewsKey : null,
            cols: cfg.columns.map(function (c) { return Grid.columnOf(c, cfg); }), offsets: {},
            state: { sort: [], filters: {}, search: '', density: cfg.density || 'comfortable' },
            pages: {}, inflight: {}, total: null, failed: false, generation: 0, abort: null, logicalPage: 1, small: null,
            selection: {}, allMatching: false, cursor: -1, awaited: null, paneItem: null, server: { views: [], roles: [], loaded: false }
        };
        PARTS.forEach(function (name) { g.el[name] = slot(g.shell, name); });
        g.pane = g.el.pane;
        g.pageFilters = g.shell.querySelector('.pems-grid__pf-pop');
        g.summary = g.shell.querySelector('.pems-grid__summary-dock');
        g.defaults = { cols: Grid.layoutOf(g.cols), density: g.state.density };   // what "Reset columns" brings back
        return g;
    }

    function setUpHeight(g) {
        if (g.singleRow) Grid.setHeight(g, 'auto', 'none'); else Grid.setHeight(g, g.cfg.height + 'px');
    }

    // ---- the buttons of the toolbar, the pager and the bulk bar, by their data-act

    function togglePanel(g, button, kind) { Grid.closePopovers(g, 'panel'); Grid.openPanel(g, kind); }
    function turnGridPage(g, button, kind) { Grid.turnPage(g, kind); }

    var ACTS = {
        searchToggle: function (g) { Grid.toggleSearch(g); },
        pageFilters: function (g) { Grid.togglePageFilters(g); },
        summary: function (g, button) { g.summary.hidden = !g.summary.hidden; Grid.press(button, !g.summary.hidden); },
        filters: function (g, button) { g.el.filters.hidden = !g.el.filters.hidden; Grid.press(button, !g.el.filters.hidden); },
        pane: function (g) { Grid.togglePane(g); },
        columns: togglePanel, density: togglePanel, views: togglePanel, settings: togglePanel,
        export: function (g, link) { link.setAttribute('href', Dom.withQuery(g.cfg.exportUrl, Grid.query(g, 0).toString())); },
        clearSel: function (g) { Grid.clearSelection(g); Grid.draw(g); },
        firstPage: turnGridPage, prevPage: turnGridPage, nextPage: turnGridPage, lastPage: turnGridPage
    };

    function wireGrid(g) {
        g.shell.addEventListener('click', function (e) {
            var button = e.target.closest('[data-act]'), kind = button ? button.getAttribute('data-act') : '';
            if (ACTS[kind]) ACTS[kind](g, button, kind);
        });
        document.addEventListener('click', function (e) {
            var outside = e.composedPath().indexOf(g.shell) < 0 && !e.target.closest('dialog');   // the path: a button that redraws its panel is gone by now
            if (outside && !window.PemsDate.inPicker(e)) Grid.closePopovers(g);
            g.shell.querySelectorAll('.pems-grid__more[open]').forEach(function (d) { if (!d.contains(e.target)) d.removeAttribute('open'); });
        });
        Grid.followScroll(g);
        if (g.fitViewport && !g.singleRow) Grid.followWindow(g);
    }

    function initGrid(root) {
        if (root.hasAttribute('data-pems-grid-ready')) return;
        root.setAttribute('data-pems-grid-ready', '');
        var tools = root.querySelector('.pems-grid__tools');
        var scope = root.parentElement && root.parentElement.closest('.mb-page, .lp-panel, .vs-page, main, section');
        var bar = !root.querySelector('.pems-grid__pf-pop') && scope && scope.querySelector('.pems-page-filters-bar:not([data-pems-docked])');
        if (tools && bar) { bar.setAttribute('data-pems-docked', '1'); tools.insertBefore(bar, tools.firstChild); }
        var g = gridOf(root);
        Grid.setUpPrefs(g);
        Grid.setUpPageSize(g);
        Grid.setUpSearch(g);
        setUpHeight(g);
        Grid.setUpPane(g);
        var kept = Grid.store(g.stateKey);
        if (kept) Grid.applyView(g, kept, true);
        wireGrid(g);
        Grid.loadPrefs(g);
        Grid.setUpFacets(g);
        Grid.setUpKeys(g);
        Grid.rebuild(g);
        Grid.fetchPage(g, 1);
        root.pemsGrid = {
            reload: function () { Grid.reload(g); }, selected: function () { return Object.keys(g.selection); }, state: function () { return Grid.snapshot(g); }
        };
    }

    window.PemsGrid = { init: initGrid, scan: Dom.mount('[data-pems-grid]', initGrid, '[data-pems-grid-ready]') };
})();
