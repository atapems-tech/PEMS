// PEMS.UI data grid. <div data-pems-grid data-config="{...}"> is written by <pems-data-grid>; every text and column comes from the config.
// The rows are read from cfg.url one page at a time (GET ?page=&pageSize=&sort=&q=&f.col=op:value -> { items, total }) and only the rows in view are
// written, so 100,000 rows stay smooth (the scroll height is total x row height; browsers hold about 10 million pixels, some 250,000 rows).
// All markup is a registered script template (dg-*) that the scripts fill. Logical properties only, so the same grid works right to left.
//
// This file starts a grid and is loaded after its parts, which share window.PemsGridParts. Every part function takes the grid `g`: its definition (cfg,
// texts T, settings S), its elements (el), its columns (cols) and its state (the query in `state`, the loaded pages, the selection, the cursor).
//   -columns  columns, header, kept layout      -data     query, pages, requests       -rows    the rows in view, height, status, pager
//   -cells    one maker per column type         -cards    the variant "cards"          -detail  the small table under a row
//   -actions  row actions, opening a row        -bulk     selection and bulk actions   -filters search, chips, facets
//   -views    panels and saved views            -dock     what moves into the toolbar  -pane    reading pane, settings        -keys shortcuts
(function () {
    'use strict';

    var Dom = window.PemsDom, tpl = Dom.tpl, slot = Dom.slot;
    var Grid = window.PemsGridParts;

    // What a variant turns on; a variant that is not listed, or none, is the plain grid: text buttons, the filter row shown, the plain search box, and the
    // filters and counts of the page where the page puts them.
    //   iconTools: buttons with icons only; filterToggle: the filter row behind its button; searchIcon: the search box with its icon;
    //   dock: the page filters, the one-row count strip and the create button move into the grid;
    //   summaryToggle: a one-row strip that starts hidden behind the "Summary counts" button of the grid it is docked in.
    var VARIANTS = {
        minimal: { iconTools: true, filterToggle: true, searchIcon: true, dock: true },
        embedded: { iconTools: true, filterToggle: true, searchIcon: true },
        collapsible: { summaryToggle: true }
    };
    var PARTS = ['scroller', 'head', 'spacer', 'status', 'panel', 'bulk', 'search', 'chips', 'facets', 'pager', 'pgInfo', 'pgSize',
        'prevBtn', 'nextBtn', 'firstBtn', 'lastBtn', 'filtersBtn', 'pageFiltersBtn', 'summaryBtn'];

    function lookOf(variant) { return VARIANTS[variant] || {}; }

    /** The grid object of an element: its definition and its state before the first answer. */
    function gridOf(root) {
        var cfg = JSON.parse(root.getAttribute('data-config'));
        var g = {
            root: root, cfg: cfg, T: cfg.texts, S: cfg.settings || null, look: lookOf(cfg.variant),
            singleRow: cfg.pageSize === 1, fitViewport: cfg.fit === 'viewport',
            stateKey: 'PemsGrid.state.' + root.id, viewsKey: cfg.viewsKey ? 'PemsGrid.views.' + cfg.viewsKey : null,
            cols: cfg.columns.map(function (c) { return Grid.columnOf(c, cfg); }), offsets: {},
            state: { sort: [], filters: {}, search: '', density: cfg.density || 'comfortable' },
            pages: {}, inflight: {}, total: null, failed: false, generation: 0, abort: null, logicalPage: 1, small: null,
            selection: {}, allMatching: false, cursor: -1, opened: {},
            pane: null, paneItem: null, server: { views: [], roles: [], loaded: false }
        };
        g.detail = Grid.detailOf(cfg, g.cols);
        g.defaults = { cols: Grid.layoutOf(g.cols), density: g.state.density };   // what "Reset columns" brings back
        return g;
    }

    /** A toolbar button of the plain grid shows its text; with icon tools the icon stays and the text is its label. */
    function plainTool(g, button, text) {
        if (g.look.iconTools) return;
        button.textContent = text;
        button.classList.remove('pems-grid__tool-icon');
        button.removeAttribute('title');
    }

    function buildShell(g) {
        var T = g.T, el = g.el = {};
        function named(text) { return { attrs: { title: text, 'aria-label': text } }; }
        g.shell = tpl('dg-root', {
            search: { attrs: { placeholder: T.search, 'aria-label': T.search } }, clearBtn: T.clearSelection, pgLabel: T.pageSize || '',
            filtersBtn: named(T.filter), columnsBtn: named(T.columns), densityBtn: named(T.density), viewsBtn: named(T.views), exportBtn: named(T.export),
            firstBtn: named(T.first || 'First page'), prevBtn: named(T.previous || 'Previous page'),
            nextBtn: named(T.next || 'Next page'), lastBtn: named(T.last || 'Last page')
        });
        g.root.appendChild(g.shell);
        PARTS.forEach(function (name) { el[name] = slot(g.shell, name); });
        el.filterRow = slot(g.shell, 'filters');
        el.rowsBox = slot(g.shell, 'rows');
        el.toolbar = g.shell.querySelector('.pems-grid__toolbar');
        el.tools = g.shell.querySelector('.pems-grid__tools');
        if (T.pageSize) el.pgSize.setAttribute('aria-label', T.pageSize);
        [['columnsBtn', T.columns], ['densityBtn', T.density], ['viewsBtn', T.views], ['exportBtn', T.export]].forEach(function (b) {
            plainTool(g, slot(g.shell, b[0]), b[1]);
        });
        if (!g.look.filterToggle) { el.filterRow.hidden = false; el.filtersBtn.hidden = true; }
        if (!g.cfg.exportUrl) slot(g.shell, 'exportBtn').remove();
        if (!g.viewsKey) slot(g.shell, 'viewsBtn').remove();
    }

    function setUpHeight(g) {
        if (!g.singleRow) { Grid.setHeight(g, g.cfg.height + 'px'); return; }
        g.root.classList.add('pems-grid--single-row');
        if (g.cols.some(function (c) { return c.type === 'actions'; })) g.root.classList.add('pems-grid--action-bar');
        Grid.setHeight(g, 'auto', 'none');
    }

    // ---- the buttons of the toolbar, the pager and the bulk bar, by their data-act

    function togglePanel(g, button, kind) { Grid.closePopovers(g, 'panel'); Grid.openPanel(g, kind); }
    function turnGridPage(g, button, kind) { Grid.turnPage(g, kind); }

    var ACTS = {
        searchToggle: function (g) { Grid.toggleSearch(g); },
        pageFilters: function (g) { Grid.togglePageFilters(g); },
        summary: function (g, button) { g.summary.hidden = !g.summary.hidden; Grid.press(button, !g.summary.hidden); },
        filters: function (g, button) { g.el.filterRow.hidden = !g.el.filterRow.hidden; Grid.press(button, !g.el.filterRow.hidden); },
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
            if (!g.shell.contains(e.target)) Grid.closePopovers(g);
            g.shell.querySelectorAll('.pems-grid__more[open]').forEach(function (d) { if (!d.contains(e.target)) d.removeAttribute('open'); });
        });
        Grid.followScroll(g);
        if (g.fitViewport && !g.singleRow) Grid.followWindow(g);
    }

    function initGrid(root) {
        if (root.hasAttribute('data-pems-grid-ready')) return;
        root.setAttribute('data-pems-grid-ready', '');
        var g = gridOf(root);
        Grid.setUpPrefs(g);
        buildShell(g);
        Grid.setUpPageSize(g);
        Grid.setUpSearch(g);
        setUpHeight(g);
        // the order of these is the order of the buttons in the toolbar
        Grid.dockPage(g);
        Grid.setUpBulk(g);
        Grid.setUpPane(g);
        Grid.dockLinks(g);
        Grid.dockNavigation(g);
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

    Object.assign(Grid, { lookOf: lookOf, plainTool: plainTool });
    window.PemsGrid = { init: initGrid, scan: Dom.mount('[data-pems-grid]', initGrid, '[data-pems-grid-ready]') };
})();
