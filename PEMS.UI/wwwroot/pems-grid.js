// PEMS.UI enterprise data grid (SCRUM-54, #32). <div data-pems-grid data-config="{...}"> is written by <pems-data-grid>; every text and column comes from the config.
// The rows are read from cfg.url one page at a time (GET ?page=&pageSize=&sort=&q=&f.col=op:value -> { items, total }) and only the rows in view are written, so 100,000 rows stay smooth
// (the scroll height is total x row height; browsers hold up to about 10 million pixels here, so some 250,000 rows at the default height). Sort (click, shift for more), column filters,
// column picker with pinning, density, selection with bulk actions (ids, or "all matching" with the query), export and saved views (per user, in the browser) are all here.
// SCRUM-845 (R2 F-e): a grid with cfg.settings has a Settings button: each user chooses the reading pane (off or beside the list), mark as read when opened, ask before
// the named delete, page size, density, shortcuts and (through Columns) the chosen and frozen columns; kept per user in the browser and in the saved views store.
// All markup is a registered script template (dg-*); this file only fills it. Logical properties only, so the same grid works right-to-left.
(function () {
    'use strict';

    var OVERSCAN = 6;
    var FILTER_DELAY = 350;
    var CELL_OPS = { '>=': 'gte', '<=': 'lte', '>': 'gt', '<': 'lt', '!=': 'ne', '=': 'eq' };
    // Typed Baseline (owner decision 2026-12-02, SCRUM-937): a grid without a variant (or with the base variant default; SCRUM-1024) is the baseline grid (1cb3670a): text toolbar buttons, the column
    // filter row always shown, the plain search box, the page filters and the one-row count strip where the page puts them, the declared height and widths.
    // The settings each general variant turns on (a variant not listed keeps the baseline):
    // minimal: the SCRUM-846 look: icon-only toolbar (iconTools), the filter row behind the Filters button (filterToggle), the search icon (searchIcon),
    //          the page filters, the one-row count strip and the create button docked into the grid (dock).
    // collapsible (a one-row strip): docked under a minimal grid it starts hidden behind the "Summary counts" toolbar button (summaryToggle, SCRUM-889).
    // toolbar (a one-row action bar): fits its container and its menus open over the content (CSS only).
    // facets (a one-row strip): its counts look clickable (CSS only, SCRUM-846 #622).
    var VARIANTS = { minimal: { iconTools: true, filterToggle: true, searchIcon: true, dock: true }, embedded: { iconTools: true, filterToggle: true, searchIcon: true }, collapsible: { summaryToggle: true }, toolbar: {}, facets: {} };
    var PERSIAN_DATE_FMT = null;
    try { PERSIAN_DATE_FMT = new Intl.DateTimeFormat('fa-IR-u-ca-persian', { timeZone: 'UTC', year: 'numeric', month: '2-digit', day: '2-digit' }); } catch (e) { }

    function tpl(name, values) { return window.PemsTemplate.fill(window.PemsTemplate.clone(name), values || {}); }
    // SCRUM-1385: a saved layout or view with the present keys of the columns: a column names the key it had before (formerKey)
    function presentKeys(view, columns) {
        var now = {};
        columns.forEach(function (c) { if (c.formerKey) now[c.formerKey] = c.key; });
        columns.forEach(function (c) { delete now[c.key]; });   // the key is a column of its own now
        var renamed = function (s) { return now[s.key] ? Object.assign({}, s, { key: now[s.key] }) : s; };
        var filters = {};
        Object.keys(view.filters || {}).forEach(function (k) { filters[now[k] || k] = view.filters[k]; });
        return Object.assign({}, view, { cols: (view.cols || []).map(renamed), sort: (view.sort || []).map(renamed), filters: filters });
    }
    // SCRUM-904: a docked toolbar link keeps no text (only its icon); its label is in aria-label / title
    function linkLabel(a) { return a ? ((a.textContent || '').trim() || a.getAttribute('aria-label') || a.getAttribute('title') || '') : ''; }
    // the dialog is named by its heading, so assistive technology announces what it opens
    function formDialog(title) { var m = tpl('dg-modal', { title: title || '' }); if (title) m.setAttribute('aria-label', title); return m; }
    function slot(el, name) { return el.matches('[data-slot="' + name + '"]') ? el : el.querySelector('[data-slot="' + name + '"]'); }
    function fmt(text, n) { return String(text || '').split('{0}').join(String(n)); }
    function store(key, value) {
        try {
            if (value === undefined) { var raw = window.localStorage.getItem(key); return raw ? JSON.parse(raw) : null; }
            window.localStorage.setItem(key, JSON.stringify(value));
        } catch (e) { /* storage blocked: nothing is remembered */ }
        return null;
    }
    // a page of this site shown in a frame (the form dialog, the reading pane) without its own header, side bar and footer
    function plainFrame(frame, isFormModal) {
        try {
            var doc = frame.contentDocument;
            if (!doc) return;
            doc.querySelectorAll('header, .pems-topbar, .pems-sidebar, aside.pems-sidebar, footer').forEach(function (el) { el.style.display = 'none'; });
            if (isFormModal) {
                doc.querySelectorAll('main > h1, main > h2, main > .pems-form__title, .pems-form-page > h1, .pems-form-page > h2, #pemsMainContent > h1, #pemsMainContent > h2, .pems-form__title').forEach(function (el) { el.style.display = 'none'; });
            }
            var mainEl = doc.querySelector('main');
            if (mainEl) { mainEl.style.margin = '0'; mainEl.style.padding = '1rem 1.25rem'; mainEl.style.maxWidth = '100%'; }
            if (doc.body) { doc.body.style.paddingTop = '0'; }
            if (isFormModal) {
                var card = frame.closest('.pems-grid__modal-card');
                if (card) {
                    var fit = function () {
                        var h = (mainEl ? mainEl.scrollHeight : (doc.body ? doc.body.scrollHeight : 0)) + 68;
                        if (h > 180) card.style.blockSize = Math.min(Math.max(h, 240), Math.floor(window.innerHeight * 0.88)) + 'px';
                    };
                    setTimeout(fit, 80);
                    setTimeout(fit, 320);
                }
            }
        } catch (e) { }
    }
    function token() { var el = document.querySelector('input[name="__RequestVerificationToken"]'); return el ? el.value : ''; }
    /** A form post to an action of the site (the answer is JSON); used for the saved views kept on the server (SCRUM-793). */
    function postForm(url, fields) {
        return fetch(url, { method: 'POST', credentials: 'same-origin', headers: { 'Accept': 'application/json', 'Content-Type': 'application/x-www-form-urlencoded', 'RequestVerificationToken': token() },
            body: Object.keys(fields).map(function (k) { return encodeURIComponent(k) + '=' + encodeURIComponent(fields[k]); }).join('&') });
    }

    function init(root) {
        if (root.getAttribute('data-pems-grid-ready') !== null) return;
        root.setAttribute('data-pems-grid-ready', '');
        var cfg = JSON.parse(root.getAttribute('data-config'));
        var T = cfg.texts;
        var stateKey = 'PemsGrid.state.' + root.id;
        var viewsKey = cfg.viewsKey ? 'PemsGrid.views.' + cfg.viewsKey : null;

        var cols = cfg.columns.map(function (c) { return { key: c.key, actions: c.actions || [], header: c.header, type: c.type || 'text', width: c.width || 140, sortable: c.sortable !== false, filterable: c.filterable !== false, visible: !c.hidden, pinned: c.pinned || (c.type === 'actions' && cfg.pageSize !== 1 && (c.width || 140) <= 220 ? 'end' : null), align: c.align || null, href: c.href || null, icon: c.icon || null, iconOff: c.iconOff || null, subtitleKey: c.subtitleKey || null, tones: c.tones || null, toneField: c.toneField || null, icons: c.icons || null, labels: c.labels || null, showAvatar: !!c.showAvatar, action: c.action || null, hideZero: !!c.hideZero, inlineActions: c.inlineActions || 3, revealOnHover: !!c.revealOnHover, overdueField: c.overdueField || null }; });
        // SCRUM-947 (R4): a count button per row that opens a small table of the items of an array value of the row; its column is neither sorted nor filtered
        var detail = cfg.rowDetail && cfg.rowDetail.key && Array.isArray(cfg.rowDetail.columns) && cfg.rowDetail.columns.length ? cfg.rowDetail : null;
        if (detail) cols.forEach(function (c) { if (c.key === detail.column) { c.sortable = false; c.filterable = false; } });
        var opened = {};                // SCRUM-947: row index -> { id, h } of an opened detail table (h: its measured height)
        var state = { sort: [], filters: {}, search: '', density: cfg.density || 'comfortable' };
        // SCRUM-929: the definition's layout, brought back by Reset columns
        var defaults = { cols: cols.map(function (c) { return { key: c.key, visible: c.visible, pinned: c.pinned, width: c.width }; }), density: state.density };
        var pages = {};                 // page number -> rows
        var inflight = {};
        var total = null;
        var selection = {};             // id -> true
        var allMatching = false;
        var failed = false;
        var generation = 0;             // a late answer of an older query is ignored
        var abortCtrl = null;           // SCRUM-1248: cancels superseded in-flight fetches
        var lastSmallState = null;      // SCRUM-1248: avoids fitViewportHeight reflow on every scroll frame
        var logicalPage = 1;            // SCRUM-868: a short last page cannot be derived from clamped scrollTop
        var cursor = -1;                // SCRUM-845: the row index the keyboard shortcuts act on (-1: none)
        // SCRUM-845 (R2 F-e): the personal settings of the list; without cfg.settings every choice keeps the behaviour of a grid without them
        var S = cfg.settings || null;
        var prefsKey = 'PemsGrid.settings.' + root.id;
        var prefs = { pane: S ? S.pane : 'off', markRead: S ? S.markRead !== false : false, confirm: true, keys: true, pageSize: null };
        if (S) { prefs.confirm = S.confirm !== false; mergePrefs(store(prefsKey)); }
        var serverPrefsKey = S && cfg.viewsKey ? cfg.viewsKey + '.settings' : null;
        function mergePrefs(kept) {
            if (!kept || typeof kept !== 'object') return;
            if (kept.pane === 'off' || kept.pane === 'side') prefs.pane = kept.pane;
            ['markRead', 'confirm', 'keys'].forEach(function (k) { if (typeof kept[k] === 'boolean') prefs[k] = kept[k]; });
            if (S && S.pageSizes.indexOf(kept.pageSize) >= 0) prefs.pageSize = kept.pageSize;
        }
        function savePrefs() {
            store(prefsKey, prefs);
            if (serverPrefsKey) postForm('/a/grid-view-save', { viewsKey: serverPrefsKey, name: 'settings', scope: 'user', state: JSON.stringify(prefs) }).catch(function () { /* offline: the browser keeps them */ });
        }
        if (S && prefs.pageSize && cfg.pageSize !== 1) cfg.pageSize = prefs.pageSize;

        var shell = tpl('dg-root', {
            search: { attrs: { placeholder: T.search, 'aria-label': T.search } },
            filtersBtn: { attrs: { title: T.filter, 'aria-label': T.filter } },
            columnsBtn: { attrs: { title: T.columns, 'aria-label': T.columns } },
            densityBtn: { attrs: { title: T.density, 'aria-label': T.density } },
            viewsBtn: { attrs: { title: T.views, 'aria-label': T.views } },
            exportBtn: { attrs: { title: T.export, 'aria-label': T.export } },
            clearBtn: T.clearSelection
        });
        root.appendChild(shell);
        var scroller = slot(shell, 'scroller'), head = slot(shell, 'head'), filterRow = slot(shell, 'filters'), spacer = slot(shell, 'spacer'), rowsBox = slot(shell, 'rows');
        var statusEl = slot(shell, 'status'), panel = slot(shell, 'panel'), bulk = slot(shell, 'bulk'), searchEl = slot(shell, 'search');
        var chipsEl = slot(shell, 'chips'), filtersBtn = slot(shell, 'filtersBtn'), pageFiltersBtn = slot(shell, 'pageFiltersBtn'), summaryBtn = slot(shell, 'summaryBtn'), pagerEl = slot(shell, 'pager'), pgInfo = slot(shell, 'pgInfo'), pgSize = slot(shell, 'pgSize'), prevBtn = slot(shell, 'prevBtn'), nextBtn = slot(shell, 'nextBtn'), firstBtn = slot(shell, 'firstBtn'), lastBtn = slot(shell, 'lastBtn'), pgLabel = slot(shell, 'pgLabel');
        if (prevBtn) { prevBtn.setAttribute('aria-label', T.previous || 'Previous page'); prevBtn.setAttribute('title', T.previous || 'Previous page'); }
        if (nextBtn) { nextBtn.setAttribute('aria-label', T.next || 'Next page'); nextBtn.setAttribute('title', T.next || 'Next page'); }
        // SCRUM-937 (re-audit): the baseline pager: First, Previous, Next, Last, the "Rows per page" label and "Showing 1-20 of 57 records"
        if (firstBtn) { firstBtn.setAttribute('aria-label', T.first || 'First page'); firstBtn.setAttribute('title', T.first || 'First page'); }
        if (lastBtn) { lastBtn.setAttribute('aria-label', T.last || 'Last page'); lastBtn.setAttribute('title', T.last || 'Last page'); }
        if (pgLabel) pgLabel.textContent = T.pageSize || '';
        if (pgSize && T.pageSize) pgSize.setAttribute('aria-label', T.pageSize);
        var dockedPageFilters = null, dockedSummary = null;
        var look = VARIANTS[cfg.variant || ''] || {};
        var fitViewport = cfg.fit === 'viewport';   // G-04: auto-fit to the window only when the screen asks for it
        // G-01: the baseline toolbar has text buttons; minimal keeps the icons (the label stays the tooltip)
        if (!look.iconTools) {
            [['columnsBtn', T.columns], ['densityBtn', T.density], ['viewsBtn', T.views], ['exportBtn', T.export]].forEach(function (p) {
                var b = slot(shell, p[0]);
                if (b) { b.textContent = p[1]; b.classList.remove('pems-grid__tool-icon'); b.removeAttribute('title'); }
            });
        }
        // G-02: the baseline shows the column filter row; minimal hides it behind the Filters button (the button still counts the active filters there)
        if (!look.filterToggle) { filterRow.hidden = false; if (filtersBtn) filtersBtn.hidden = true; }
        // G-03: the baseline search box has no icon wrapper
        if (!look.searchIcon) {
            var searchWrap = searchEl.parentElement;
            if (searchWrap && searchWrap.classList.contains('pems-grid__search-wrap')) { searchWrap.parentElement.insertBefore(searchEl, searchWrap); searchWrap.remove(); }
        }
        if (pgSize && S && cfg.pageSize !== 1) window.PemsTemplate.options(pgSize, S.pageSizes.map(function (n) { return { value: String(n), text: String(n) }; }));
        if (pgSize) {
            if (!pgSize.querySelector('option[value="' + cfg.pageSize + '"]')) {
                pgSize.appendChild(tpl('dg-view-option', { option: { text: String(cfg.pageSize), attrs: { value: String(cfg.pageSize) } } }));
            }
            pgSize.value = String(cfg.pageSize);
            pgSize.addEventListener('change', function () { cfg.pageSize = parseInt(pgSize.value, 10) || 50; if (S) { prefs.pageSize = cfg.pageSize; savePrefs(); } reload(true); });
        }
        var singleRow = cfg.pageSize === 1;
        var searchWrap = shell.querySelector('.pems-grid__search-wrap');
        var searchBtn = null;
        if (!singleRow && look.iconTools && searchWrap) {
            searchWrap.classList.add('pems-grid__search-pop');
            searchWrap.hidden = true;
            var toolsForSearch = shell.querySelector('.pems-grid__tools');
            if (toolsForSearch) {
                searchBtn = slot(tpl('dg-search-btn', { button: { attrs: { title: T.search, 'aria-label': T.search } } }), 'button');
                toolsForSearch.insertBefore(searchBtn, toolsForSearch.firstChild);
            }
        }
        function closePopovers(except) {
            if (except !== 'panel' && !panel.hidden) panel.hidden = true;
            if (except !== 'search' && searchBtn && searchWrap && !searchWrap.hidden) {
                searchWrap.hidden = true;
                searchBtn.setAttribute('aria-pressed', 'false');
                searchBtn.classList.remove('is-active');
            }
            if (except !== 'pageFilters' && dockedPageFilters && !dockedPageFilters.hidden) {
                dockedPageFilters.hidden = true;
                if (pageFiltersBtn) { pageFiltersBtn.setAttribute('aria-pressed', 'false'); pageFiltersBtn.classList.remove('is-active'); }
            }
        }
        function openSearchPop() {
            if (searchBtn && searchWrap) {
                closePopovers('search');
                searchWrap.hidden = false;
                searchBtn.setAttribute('aria-pressed', 'true');
                searchBtn.classList.add('is-active');
            }
            searchEl.focus();
            searchEl.select();
        }
        if (singleRow) {
            root.classList.add('pems-grid--single-row');
            if (cols.some(function (c) { return c.type === 'actions'; })) {
                root.classList.add('pems-grid--action-bar');
            }
            scroller.style.maxBlockSize = 'none';
            scroller.style.blockSize = 'auto';
        } else {
            scroller.style.maxBlockSize = cfg.height + 'px';
            scroller.style.blockSize = cfg.height + 'px';
            // G-09, type minimal only: adopt the preceding page filters behind a toolbar button and the one-row count strip into the grid footer;
            // the baseline leaves both where the page puts them (filters and counts above the list)
            var host = root.parentElement;
            if (host && look.dock) {
                var pf = host.querySelector('.pems-page-filters:not([data-pems-docked])');
                if (pf && pageFiltersBtn && (pf.compareDocumentPosition(root) & Node.DOCUMENT_POSITION_FOLLOWING)) {
                    pf.setAttribute('data-pems-docked', '1');
                    pf.classList.add('pems-grid__pf-pop');
                    pf.hidden = true;
                    dockedPageFilters = pf;
                    var tb = shell.querySelector('.pems-grid__toolbar');
                    if (tb && tb.nextSibling) shell.insertBefore(pf, tb.nextSibling);
                    else shell.appendChild(pf);
                    pageFiltersBtn.hidden = false;
                    pageFiltersBtn.setAttribute('title', T.filter || 'Filters');
                    pageFiltersBtn.setAttribute('aria-label', T.filter || 'Filters');
                    var activePf = 0;
                    pf.querySelectorAll('input:not([type="hidden"]):not([type="submit"]), select').forEach(function (inp) {
                        if (String(inp.value || '').trim() !== '') activePf++;
                    });
                    if (activePf > 0) pageFiltersBtn.setAttribute('data-count', String(activePf));
                }
                // SCRUM-889: a one-row grid with an actions column is an action bar, never a summary strip (its rows may not be loaded yet, so read its configuration)
                var isActionStrip = function (g) { if (g.classList.contains('pems-grid--action-bar') || g.querySelector('.pems-grid__cell--actions')) return true; try { return (JSON.parse(g.getAttribute('data-config') || '{}').columns || []).some(function (c) { return c.type === 'actions'; }); } catch (e) { return false; } };
                var kpi = host.querySelector('.pems-grid--single-row:not([data-pems-docked])');
                var kpiVariant = kpi ? (VARIANTS[kpi.getAttribute('data-pems-variant') || ''] || {}) : {};
                if (kpi && kpi !== root && !isActionStrip(kpi) && (kpi.compareDocumentPosition(root) & Node.DOCUMENT_POSITION_FOLLOWING)) {
                    kpi.setAttribute('data-pems-docked', '1');
                    kpi.classList.add('pems-grid__summary-dock');
                    shell.appendChild(kpi);
                    // SCRUM-889: in a mode with summaryToggle the strip stays hidden until the toolbar button shows it (the baseline's "Summary counts")
                    if (summaryBtn && kpiVariant.summaryToggle) {
                        kpi.hidden = true;
                        dockedSummary = kpi;
                        summaryBtn.hidden = false;
                        summaryBtn.setAttribute('title', T.summary || 'Summary counts');
                        summaryBtn.setAttribute('aria-label', T.summary || 'Summary counts');
                    }
                }
                // type minimal: the list page's create button moves into the grid toolbar. How it opens is the form's own setting (G-12:
                // openIn page, the default, or dialog), applied for every /f/ link by the click handler below, never here.
                var createLink = document.querySelector('main section > a.btn[href^="/f/"]:not([data-pems-docked])');
                if (createLink) {
                    createLink.setAttribute('data-pems-docked', '1');
                    createLink.classList.add('btn-sm', 'pems-grid__create-btn');
                    var toolsBox = shell.querySelector('.pems-grid__tools');
                    if (toolsBox) toolsBox.appendChild(createLink);
                }
            }
        }
        if (!cfg.exportUrl) slot(shell, 'exportBtn').remove();
        if (!viewsKey) slot(shell, 'viewsBtn').remove();
        var bulkBottom = cfg.bulkPosition === 'bottom';
        if (bulkBottom) {
            bulk.classList.add('pems-grid__bulk--bottom');
            shell.appendChild(bulk);
            var clearBtnEl = slot(bulk, 'clearBtn');
            if (clearBtnEl) { clearBtnEl.textContent = '×'; clearBtnEl.setAttribute('title', T.clearSelection || 'Clear'); clearBtnEl.setAttribute('aria-label', T.clearSelection || 'Clear'); }
        }

        // ---- SCRUM-845 (R2 F-e): the Settings button and the reading pane (the scroller and the pane side by side in a body box)
        var pane = null, paneBox = null, paneFrame = null, paneOpen = null, paneTitle = null, paneActionsBox = null, paneActiveId = null, paneBtn = null;
        if (S && !singleRow) {
            var toolsEl = shell.querySelector('.pems-grid__tools');
            if (S.previewUrl && toolsEl) {
                paneBtn = slot(tpl('dg-pane-btn', { button: { attrs: { title: S.texts.readingPane, 'aria-label': S.texts.readingPane } } }), 'button');
                if (!look.iconTools) { paneBtn.textContent = S.texts.readingPane; paneBtn.classList.remove('pems-grid__tool-icon'); paneBtn.removeAttribute('title'); }
                paneBtn.addEventListener('click', function () {
                    if (pane && !pane.hidden) {
                        prefs.pane = 'off'; savePrefs(); closePane();
                    } else {
                        prefs.pane = 'side'; savePrefs();
                        var targetItem = (cursor >= 0 ? rowAt(cursor) : null) || rowAt(0);
                        if (targetItem && previewOf(targetItem)) showPane(targetItem);
                        else if (paneBtn) paneBtn.setAttribute('aria-pressed', 'true');
                    }
                });
                toolsEl.appendChild(paneBtn);
            }
            var setBtn = slot(tpl('dg-settings-btn', { button: { attrs: { title: S.texts.settings, 'aria-label': S.texts.settings } } }), 'button');
            if (!look.iconTools) { setBtn.textContent = S.texts.settings; setBtn.classList.remove('pems-grid__tool-icon'); setBtn.removeAttribute('title'); }
            if (toolsEl) toolsEl.appendChild(setBtn);
            paneBox = tpl('dg-body');
            scroller.parentNode.insertBefore(paneBox, scroller);
            slot(paneBox, 'main').appendChild(scroller);
            pane = tpl('dg-pane', { open: S.texts.openPage, close: { attrs: { 'aria-label': S.texts.close, title: S.texts.close } } });
            pane.hidden = true;
            pane.setAttribute('aria-label', S.texts.readingPane);
            paneFrame = slot(pane, 'frame'); paneOpen = slot(pane, 'open'); paneTitle = slot(pane, 'title'); paneActionsBox = slot(pane, 'actions');
            paneFrame.setAttribute('title', S.texts.readingPane);
            paneFrame.addEventListener('load', function () { plainFrame(paneFrame); });
            slot(pane, 'close').addEventListener('click', function () { closePane(); scroller.focus(); });
            paneBox.appendChild(pane);
        }
        function previewOf(item) {
            if (!item || !S) return null;
            return S.previewUrl ? actionUrl({ url: S.previewUrl }, item) || null : rowTarget(item);
        }
        function paneOn(item) { return !!(pane && prefs.pane === 'side' && previewOf(item)); }
        function showPane(item) {
            var href = previewOf(item);
            if (!href) return;
            paneActiveId = item && cfg.idField ? String(item[cfg.idField]) : null;
            if (paneTitle) paneTitle.textContent = (S.titleField && item && item[S.titleField] != null) ? String(item[S.titleField]) : '';
            if (paneActionsBox) {
                paneActionsBox.textContent = '';
                if (Array.isArray(S.paneActions) && S.paneActions.length) {
                    S.paneActions.forEach(function (key) {
                        var a = rowAction(key);
                        if (!a || !holds(a.showWhen, item)) return;
                        var url = actionUrl(a, item);
                        var el = tpl('dg-row-link'), node = slot(el, 'link');
                        var ic = iconOf(a);
                        if (ic) node.appendChild(tpl('dg-row-icon', { icon: { attrs: { class: 'bi ' + ic, 'aria-hidden': 'true' } } }));
                        node.setAttribute('href', url);
                        node.setAttribute('title', a.label);
                        node.setAttribute('aria-label', a.label);
                        node.classList.add('pems-grid__icon-btn', 'text-body-secondary');
                        paneActionsBox.appendChild(el);
                    });
                }
            }
            paneFrame.setAttribute('src', href);
            paneOpen.setAttribute('href', rowTarget(item) || href);
            if (paneBtn) paneBtn.setAttribute('aria-pressed', 'true');
            if (pane.hidden) { pane.hidden = false; paneBox.classList.add('has-pane'); offsets = layoutColumns(); buildHeader(); }
            draw();
        }
        function closePane() {
            if (!pane || pane.hidden) return;
            paneActiveId = null;
            pane.hidden = true; paneFrame.removeAttribute('src'); paneBox.classList.remove('has-pane');
            if (paneBtn) paneBtn.setAttribute('aria-pressed', 'false');
            offsets = layoutColumns(); buildHeader(); draw();
        }
        // the action of the row action column with this key
        function rowAction(key) {
            var found = null;
            cfg.columns.forEach(function (c) { (c.actions || []).forEach(function (a) { if (!found && a.key === key) found = a; }); });
            return found;
        }
        // SCRUM-845: opening a row runs the user's "mark as read" quietly (keepalive: the page may already be leaving); the row loses its emphasis
        function markRead(item) {
            if (!S || !S.markReadAction || !prefs.markRead || !item) return;
            if (cfg.emphasisField && !item[cfg.emphasisField]) return;
            var a = rowAction(S.markReadAction);
            if (!a || a.method !== 'post' || !holds(a.showWhen, item)) return;
            fetch(actionUrl(a, item), { method: 'POST', keepalive: true, credentials: 'same-origin', headers: { 'Accept': 'application/json', 'Content-Type': 'application/x-www-form-urlencoded', 'RequestVerificationToken': token() }, body: postedValues(a, String(item[cfg.idField]), item) })
                .then(function (r) { if (r.ok && cfg.emphasisField) { item[cfg.emphasisField] = false; draw(); } })
                .catch(function () { /* the row stays as it was */ });
        }
        // a row opens in the reading pane when the user chose it, else its page (as before)
        function openRow(item, index) {
            if (!item) return;
            if (paneOn(item)) { markRead(item); showPane(item); if (index >= 0 && index !== cursor) { cursor = index; draw(); } return; }
            var target = rowTarget(item);
            if (!target) return;
            markRead(item);
            window.location.href = target;
        }
        // the user may turn off the confirmation of the named action (the baseline "confirm before trash"); every other confirmation stays
        function asks(a) { return !!a.confirm && !(S && S.confirmAction && a.key === S.confirmAction && prefs.confirm === false); }
        function drawSettings() {
            var X = S.texts;
            function choice(label, items, value, onChange) {
                var row = tpl('dg-setting-select', { text: label });
                var sel = slot(row, 'select');
                window.PemsTemplate.options(sel, items.map(function (i) { return { value: i[0], text: i[1], selected: i[0] === value }; }));
                sel.addEventListener('change', function () { onChange(sel.value); });
                panel.appendChild(row);
            }
            function check(label, on, onChange) {
                var row = tpl('dg-setting-check', { text: label });
                var box = slot(row, 'box');
                box.checked = on;
                box.addEventListener('change', function () { onChange(box.checked); });
                panel.appendChild(row);
            }
            if (pane) choice(X.readingPane, [['off', X.paneOff], ['side', X.paneSide]], prefs.pane, function (v) {
                prefs.pane = v; savePrefs();
                if (v === 'off') closePane(); else if (cursor >= 0) { var it = rowAt(cursor); if (paneOn(it)) showPane(it); }
            });
            choice(T.density, [['comfortable', T.comfortable], ['compact', T.compact]], state.density, function (v) { state.density = v; offsets = layoutColumns(); draw(); remember(); });
            if (pgSize) choice(T.pageSize, S.pageSizes.map(function (n) { return [String(n), String(n)]; }), String(cfg.pageSize), function (v) {
                cfg.pageSize = parseInt(v, 10) || cfg.pageSize; pgSize.value = String(cfg.pageSize); prefs.pageSize = cfg.pageSize; savePrefs(); reload(true);
            });
            if (S.markReadAction) check(X.markRead, prefs.markRead, function (on) { prefs.markRead = on; savePrefs(); });
            if (S.confirmAction) check(X.confirm, prefs.confirm, function (on) { prefs.confirm = on; savePrefs(); });
            if (cfg.keys && cfg.keys.length) check(X.shortcuts, prefs.keys, function (on) { prefs.keys = on; savePrefs(); });
            // the chosen and frozen columns are the Columns panel (check box and pin of each column)
            var colsChoice = tpl('dg-menu-choice', { text: T.columns });
            colsChoice.addEventListener('click', function () { openPanel('columns'); });
            panel.appendChild(colsChoice);
        }
        // the choices kept on the server follow the user to another device; they win over the ones of this browser
        if (serverPrefsKey) {
            fetch('/d/grid-views?f.viewsKey=eq:' + encodeURIComponent(serverPrefsKey) + '&pageSize=10', { headers: { 'Accept': 'application/json' }, credentials: 'same-origin' })
                .then(function (r) { return r.ok ? r.json() : Promise.reject(r.status); })
                .then(function (d) {
                    var v = (d.items || []).filter(function (i) { return i.kind === 'view' && i.scope === 'user' && i.name === 'settings'; })[0];
                    var kept = v ? parseState(v.state) : null;
                    if (!kept) return;
                    var before = cfg.pageSize;
                    mergePrefs(kept);
                    store(prefsKey, prefs);
                    if (prefs.pane === 'off') closePane();
                    if (prefs.pageSize && prefs.pageSize !== before) { cfg.pageSize = prefs.pageSize; if (pgSize) pgSize.value = String(cfg.pageSize); reload(true); }
                })
                .catch(function () { /* no answer or no right: the choices of this browser stay */ });
        }

        // ---- remembered layout (widths, visibility, pinning, density) of this user and grid
        var saved = store(stateKey);
        if (saved) applyView(saved, true);

        function snapshot() {
            return { cols: cols.map(function (c) { return { key: c.key, visible: c.visible, pinned: c.pinned, width: c.width }; }), sort: state.sort, filters: state.filters, search: state.search, density: state.density };
        }
        function applyView(v, quiet) {
            v = presentKeys(v, cfg.columns);
            if (Array.isArray(v.cols) && v.cols.length) {
                var byKey = {};
                cols.forEach(function (c) { byKey[c.key] = c; });
                var ordered = [];
                v.cols.forEach(function (s) {
                    var c = byKey[s.key];
                    if (c) {
                        c.visible = s.visible;
                        c.pinned = s.pinned;
                        c.width = s.width || c.width;
                        ordered.push(c);
                        delete byKey[s.key];
                    }
                });
                cols.forEach(function (c) { if (byKey[c.key]) ordered.push(c); });
                cols = ordered;
            }
            if (!quiet) { state.sort = v.sort || []; state.filters = v.filters || {}; state.search = v.search || ''; }
            state.density = v.density || state.density;
        }
        function remember() { store(stateKey, snapshot()); }
        // SCRUM-929 (baseline "Reset columns"): forget this user's widths, order, hidden and pinned columns and density; the sort, filters and search stay
        function resetColumns() {
            var byKey = {};
            cols.forEach(function (c) { byKey[c.key] = c; });
            var restored = [];
            defaults.cols.forEach(function (d) {
                var c = byKey[d.key];
                if (c) { c.visible = d.visible; c.pinned = d.pinned; c.width = d.width; restored.push(c); delete byKey[d.key]; }
            });
            cols.forEach(function (c) { if (byKey[c.key]) restored.push(c); });
            cols = restored;
            state.density = defaults.density;
            try { window.localStorage.removeItem(stateKey); } catch (e) { /* storage blocked: nothing was remembered */ }
            panel.hidden = true;
            offsets = layoutColumns(); buildHeader(); draw();
            var btn = slot(shell, 'columnsBtn'); if (btn && btn.focus) btn.focus();
        }

        function hasSubtitleCol() { return cols.some(function (c) { return c.visible && !!c.subtitleKey; }); }
        function rowHeight() {
            if (hasSubtitleCol()) return state.density === 'compact' ? 46 : 56;
            return state.density === 'compact' ? Math.round(cfg.rowHeight * 0.72) : cfg.rowHeight;
        }
        function visibleCols() { return cols.filter(function (c) { return c.visible; }); }

        // ---- the column template and the pinned offsets (with global horizontal auto-fit)
        function layoutColumns() {
            var vc = visibleCols(), parts = [], offsets = {}, startOffset = 0, endOffset = 0, i;
            root.style.setProperty('--grid-row-height', rowHeight() + 'px');
            var selW = cfg.selectable ? 44 : 0;
            if (cfg.selectable) { parts.push('44px'); startOffset = 44; }

            var avail = !singleRow && fitViewport ? scroller.clientWidth : 0;   // G-04: without fit the declared widths stay as they are
            var rawWidths = vc.map(function (c) { return c.width || 140; });
            var effWidths = rawWidths.slice();

            if (avail > 0 && vc.length > 0) {
                var fixedSum = selW, flexSum = 0;
                vc.forEach(function (c, idx) {
                    if (c.type === 'actions' || c.pinned) fixedSum += rawWidths[idx];
                    else flexSum += rawWidths[idx];
                });
                var totalRaw = fixedSum + flexSum;
                var targetFlex = Math.max(0, avail - fixedSum);

                if (flexSum > 0 && totalRaw !== avail) {
                    var scale = targetFlex / flexSum;
                    effWidths = vc.map(function (c, idx) {
                        if (c.type === 'actions' || c.pinned) return rawWidths[idx];
                        var minW = c.subtitleKey ? Math.max(240, Math.min(c.width || 280, 320))
                            : c.type === 'icon' ? 42
                            : (c.type === 'number' || c.type === 'bool' || c.type === 'boolean') ? 56
                            : c.type === 'badge' ? 92
                            : (c.type === 'date' || c.type === 'due-date') ? 98
                            : 108;
                        return Math.max(minW, Math.round(rawWidths[idx] * scale));
                    });
                }
            }

            vc.forEach(function (c, idx) { parts.push(effWidths[idx] + 'px'); });
            vc.forEach(function (c, idx) { if (c.pinned === 'start') { offsets[c.key] = startOffset; startOffset += effWidths[idx]; } });
            for (i = vc.length - 1; i >= 0; i--) if (vc[i].pinned === 'end') { offsets[vc[i].key] = endOffset; endOffset += effWidths[i]; }
            var width = parts.reduce(function (s, p) { return s + parseInt(p, 10); }, 0);
            [head, filterRow, rowsBox].forEach(function (el) { el.style.setProperty('--dg-cols', parts.join(' ')); el.style.inlineSize = width + 'px'; });
            scroller.classList.toggle('is-compact', state.density === 'compact');
            return offsets;
        }
        function fitViewportHeight() {
            if (singleRow) return;
            if (!fitViewport) { scroller.style.blockSize = cfg.height + 'px'; scroller.style.maxBlockSize = cfg.height + 'px'; return; }
            if (root.closest('.tab-pane') && !root.closest('.tab-pane.active')) return;
            var rect = scroller.getBoundingClientRect();
            if (rect.width <= 0) return;
            var footer = shell.querySelector('.pems-grid__footer');
            var footerH = footer ? footer.offsetHeight : 44;
            var kpiDock = shell.querySelector('.pems-grid__summary-dock');
            var kpiH = kpiDock ? kpiDock.offsetHeight : 0;
            var bulkH = (bulkBottom && bulk && !bulk.hidden) ? bulk.offsetHeight + 6 : 0;
            var target = Math.max(320, Math.floor(window.innerHeight - rect.top - footerH - kpiH - bulkH - 18));
            scroller.style.blockSize = target + 'px';
            scroller.style.maxBlockSize = target + 'px';
        }
        var fitRaf = 0;
        function scheduleAutoFit() {
            if (fitRaf) return;
            fitRaf = requestAnimationFrame(function () {
                fitRaf = 0;
                fitViewportHeight();
                offsets = layoutColumns();
                draw();
            });
        }
        if (!singleRow && fitViewport) {
            window.addEventListener('resize', scheduleAutoFit);
            if (typeof ResizeObserver !== 'undefined') {
                new ResizeObserver(scheduleAutoFit).observe(root);
            }
            requestAnimationFrame(scheduleAutoFit);
        }
        // G-07: clickable count facets in the footer, declared by the screen: facets { field: the column they filter, source: a /d/ data source
        // whose rows carry that field and a count } (SCRUM-846 had this for the equipment list only, by its id)
        var facetCfg = cfg.facets && cfg.facets.field && typeof cfg.facets.source === 'string' && cfg.facets.source.charAt(0) === '/' && cfg.facets.source.charAt(1) !== '/' ? cfg.facets : null;
        if (facetCfg && !singleRow) {
            var facetsBox = slot(shell, 'facets');
            var facetField = facetCfg.field;
            if (facetsBox) {
                var facetData = [];
                var shownActive = null;
                // SCRUM-903: the pill writes the value as the same plain text a typed column filter writes, so the query, the
                // filter input and the chip all show it; the pills follow the filter when it is cleared or changed elsewhere
                function activeFacet() {
                    var v = state.filters[facetField];
                    if (v && typeof v === 'object') v = v.value;   // a saved view from before this fix
                    return String(v || '').trim();
                }
                function renderFacets() {
                    if (!facetData.length) return;
                    var activeVal = activeFacet();
                    if (shownActive === activeVal && facetsBox.childElementCount) return;
                    shownActive = activeVal;
                    facetsBox.textContent = '';
                    var totalAll = facetData.reduce(function (s, x) { return s + (x.count || 0); }, 0);
                    var items = [{ value: '', label: T.all || 'All', count: totalAll }]
                        .concat(facetData.map(function (x) { var v = x[facetField] === null || x[facetField] === undefined ? '' : String(x[facetField]); return { value: v, label: v, count: x.count }; }))
                        .filter(function (it, i) { return i === 0 || it.value !== ''; });
                    items.forEach(function (it) {
                        var node = tpl('dg-facet-chip', { label: it.label, count: String(it.count) });
                        var btn = slot(node, 'btn');
                        var isOn = (it.value === '' && !activeVal) || (it.value !== '' && activeVal === it.value);
                        btn.classList.toggle('is-active', isOn);
                        btn.addEventListener('click', function () {
                            if (!it.value || activeVal === it.value) {
                                delete state.filters[facetField];
                            } else {
                                state.filters[facetField] = it.value;
                            }
                            var typed = root.querySelector('input[data-key="' + facetField + '"]');
                            if (typed) typed.value = state.filters[facetField] || '';
                            renderFacets();
                            reload(true);
                        });
                        facetsBox.appendChild(node);
                    });
                    facetsBox.hidden = false;
                }
                root.pemsRefreshFacets = renderFacets;
                fetch(facetCfg.source + (facetCfg.source.indexOf('?') < 0 ? '?' : '&') + 'page=1&pageSize=100', { headers: { 'Accept': 'application/json' } })
                    .then(function (r) { return r.ok ? r.json() : null; })
                    .then(function (d) {
                        if (d && Array.isArray(d.items) && d.items.length) {
                            facetData = d.items;
                            renderFacets();
                        }
                    }).catch(function () { });
            }
        }
        // G-05: links of a region docked into the grid toolbar or a nav strip, declared by the screen: dockLinks { from: the id of the region
        // with the links, to: "toolbar" (default) or "nav", nav: the id of the nav strip (default "nav"), icons: one Bootstrap icon name per link
        // (plus, excel, upload, link) in link order }. A link without an icon keeps its text. SCRUM-846 docked #actions/#export/#exports into
        // #nav on every list and guessed the icons from the text; the baseline leaves the links where the page puts them.
        var dockCfg = cfg.dockLinks && cfg.dockLinks.from ? cfg.dockLinks : null;
        if (!singleRow && dockCfg) {
            var navBar = dockCfg.to === 'nav' ? document.getElementById(dockCfg.nav || 'nav') : null;
            var toolsBox = shell.querySelector('.pems-grid__tools');
            var targetBox = navBar || toolsBox;
            var icons = Array.isArray(dockCfg.icons) ? dockCfg.icons : [];
            var iconCursor = 0;
            String(dockCfg.from).split(',').map(function (s) { return s.trim(); }).filter(Boolean).forEach(function (srcId) {
                var actionsBar = document.getElementById(srcId);
                if (!actionsBar || actionsBar.hasAttribute('data-pems-docked') || !targetBox) return;
                var links = Array.prototype.slice.call(actionsBar.querySelectorAll('a'));
                if (links.length === 0) return;
                actionsBar.setAttribute('data-pems-docked', '1');
                links.forEach(function (a) {
                    var label = linkLabel(a);
                    var icon = icons[iconCursor++];
                    a.classList.add('btn', 'btn-sm', 'btn-outline-secondary');
                    if (icon) {
                        a.classList.add('pems-grid__tool-icon');
                        a.setAttribute('title', label);
                        a.setAttribute('aria-label', label);
                        a.textContent = '';
                        if (String(icon).indexOf('bi-') === 0) {
                            a.appendChild(tpl('dg-row-icon', { icon: { attrs: { class: 'bi ' + icon, 'aria-hidden': 'true' } } }));
                        } else {
                            a.classList.add('pems-grid__footer-icon');
                            a.setAttribute('data-icon', String(icon));
                        }
                    }
                });
                if (navBar) { actionsBar.classList.add('pems-nav-actions'); navBar.appendChild(actionsBar); }
                else { links.forEach(function (a) { toolsBox.appendChild(a); }); actionsBar.hidden = true; }
            });
        }
        // SCRUM-1249: dock a nearby segmented view switcher (e.g. Flat / Thread) minimally into the grid toolbar
        if (!singleRow && look.iconTools) {
            var toolbarEl = shell.querySelector('.pems-grid__toolbar');
            var toolsBoxSeg = shell.querySelector('.pems-grid__tools');
            var segScope = root.closest('.pems-mailbox__main, main') || document;
            var segNav = segScope.querySelector('.pems-sidenav[data-pems-variant="segmented"]:not([data-pems-docked])');
            if (toolbarEl && toolsBoxSeg && segNav && (segNav.compareDocumentPosition(root) & Node.DOCUMENT_POSITION_FOLLOWING)) {
                segNav.setAttribute('data-pems-docked', '1');
                segNav.classList.add('pems-grid__view-switch');
                Array.prototype.forEach.call(segNav.querySelectorAll('a.pems-sidenav__item'), function (a) {
                    var txt = (a.textContent || '').trim();
                    if (txt && !a.getAttribute('title')) a.setAttribute('title', txt);
                    if (txt && !a.getAttribute('aria-label')) a.setAttribute('aria-label', txt);
                });
                toolbarEl.insertBefore(segNav, toolsBoxSeg);
            }
        }
        // SCRUM-1249: dock a preceding toolbar-strip navigation bar into the top-start of the grid toolbar (right in RTL, left in LTR)
        if (!singleRow) {
            var navToolbar = shell.querySelector('.pems-grid__toolbar');
            var navScope = root.closest('.pems-mailbox__main, main') || document;
            var navStrip = navScope.querySelector(':is(.pems-content-blocks, .pems-sidenav)[data-pems-variant="toolbar-strip"]:not([data-pems-docked])');
            if (navToolbar && navStrip && (navStrip.compareDocumentPosition(root) & Node.DOCUMENT_POSITION_FOLLOWING)) {
                navStrip.setAttribute('data-pems-docked', '1');
                navStrip.classList.add('pems-grid__nav-strip');
                navToolbar.insertBefore(navStrip, navToolbar.firstChild);
            }
            if (look.iconTools && navToolbar) {
                var toolsEnd = navToolbar.querySelector('.pems-grid__tools');
                if (toolsEnd) {
                    Array.prototype.slice.call(navScope.querySelectorAll('form[action^="/a/"]:not([data-pems-docked])')).forEach(function (f) {
                        if (!(f.compareDocumentPosition(root) & Node.DOCUMENT_POSITION_FOLLOWING)) return;
                        var btn = f.querySelector('button[type="submit"]');
                        if (!btn) return;
                        f.setAttribute('data-pems-docked', '1');
                        f.classList.add('d-inline-flex', 'm-0');
                        btn.classList.add('btn-sm', 'pems-grid__create-btn');
                        toolsEnd.appendChild(f);
                    });
                }
            }
        }
        var offsets = {};
        function pinCell(el, col, extra) {
            if (col && col.pinned) {
                el.classList.add('is-pinned', col.pinned === 'start' ? 'is-pinned-start' : 'is-pinned-end');
                el.style.setProperty(col.pinned === 'start' ? 'inset-inline-start' : 'inset-inline-end', (offsets[col.key] || 0) + 'px');
            }
            if (extra) el.classList.add(extra);
        }
        function alignOf(c) { return c.align || (c.type === 'number' ? 'end' : 'start'); }

        // ---- header and filters
        var dragColKey = null;
        function reorderCol(fromKey, toKey, placeAfter) {
            if (!fromKey || !toKey || fromKey === toKey) return;
            var fromIdx = -1, toIdx = -1;
            cols.forEach(function (c, i) { if (c.key === fromKey) fromIdx = i; if (c.key === toKey) toIdx = i; });
            if (fromIdx < 0 || toIdx < 0 || fromIdx === toIdx) return;
            var moved = cols.splice(fromIdx, 1)[0];
            if (fromIdx < toIdx) toIdx--;
            var insertAt = placeAfter ? toIdx + 1 : toIdx;
            cols.splice(insertAt, 0, moved);
            offsets = layoutColumns(); buildHeader(); draw(); remember();
        }
        function buildHeader() {
            head.textContent = ''; filterRow.textContent = '';
            if (cfg.selectable) {
                var h = tpl('dg-hcheck');
                h.classList.add('is-pinned', 'is-pinned-start'); h.style.insetInlineStart = '0px';
                head.appendChild(h);
                var box = slot(h, 'check');
                box.setAttribute('aria-label', T.selectAllMatching || T.selected || 'Select all');
                box.addEventListener('change', function () { toggleAllLoaded(box.checked); });
                var fb = tpl('dg-fblank');
                fb.classList.add('is-pinned', 'is-pinned-start'); fb.style.insetInlineStart = '0px';
                filterRow.appendChild(fb);
            }
            visibleCols().forEach(function (c) {
                var cell = tpl('dg-hcell', { label: c.header });
                cell.setAttribute('data-col-key', c.key);
                var sorted = state.sort.filter(function (s) { return s.key === c.key; })[0];
                cell.setAttribute('aria-sort', sorted ? (sorted.desc ? 'descending' : 'ascending') : 'none');
                cell.classList.add('is-align-' + alignOf(c));
                if (sorted) cell.classList.add(sorted.desc ? 'is-desc' : 'is-asc');
                pinCell(cell, c);
                var label = slot(cell, 'label');
                if (!c.sortable) label.disabled = true;
                else label.addEventListener('click', function (e) { toggleSort(c.key, e.shiftKey); });
                var resizer = slot(cell, 'resize');
                resizer.addEventListener('pointerdown', function (e) { startResize(e, c); });
                if (!singleRow && !c.pinned && c.type !== 'actions') {
                    cell.setAttribute('draggable', 'true');
                    cell.classList.add('is-draggable');
                    cell.addEventListener('dragstart', function (e) {
                        if (e.target === resizer) { e.preventDefault(); return; }
                        dragColKey = c.key;
                        cell.classList.add('is-dragging');
                        if (e.dataTransfer) { e.dataTransfer.effectAllowed = 'move'; e.dataTransfer.setData('text/plain', c.key); }
                    });
                    cell.addEventListener('dragover', function (e) {
                        if (!dragColKey || dragColKey === c.key) return;
                        e.preventDefault();
                        if (e.dataTransfer) e.dataTransfer.dropEffect = 'move';
                        var r = cell.getBoundingClientRect();
                        var rtl = getComputedStyle(root).direction === 'rtl';
                        var after = rtl ? (e.clientX < r.left + r.width / 2) : (e.clientX > r.left + r.width / 2);
                        cell.classList.toggle('is-drop-after', after);
                        cell.classList.toggle('is-drop-before', !after);
                    });
                    cell.addEventListener('dragleave', function () {
                        cell.classList.remove('is-drop-before', 'is-drop-after');
                    });
                    cell.addEventListener('drop', function (e) {
                        e.preventDefault();
                        var after = cell.classList.contains('is-drop-after');
                        cell.classList.remove('is-drop-before', 'is-drop-after');
                        var from = dragColKey || (e.dataTransfer ? e.dataTransfer.getData('text/plain') : null);
                        dragColKey = null;
                        reorderCol(from, c.key, after);
                    });
                    cell.addEventListener('dragend', function () {
                        dragColKey = null;
                        head.querySelectorAll('.is-dragging, .is-drop-before, .is-drop-after').forEach(function (el) {
                            el.classList.remove('is-dragging', 'is-drop-before', 'is-drop-after');
                        });
                    });
                }
                head.appendChild(cell);

                var f = tpl('dg-fcell', { input: { attrs: { 'aria-label': T.filter + ': ' + c.header, 'data-key': c.key } } });
                var input = slot(f, 'input');
                input.value = state.filters[c.key] || '';
                if (!c.filterable) input.disabled = true;
                var timer;
                input.addEventListener('input', function () { clearTimeout(timer); timer = setTimeout(function () { if (input.value) state.filters[c.key] = input.value; else delete state.filters[c.key]; reload(); }, FILTER_DELAY); });
                pinCell(f, c);
                filterRow.appendChild(f);
            });
        }
        function syncHeaderState() {
            head.querySelectorAll('[data-col-key]').forEach(function (cell) {
                var key = cell.getAttribute('data-col-key');
                var sorted = state.sort.filter(function (s) { return s.key === key; })[0];
                cell.setAttribute('aria-sort', sorted ? (sorted.desc ? 'descending' : 'ascending') : 'none');
                cell.classList.toggle('is-asc', !!(sorted && !sorted.desc));
                cell.classList.toggle('is-desc', !!(sorted && sorted.desc));
            });
            filterRow.querySelectorAll('input[data-key]').forEach(function (input) {
                if (document.activeElement === input) return;
                var key = input.getAttribute('data-key');
                var want = state.filters[key] || '';
                if (input.value !== want) input.value = want;
            });
        }
        function toggleSort(key, add) {
            var cur = state.sort.filter(function (s) { return s.key === key; })[0];
            var next = !cur ? { key: key, desc: false } : !cur.desc ? { key: key, desc: true } : null;
            var rest = add ? state.sort.filter(function (s) { return s.key !== key; }) : [];
            state.sort = next ? rest.concat([next]) : rest;
            reload(true);
        }
        function startResize(e, c) {
            e.preventDefault();
            var startX = e.clientX, startW = c.width, dir = getComputedStyle(root).direction === 'rtl' ? -1 : 1;
            function move(ev) { c.width = Math.max(60, startW + (ev.clientX - startX) * dir); offsets = layoutColumns(); draw(); }
            function up() { document.removeEventListener('pointermove', move); document.removeEventListener('pointerup', up); remember(); }
            document.addEventListener('pointermove', move); document.addEventListener('pointerup', up);
        }

        // ---- the query and the pages
        function query(page) {
            var p = new URLSearchParams();
            if (page) { p.set('page', String(page)); p.set('pageSize', String(cfg.pageSize)); }
            if (state.sort.length) p.set('sort', state.sort.map(function (s) { return (s.desc ? '-' : '') + s.key; }).join(','));
            if (state.search) p.set('q', state.search);
            Object.keys(state.filters).forEach(function (k) {
                var col = cols.filter(function (c) { return c.key === k; })[0], text = String(state.filters[k]).trim();
                if (!text) return;
                var m = /^(>=|<=|!=|>|<|=)\s*(.*)$/.exec(text);
                if (m && col && col.type !== 'text' && col.type !== 'badge') p.set('f.' + k, CELL_OPS[m[1]] + ':' + m[2]);
                else p.set('f.' + k, text);
            });
            return p;
        }
        function fetchPage(n) {
            if (pages[n] || inflight[n]) return;
            inflight[n] = true;
            scroller.setAttribute('aria-busy', 'true');
            var mine = generation;
            var opts = { headers: { 'Accept': 'application/json' }, credentials: 'same-origin' };
            if (abortCtrl) opts.signal = abortCtrl.signal;
            fetch(cfg.url + (cfg.url.indexOf('?') < 0 ? '?' : '&') + query(n).toString(), opts)
                .then(function (r) { return r.ok ? r.json() : Promise.reject(r.status); })
                .then(function (data) {
                    if (mine !== generation) return;
                    pages[n] = data.items || [];
                    if (total === null || n === 1) total = data.total;
                    failed = false;
                    draw();
                })
                .catch(function (err) { if (err && err.name === 'AbortError') return; if (mine === generation) { failed = true; statusEl.textContent = T.error; } })
                .then(function () {
                    if (mine === generation) {
                        delete inflight[n];
                        if (!Object.keys(inflight).length) scroller.setAttribute('aria-busy', 'false');
                    }
                });
        }
        function reload(keepSelection) {
            generation++; pages = {}; inflight = {}; total = null; failed = false; opened = {};
            if (abortCtrl) { try { abortCtrl.abort(); } catch (e) { } }
            abortCtrl = typeof AbortController !== 'undefined' ? new AbortController() : null;
            logicalPage = 1;
            if (!keepSelection) clearSelection();
            scroller.scrollTop = 0;
            offsets = layoutColumns();
            if (!head.childNodes.length) buildHeader();
            else syncHeaderState();
            remember();
            draw();
            fetchPage(1);
        }

        // ---- the window of rows
        function rowAt(i) { var n = Math.floor(i / cfg.pageSize) + 1, page = pages[n]; if (!page) { fetchPage(n); return null; } return page[i % cfg.pageSize] || null; }
        // ---- SCRUM-947: the row detail tables
        function detailItems(item) { var v = item && detail ? item[detail.key] : null; return Array.isArray(v) ? v : []; }
        function extraBefore(i) { var y = 0; Object.keys(opened).forEach(function (k) { if (+k < i) y += opened[k].h || 0; }); return y; }
        function valueIn(entry, key) {
            if (entry === null || typeof entry !== 'object') return key === detail.columns[0].key ? entry : '';
            if (Object.prototype.hasOwnProperty.call(entry, key)) return entry[key];
            var lower = String(key).toLowerCase();
            for (var k in entry) if (Object.prototype.hasOwnProperty.call(entry, k) && k.toLowerCase() === lower) return entry[k];
            return '';
        }
        function detailCell(c, item, at) {
            var cell = tpl('dg-cell', { text: '' }), list = detailItems(item);
            if (list.length) {
                var id = String(item[cfg.idField]), open = !!(opened[at] && opened[at].id === id), label = fmt(detail.toggle, list.length);
                var btn = slot(tpl('dg-detail-toggle', { button: { text: label, attrs: { 'aria-expanded': open ? 'true' : 'false', 'aria-label': (c.header ? c.header + ': ' : '') + label, title: c.header || '' } } }), 'button');
                btn.addEventListener('click', function (e) {
                    e.stopPropagation();
                    if (opened[at] && opened[at].id === id) delete opened[at]; else opened[at] = { id: id, h: 0 };
                    draw();
                });
                cell.appendChild(btn);
            }
            cell.classList.add('is-align-' + alignOf(c));
            pinCell(cell, c);
            return cell;
        }
        function detailTable(item, at) {
            var box = tpl('dg-detail');
            box.setAttribute('data-detail-at', String(at));
            box.style.inlineSize = scroller.clientWidth + 'px';   // the table stays in view when the list scrolls sideways
            var headRow = slot(box, 'head'), body = slot(box, 'body');
            detail.columns.forEach(function (dc) { headRow.appendChild(tpl('dg-detail-hcell', { text: dc.header || dc.key })); });
            detailItems(item).forEach(function (entry) {
                var tr = tpl('dg-detail-row');
                detail.columns.forEach(function (dc) { var v = valueIn(entry, dc.key); tr.appendChild(tpl('dg-detail-cell', { text: v === null || v === undefined ? '' : String(v) })); });
                body.appendChild(tr);
            });
            return box;
        }
        function measureDetails() {
            var changed = false;
            Array.prototype.forEach.call(rowsBox.querySelectorAll('[data-detail-at]'), function (d) {
                var k = d.getAttribute('data-detail-at'), h = d.offsetHeight;
                if (opened[k] && opened[k].h !== h) { opened[k].h = h; changed = true; }
            });
            if (changed) requestAnimationFrame(draw);   // the window is laid out again once with the real heights
        }
        function draw() {
            var rh = rowHeight(), count = total === null ? 0 : total;
            if (root.getAttribute('data-pems-variant') === 'cards') {
                spacer.style.blockSize = 'auto';
                rowsBox.style.transform = '';
                rowsBox.textContent = '';
                var allCols = visibleCols();
                var dataCols = allCols.filter(function (c) { return c.type !== 'actions'; });
                var actCol = allCols.filter(function (c) { return c.type === 'actions'; })[0] || null;
                var groupCol = dataCols[0] || null;
                var titleCol = dataCols[1] || dataCols[0] || null;
                var descCol = dataCols[2] || null;
                var metaCols = dataCols.slice(3);
                var groups = [], byName = {};
                for (var ci = 0; ci < count; ci++) {
                    var cItem = rowAt(ci);
                    if (!cItem) continue;
                    var gName = groupCol && cItem[groupCol.key] != null ? String(cItem[groupCol.key]) : '';
                    if (!byName[gName]) { byName[gName] = { name: gName, items: [] }; groups.push(byName[gName]); }
                    byName[gName].items.push(cItem);
                }
                groups.forEach(function (g) {
                    var grp = tpl('dg-card-group', { title: g.name });
                    var gridEl = slot(grp, 'grid');
                    if (!g.name) { var ht = slot(grp, 'title'); if (ht) ht.hidden = true; }
                    g.items.forEach(function (item) {
                        var titleVal = titleCol && item[titleCol.key] != null ? String(item[titleCol.key]) : '';
                        var descVal = descCol && item[descCol.key] != null ? String(item[descCol.key]) : '';
                        var icCls = (item.icon && typeof item.icon === 'string') ? item.icon : 'bi-cloud-arrow-up';
                        if (icCls.indexOf('bi ') !== 0) icCls = 'bi ' + icCls;
                        var card = tpl('dg-card', {
                            title: titleVal,
                            desc: descVal,
                            icon: { attrs: { class: icCls } }
                        });
                        if (!descVal) { var dEl = slot(card, 'desc'); if (dEl) dEl.hidden = true; }
                        var metaEl = slot(card, 'meta');
                        metaCols.forEach(function (mc) {
                            var mv = item[mc.key];
                            if (mv == null || mv === '') return;
                            var mRow = tpl('dg-card-meta-item', { label: mc.header ? (mc.header + ': ') : '', val: String(mv) });
                            if (/^\.[a-z0-9]{2,5}/i.test(String(mv))) {
                                var vEl = slot(mRow, 'val');
                                if (vEl) { vEl.setAttribute('dir', 'ltr'); vEl.classList.add('pems-grid__card-code'); }
                            }
                            metaEl.appendChild(mRow);
                        });
                        if (actCol) {
                            var footEl = slot(card, 'foot');
                            (actCol.actions || []).filter(function (a) { return holds(a.showWhen, item); }).forEach(function (a) {
                                var url = actionUrl(a, item);
                                var linkWrap = tpl('dg-row-link'), linkNode = slot(linkWrap, 'link');
                                linkNode.className = 'btn btn-sm btn-outline-primary pems-grid__card-btn';
                                linkNode.appendChild(tpl('dg-row-icon', { icon: { attrs: { class: 'bi ' + (a.icon || 'bi-box-arrow-in-right') + ' me-1', 'aria-hidden': 'true' } } }));
                                linkNode.appendChild(document.createTextNode(a.label || T.open || 'Open'));
                                linkNode.setAttribute('href', url);
                                footEl.appendChild(linkWrap);
                            });
                        }
                        gridEl.appendChild(card);
                    });
                    rowsBox.appendChild(grp);
                });
                statusEl.textContent = failed ? T.error : total === null ? T.loading : total === 0 ? T.empty : fmt(T.rows, total);
                return;
            }
            spacer.style.blockSize = (count * rh + extraBefore(Infinity)) + 'px';
            var top = Math.floor(scroller.scrollTop / rh);
            while (top > 0 && top * rh + extraBefore(top) > scroller.scrollTop) top--;   // SCRUM-947: opened detail tables push the rows down
            var first = Math.max(0, top - OVERSCAN);
            var last = Math.min(count - 1, Math.ceil((scroller.scrollTop + scroller.clientHeight) / rh) + OVERSCAN);
            if (!singleRow && count > 0 && count <= 8) { first = 0; last = count - 1; }
            rowsBox.textContent = '';
            rowsBox.style.transform = 'translateY(' + (first * rh + extraBefore(first)) + 'px)';
            var vc = visibleCols();
            for (var i = first; i <= last; i++) {
                var item = rowAt(i), id = item ? String(item[cfg.idField]) : null;
                var row = tpl('dg-row');
                row.style.blockSize = rh + 'px';
                row.setAttribute('aria-rowindex', String(i + 2));
                if (!item) row.classList.add('is-loading');
                if (id !== null && selection[id]) { row.classList.add('is-selected'); row.setAttribute('aria-selected', 'true'); }
                if (item && cfg.emphasisField && item[cfg.emphasisField]) row.classList.add('is-emphasis');   // SCRUM-845: e.g. an unread letter
                if (item && cfg.rowToneField && item[cfg.rowToneField]) {
                    var rawTone = item[cfg.rowToneField];
                    var rt = rawTone === true ? 'warning' : String(rawTone).toLowerCase();
                    if (/^(danger|warning|muted|strikethrough)$/.test(rt)) row.classList.add('pems-grid__row--' + rt);
                }
                if (paneActiveId !== null && id === paneActiveId) row.classList.add('is-pane-active');
                if (i === cursor) row.classList.add('is-cursor');   // SCRUM-845: the row the keyboard shortcuts act on
                if (cfg.selectable) {
                    var box = tpl('dg-check');
                    box.classList.add('is-pinned', 'is-pinned-start'); box.style.insetInlineStart = '0px';
                    var cb = slot(box, 'check');
                    cb.setAttribute('aria-label', T.selected ? fmt(T.selected, i + 1) : ('Row ' + (i + 1)));
                    if (item) { cb.checked = !!selection[id] || allMatching; cb.addEventListener('change', (function (rid) { return function (e) { setSelected(rid, e.target.checked); }; })(id)); } else cb.disabled = true;
                    row.appendChild(box);
                }
                vc.forEach(function (c) { row.appendChild(cellFor(c, item, i)); });
                var target = rowTarget(item);
                if (target || paneOn(item)) { row.classList.add('is-clickable'); row.addEventListener('click', (function (it, at) { return function (e) { if (e.target.closest('a, button, input, select, label, summary, details, .pems-grid__actions')) return; openRow(it, at); }; })(item, i)); }
                rowsBox.appendChild(row);
                if (detail && item && opened[i] && opened[i].id === id) rowsBox.appendChild(detailTable(item, i));
            }
            measureDetails();
            var shown = failed ? T.error : total === null ? T.loading : total === 0 ? T.empty : fmt(T.rows, total);
            statusEl.textContent = shown;
            scroller.setAttribute('aria-rowcount', String(count + 1));
            scroller.setAttribute('aria-colcount', String(vc.length + (cfg.selectable ? 1 : 0)));
            // Auto-height for small sub-tables (<= 8 rows), while fit="viewport" grids keep full-screen height
            var isSmall = !singleRow && !fitViewport && total !== null && total <= 8;
            if (isSmall !== lastSmallState) {
                lastSmallState = isSmall;
                root.classList.toggle('pems-grid--auto-height', isSmall);
                if (isSmall) { scroller.style.maxBlockSize = 'none'; scroller.style.blockSize = 'auto'; }
                else if (!singleRow) { fitViewportHeight(); }
            }
            // Minimalist pagination footer
            if (pagerEl) {
                var totalPages = total ? Math.max(1, Math.ceil(total / cfg.pageSize)) : 1;
                logicalPage = Math.max(1, Math.min(logicalPage, totalPages));
                var curPage = logicalPage;
                pagerEl.hidden = singleRow || !total;
                if (!pagerEl.hidden) {
                    var isFaPg = (document.documentElement.lang || '').toLowerCase().indexOf('fa') === 0;
                    var multiPage = totalPages > 1;
                    pgInfo.hidden = !multiPage;
                    prevBtn.hidden = !multiPage;
                    nextBtn.hidden = !multiPage;
                    if (firstBtn) firstBtn.hidden = !multiPage;
                    if (lastBtn) lastBtn.hidden = !multiPage;
                    if (multiPage) {
                        var num = function (n) { return n.toLocaleString(isFaPg ? 'fa-IR' : 'en'); };
                        pgInfo.textContent = T.page ? T.page.split('{0}').join(num(curPage)).split('{1}').join(num(totalPages)) : num(curPage) + ' / ' + num(totalPages);
                        prevBtn.disabled = curPage <= 1;
                        nextBtn.disabled = curPage >= totalPages;
                        if (firstBtn) firstBtn.disabled = curPage <= 1;
                        if (lastBtn) lastBtn.disabled = curPage >= totalPages;
                        if (!failed && T.showing) {
                            var fromRow = (curPage - 1) * cfg.pageSize + 1, toRow = Math.min(total, curPage * cfg.pageSize);
                            statusEl.textContent = T.showing.split('{0}').join(num(fromRow)).split('{1}').join(num(toRow)).split('{2}').join(num(total));
                        }
                    }
                    pagerEl.dataset.curPage = String(curPage);
                    pagerEl.dataset.totalPages = String(totalPages);
                }
            }
            // Active filter count badge + removable filter chips
            if (chipsEl && filtersBtn) {
                var activeKeys = Object.keys(state.filters).filter(function (k) { return String(state.filters[k] || '').trim() !== ''; });
                if (activeKeys.length > 0) filtersBtn.setAttribute('data-count', String(activeKeys.length));
                else filtersBtn.removeAttribute('data-count');
                chipsEl.hidden = activeKeys.length === 0;
                chipsEl.textContent = '';
                activeKeys.forEach(function (k) {
                    var col = cols.filter(function (c) { return c.key === k; })[0];
                    var chip = tpl('dg-chip', { text: (col ? col.header : k) + ': ' + state.filters[k], remove: { attrs: { 'aria-label': T.delete } } });
                    slot(chip, 'remove').addEventListener('click', function () {
                        delete state.filters[k];
                        var typed = root.querySelector('input[data-key="' + k + '"]');   // the column filter input shows the same filter
                        if (typed) typed.value = '';
                        reload();
                    });
                    chipsEl.appendChild(chip);
                });
            }
            if (root.pemsRefreshFacets) root.pemsRefreshFacets();
            // Live tab counter badge (sum of counted grids in the tab), only on a tab that asks for it (tab.showCount true, SCRUM-938 F-03), + conditional hideWhenEmpty
            var tabPanel = root.closest('.pems-tabs__panel[id]');
            if (tabPanel && total !== null) {
                root.setAttribute('data-pems-grid-total', String(total));
                var allGrids = Array.prototype.slice.call(tabPanel.querySelectorAll('[data-pems-grid]'));
                var countedGrids = allGrids.filter(function (g) { return !g.closest('[data-skip-tab-count="1"]'); });
                var allLoaded = allGrids.every(function (g) { return g.hasAttribute('data-pems-grid-total'); });
                var allSum = allGrids.reduce(function (s, g) { return s + (parseInt(g.getAttribute('data-pems-grid-total'), 10) || 0); }, 0);
                var countSum = countedGrids.reduce(function (s, g) { return s + (parseInt(g.getAttribute('data-pems-grid-total'), 10) || 0); }, 0);
                var tabBtn = document.querySelector('.pems-tabs__tab[aria-controls="' + tabPanel.id + '"]');
                if (tabBtn) {
                    if (tabBtn.getAttribute('data-show-count') === '1' && countedGrids.length > 0) {
                        tabBtn.setAttribute('data-count', String(countSum));
                    }
                    if (allLoaded && tabBtn.getAttribute('data-hide-empty') === '1') {
                        var shouldHide = allSum === 0;
                        tabBtn.hidden = shouldHide;
                        if (shouldHide && tabBtn.getAttribute('aria-selected') === 'true') {
                            var group = tabBtn.closest('[data-pems-tabs]');
                            var nextVisible = group && group.querySelector('.pems-tabs__tab:not([hidden])');
                            if (nextVisible) nextVisible.click();
                        }
                    }
                }
            }
            updateBulk();
            var all = head.querySelector('[data-slot="check"]');
            if (all) { var n = Object.keys(selection).length; all.checked = allMatching || (n > 0 && n >= Math.min(total || 0, Object.keys(pages).length * cfg.pageSize)); all.indeterminate = !allMatching && n > 0 && !all.checked; }
        }
        // ---- row actions: an "actions" column of links (get) and posts (post: the id goes to the action, the answer is JSON, the grid reloads)
        function holds(expr, item) {
            if (!expr || !window.PemsExpr) return true;
            try { return window.PemsExpr.compile(expr, ['row']).condition({ row: item }); } catch (e) { return true; }
        }
        // SCRUM-845: the values an action posts besides the id (SCRUM-1385: a value named id takes its place, for a row that is no record itself); {id} and {raw.field} are plain values of the row (a text, a number or a bool)
        function postedValues(a, id, item) {
            if (!a.values || !item) return 'id=' + encodeURIComponent(id);
            return Object.keys(a.values).reduce(function (body, name) {
                var v = String(a.values[name]).split('{id}').join(id).replace(/\{raw\.([A-Za-z_][A-Za-z0-9_]*)\}/g, function (m, p) {
                    var x = item[p];
                    return x === null || x === undefined || typeof x === 'object' ? '' : String(x);
                });
                return body + (body ? '&' : '') + encodeURIComponent(name) + '=' + encodeURIComponent(v);
            }, 'id' in a.values ? '' : 'id=' + encodeURIComponent(id));
        }
        function runRowAction(a, url, id, item) {
            var go = function () {
                fetch(url, { method: 'POST', credentials: 'same-origin', headers: { 'Accept': 'application/json', 'Content-Type': 'application/x-www-form-urlencoded', 'RequestVerificationToken': token() }, body: postedValues(a, id, item) })
                    .then(function (r) { return r.json().catch(function () { return {}; }).then(function (j) { return { ok: r.ok, body: j }; }); })
                    .then(function (r) {
                        if (!r.ok) { statusEl.textContent = (r.body && r.body.error) || T.error; return; }
                        if (r.body && r.body.redirect) { window.location.assign(r.body.redirect); return; }
                        reload();
                        if (r.body && r.body.message) statusEl.textContent = r.body.message;
                    })
                    .catch(function () { statusEl.textContent = T.error; });
            };
            if (asks(a) && window.PemsDialog && typeof window.PemsDialog.confirm === 'function') window.PemsDialog.confirm(a.confirm).then(function (ok) { if (ok) go(); });
            else go();
        }
        function actionUrl(a, item) {
            var id = String(item[cfg.idField]);
            return a.url.split('{id}').join(encodeURIComponent(id)).replace(/\{raw\.([A-Za-z_][A-Za-z0-9_]*)\}/g, function (m, p, at) {
                var v = item[p];
                // {raw.field} as the whole address: only a path of this site the row carries; inside the address (a query value) any plain value of the row, encoded (a bool, a number or a text; empty when the row has none)
                if (at === 0) return typeof v === 'string' && v.charAt(0) === '/' && v.charAt(1) !== '/' ? v : '';
                return v === null || v === undefined || typeof v === 'object' ? '' : encodeURIComponent(String(v));
            });
        }
        // the icon of an action: its own icon, else the one of its key (the words every list uses); no icon: the text button
        var KEY_ICONS = { edit: 'bi-pencil', change: 'bi-pencil-square', follow: 'bi-bookmark', view: 'bi-eye', details: 'bi-eye', open: 'bi-box-arrow-up-right', show: 'bi-eye', delete: 'bi-trash', remove: 'bi-trash', discard: 'bi-trash', dismiss: 'bi-x-lg', read: 'bi-check2', download: 'bi-download', preview: 'bi-eye', history: 'bi-clock-history', pdf: 'bi-file-earmark-pdf', approve: 'bi-check-lg', check: 'bi-check2-square', reject: 'bi-x-lg', activate: 'bi-toggle-on', deactivate: 'bi-toggle-off', toggle: 'bi-toggle-on', archive: 'bi-archive', reply: 'bi-reply', send: 'bi-send', submit: 'bi-send-check', refer: 'bi-share', 'refer-compose': 'bi-forward', sign: 'bi-pen', response: 'bi-calendar-event', return: 'bi-arrow-return-left', revise: 'bi-arrow-repeat', issue: 'bi-patch-check', close: 'bi-check2-circle', 'add-recipient': 'bi-person-plus', tag: 'bi-tag', remind: 'bi-bell', 'idc-approve': 'bi-check-circle', 'idc-comment': 'bi-chat-dots', 'idc-reject': 'bi-x-circle', 'client-reply': 'bi-envelope-check', 'client-response': 'bi-envelope-check', 'new-revision': 'bi-file-earmark-plus', revision: 'bi-file-earmark-plus', freeze: 'bi-snow', unfreeze: 'bi-sun', hold: 'bi-pause-circle', release: 'bi-play-circle', 'release-hold': 'bi-play-circle', analyze: 'bi-stars', ai: 'bi-stars', reanalyze: 'bi-arrow-clockwise', 'ai-data': 'bi-cpu', intelligence: 'bi-lightbulb', comment: 'bi-chat', 'add-comment': 'bi-chat-left-text', add: 'bi-plus-lg', create: 'bi-plus-lg', assign: 'bi-person-plus', print: 'bi-printer', upload: 'bi-upload', link: 'bi-link-45deg', copy: 'bi-files' };
        function iconOf(a) { return a.icon || KEY_ICONS[a.key] || null; }
        // a row opens its details like the old lists: the view/details/open action of the row (a link), when the grid has one
        var ROW_KEYS = ['view', 'details', 'open', 'show'];
        function rowTarget(item) {
            if (!item) return null;
            var found = null;
            cfg.columns.forEach(function (c) { (c.actions || []).forEach(function (a) { if (!found && a.method !== 'post' && ROW_KEYS.indexOf(a.key) >= 0 && holds(a.showWhen, item)) found = a; }); });
            return found ? actionUrl(found, item) : null;
        }
        function actionsCell(c, item) {
            var cell = tpl('dg-cell-actions'), box = slot(cell, 'actions');
            function appendAction(a, container, mode) {
                if (!holds(a.showWhen, item)) return;
                var id = String(item[cfg.idField]), url = actionUrl(a, item);
                var post = a.method === 'post', el = tpl(post ? 'dg-row-button' : 'dg-row-link'), node = slot(el, post ? 'button' : 'link');
                var ic = iconOf(a);
                if (mode === 'menu') {
                    if (ic) node.appendChild(tpl('dg-row-icon', { icon: { attrs: { class: 'bi ' + ic + ' me-2', 'aria-hidden': 'true' } } }));
                    node.appendChild(document.createTextNode(a.label));
                    node.classList.add('pems-grid__menu-action');
                    if (a.tone === 'danger') node.classList.add('text-danger');
                } else if (mode === 'primary') {
                    if (ic) node.appendChild(tpl('dg-row-icon', { icon: { attrs: { class: 'bi ' + ic + ' me-1', 'aria-hidden': 'true' } } }));
                    node.appendChild(document.createTextNode(a.label));
                    node.classList.add(a.tone === 'danger' ? 'btn-danger' : 'btn-primary');
                } else if (ic) {
                    node.appendChild(tpl('dg-row-icon', { icon: { attrs: { class: 'bi ' + ic, 'aria-hidden': 'true' } } }));
                    node.setAttribute('title', a.label);
                    node.setAttribute('aria-label', a.label);
                    node.classList.add('pems-grid__icon-btn', 'text-' + (a.tone && a.tone !== 'secondary' ? a.tone : 'body-secondary'));
                } else {
                    node.textContent = a.label;
                    node.classList.add('btn-outline-' + (a.tone || 'secondary'));
                }
                if (post) node.addEventListener('click', function () { runRowAction(a, url, id, item); });
                else if (a.key === 'preview' && url && url.indexOf('/Files/Preview/') === 0) {
                    node.setAttribute('href', url);
                    node.addEventListener('click', function (ev) {
                        ev.preventDefault();
                        openFormModal(url, (item && (item.file || item.fileName)) ? String(item.file || item.fileName) : a.label, node);
                    });
                } else node.setAttribute('href', url);
                container.appendChild(el);
            }
            if (item) {
                var actions = (c.actions || []).filter(function (a) { return holds(a.showWhen, item); });
                if (singleRow) {
                    if (root.getAttribute('data-pems-variant') === 'floating-dock') {
                        actions.forEach(function (a, idx) {
                            if (idx === 0) {
                                appendAction(a, box, 'primary');
                                if (box.lastElementChild) box.lastElementChild.classList.add('pems-grid__dock-primary');
                            } else {
                                appendAction(a, box, 'icon');
                            }
                        });
                    } else {
                        if (actions.length > 0) appendAction(actions[0], box, 'primary');
                        if (actions.length > 1) {
                            var more = tpl('dg-row-more', { toggle: { attrs: { title: T.more, 'aria-label': T.more } } });
                            var tog = slot(more, 'toggle');
                            tog.classList.remove('pems-grid__icon-btn');
                            tog.classList.add('btn', 'btn-sm', 'btn-outline-secondary', 'pems-grid__more-btn');
                            tog.appendChild(document.createTextNode(' ' + (T.more || 'Actions')));
                            var isFaMenu = (document.documentElement.lang || '').toLowerCase().indexOf('fa') === 0;
                            function groupOf(a) {
                                if (a.group) return a.group;
                                var k = String(a.key || '').toLowerCase();
                                if (/^edit$/.test(k)) return isFaMenu ? 'ویرایش' : 'Edit';
                                if (/revision|freeze|hold|delete/.test(k)) return isFaMenu ? 'کنترل سند' : 'Document control';
                                if (/analyz|ai/.test(k)) return isFaMenu ? 'هوش مصنوعی' : 'AI';
                                if (/upload|comment|file/.test(k)) return isFaMenu ? 'فایل‌ها و نظرات' : 'Files & comments';
                                if (/contract|link/.test(k)) return isFaMenu ? 'پیوندها' : 'Links';
                                return null;
                            }
                            var menu = slot(more, 'menu');
                            var lastGroup = null;
                            actions.slice(1).forEach(function (a) {
                                var g = groupOf(a);
                                if (g && g !== lastGroup) { menu.appendChild(tpl('dg-menu-group', { text: g })); lastGroup = g; }
                                appendAction(a, menu, 'menu');
                            });
                            more.addEventListener('toggle', function () {
                                if (!more.open) return;
                                var r = more.getBoundingClientRect(), sr = scroller.getBoundingClientRect();
                                more.classList.toggle('is-dropup', sr.bottom - r.bottom < 180 && r.top - sr.top > 140);
                            });
                            box.appendChild(more);
                        }
                    }
                } else {
                    var inlineCount = Math.max(1, c.inlineActions || 1);
                    if (c.revealOnHover) box.classList.add('pems-grid__actions--hover');
                    if (pane && previewOf(item)) {
                        var pv = tpl('dg-row-button'), pvBtn = slot(pv, 'button');
                        pvBtn.appendChild(tpl('dg-row-icon', { icon: { attrs: { class: 'bi bi-eye', 'aria-hidden': 'true' } } }));
                        pvBtn.setAttribute('title', S.texts.readingPane);
                        pvBtn.setAttribute('aria-label', S.texts.readingPane);
                        pvBtn.classList.add('pems-grid__icon-btn', 'text-primary');
                        pvBtn.addEventListener('click', function (ev) {
                            ev.stopPropagation();
                            markRead(item);
                            prefs.pane = 'side'; savePrefs();
                            showPane(item);
                        });
                        box.appendChild(pv);
                    }
                    actions.slice(0, inlineCount).forEach(function (a) { appendAction(a, box, 'icon'); });
                    if (actions.length > inlineCount) {
                        var more2 = tpl('dg-row-more', { toggle: { attrs: { title: T.more, 'aria-label': T.more } } });
                        var menu2 = slot(more2, 'menu');
                        actions.slice(inlineCount).forEach(function (a) { appendAction(a, menu2, 'menu'); });
                        more2.addEventListener('toggle', function () {
                            if (!more2.open) return;
                            var r = more2.getBoundingClientRect(), sr = scroller.getBoundingClientRect();
                            more2.classList.toggle('is-dropup', sr.bottom - r.bottom < 180 && r.top - sr.top > 140);
                        });
                        box.appendChild(more2);
                    }
                }
            }
            cell.classList.add('is-align-start');
            pinCell(cell, c);
            return cell;
        }
        /** SCRUM-1417: the tone the definition gives a badge: its own value, or the value of the row property <c>toneField</c>; nothing said = no colour. */
        function toneOf(c, item, v) { var k = String(c.toneField ? item[c.toneField] : v); return c.tones && Object.prototype.hasOwnProperty.call(c.tones, k) ? c.tones[k] : ''; }
        function cellFor(c, item, at) {
            if (c.type === 'actions') return actionsCell(c, item);
            if (detail && item && c.key === detail.column) return detailCell(c, item, at);
            var v = item ? item[c.key] : null, cell;
            if (c.type === 'icon') {
                // SCRUM-845 / SCRUM-1249: an icon for true (icon) or false (iconOff); when c.action is set, clicking invokes that post row action
                cell = tpl('dg-cell', { text: '' });
                var cls = item ? (v ? c.icon : c.iconOff) : null;
                if (cls) {
                    var linkedAction = c.action ? rowAction(c.action) : null;
                    if (linkedAction && item && holds(linkedAction.showWhen, item)) {
                        var btnWrap = tpl('dg-cell-icon-btn', {
                            btn: { attrs: { 'aria-label': c.header || linkedAction.label || '', title: c.header || linkedAction.label || '', 'aria-pressed': v ? 'true' : 'false' } },
                            icon: { attrs: { class: 'bi ' + cls + (v ? ' pems-grid__icon-on' : ' pems-grid__icon-off'), 'aria-hidden': 'true' } }
                        });
                        btnWrap.addEventListener('click', (function (act, it) {
                            return function (ev) {
                                ev.stopPropagation();
                                var u = actionUrl(act, it);
                                if (u && act.method === 'post') runRowAction(act, u, String(it[cfg.idField]), it);
                            };
                        })(linkedAction, item));
                        cell.appendChild(btnWrap);
                    } else {
                        cell.appendChild(tpl('dg-row-icon', { icon: { attrs: { class: 'bi ' + cls + (v ? ' pems-grid__icon-on' : ' pems-grid__icon-off'), role: 'img', 'aria-label': c.header || '', title: c.header || '' } } }));
                    }
                }
                cell.classList.add('is-align-center');
                pinCell(cell, c);
                return cell;
            }
            if (item && c.type === 'badge' && v != null && v !== '') {
                var rawVal = String(v);
                var displayLabel = (c.labels && Object.prototype.hasOwnProperty.call(c.labels, rawVal)) ? c.labels[rawVal] : rawVal;
                var iconKey = c.toneField ? String(item[c.toneField]) : rawVal;   // a translated text: the icon follows the same raw word as the tone
                var iconCls = (c.icons && Object.prototype.hasOwnProperty.call(c.icons, iconKey)) ? c.icons[iconKey] : '';
                if (iconCls) {
                    cell = tpl('dg-cell-badge-icon', { text: displayLabel, icon: { attrs: { class: 'bi ' + iconCls + ' pems-grid__badge-icon' } } });
                } else {
                    cell = tpl('dg-cell-badge', { text: displayLabel });
                }
                var tone = toneOf(c, item, v);
                if (!/^(success|danger|warning|info|primary|accent|neutral)$/.test(tone || '')) tone = '';
                if (tone) { var b = cell.querySelector('.badge'); if (b) b.classList.add('pems-grid__badge--' + tone); }
            }
            else if (item && c.type === 'due-date' && v != null && v !== '') {
                var isFaDue = (document.documentElement.lang || '').toLowerCase().indexOf('fa') === 0;
                var isoDue = String(v).slice(0, 10);
                var fmtDue = isoDue;
                if (isFaDue && PERSIAN_DATE_FMT && /^\d{4}-\d{2}-\d{2}$/.test(isoDue)) {
                    try { fmtDue = PERSIAN_DATE_FMT.format(new Date(isoDue + 'T12:00:00Z')); } catch (e) { fmtDue = isoDue; }
                }
                var dueMs = Date.parse(isoDue + 'T00:00:00Z');
                var todayUtc = new Date();
                var todayMs = Date.UTC(todayUtc.getUTCFullYear(), todayUtc.getUTCMonth(), todayUtc.getUTCDate());
                var diffDays = isNaN(dueMs) ? 0 : Math.round((dueMs - todayMs) / 86400000);
                var isOverdue = (c.overdueField && !!item[c.overdueField]) || diffDays < 0;
                var isSoon = !isOverdue && diffDays <= 2;
                var dueLabel = fmtDue;
                if (isOverdue && diffDays < 0) {
                    var od = Math.abs(diffDays);
                    dueLabel = isFaDue ? (od.toLocaleString('fa-IR') + ' روز معوق') : (od + (od === 1 ? ' day overdue' : ' days overdue'));
                } else if (diffDays === 0) {
                    dueLabel = isFaDue ? 'امروز' : 'Due today';
                } else if (isSoon) {
                    dueLabel = isFaDue ? (diffDays.toLocaleString('fa-IR') + ' روز مانده') : (diffDays + (diffDays === 1 ? ' day left' : ' days left'));
                }
                var dueIcon = isOverdue ? 'bi bi-exclamation-triangle pems-grid__due-icon' : (isSoon ? 'bi bi-clock pems-grid__due-icon' : 'pems-grid__due-icon');
                cell = tpl('dg-cell-due', { text: dueLabel, icon: { attrs: { class: dueIcon } } });
                if (isOverdue) cell.classList.add('pems-grid__due--overdue');
                else if (isSoon) cell.classList.add('pems-grid__due--soon');
                cell.setAttribute('title', fmtDue);
            }
            else {
                var isFa = (document.documentElement.lang || '').toLowerCase().indexOf('fa') === 0;
                var text = '';
                if (item && v != null) {
                    if (c.type === 'bool') text = v ? '✓' : '';
                    else if (c.type === 'date' || c.type === 'due-date') {
                        var iso = String(v).slice(0, 10);
                        if (isFa && PERSIAN_DATE_FMT && /^\d{4}-\d{2}-\d{2}$/.test(iso)) {
                            try { text = PERSIAN_DATE_FMT.format(new Date(iso + 'T12:00:00Z')); }
                            catch (e) { text = iso; }
                        } else text = iso;
                    }
                    else if (c.type === 'datetime') text = String(v).slice(0, 16).replace('T', ' ');
                    else if (c.type === 'number' && typeof v === 'number') text = (c.hideZero && v === 0) ? '—' : v.toLocaleString(isFa ? 'fa-IR' : 'en');
                    else {
                        var rawStr = String(v);
                        text = (c.labels && Object.prototype.hasOwnProperty.call(c.labels, rawStr)) ? c.labels[rawStr] : rawStr;
                    }
                }
                if (c.showAvatar && item && text) {
                    var trimmed = text.trim();
                    var parts = trimmed.split(/\s+/);
                    var initials = parts.length >= 2 ? (parts[0][0] + parts[parts.length - 1][0]) : trimmed.slice(0, 2);
                    var hash = 0;
                    for (var hi = 0; hi < trimmed.length; hi++) hash = ((hash << 5) - hash + trimmed.charCodeAt(hi)) | 0;
                    var toneIdx = Math.abs(hash) % 7;
                    cell = tpl('dg-cell-avatar', { av: { text: initials.toUpperCase(), attrs: { class: 'pems-grid__avatar pems-grid__avatar--' + toneIdx } }, text: text });
                } else {
                    cell = tpl('dg-cell', { text: text });
                    if (c.type === 'number' && c.icon && item && typeof v === 'number' && v > 0) {
                        cell.textContent = '';
                        cell.appendChild(tpl('dg-row-icon', { icon: { attrs: { class: 'bi ' + c.icon + ' pems-grid__num-icon', 'aria-hidden': 'true' } } }));
                        cell.appendChild(document.createTextNode(' ' + text));
                    }
                }
                // SCRUM-835: a column with href shows its value as a link; {value}, {id} and (R2 of the Typed Baseline) {raw.field}, another value of the row, are replaced, as in a row action
                var cellHref = c.href && item && text ? actionUrl({ url: c.href.split('{value}').join(encodeURIComponent(String(v))) }, item) : '';
                if (cellHref) {
                    cell = tpl('dg-cell-link', { text: { text: text, attrs: { href: cellHref } } });
                    if (paneOn(item)) {
                        var linkEl = slot(cell, 'text');
                        if (linkEl) linkEl.addEventListener('click', (function (it, idx) {
                            return function (ev) {
                                if (ev.ctrlKey || ev.metaKey || ev.shiftKey || ev.button !== 0) return;
                                ev.preventDefault();
                                openRow(it, idx);
                            };
                        })(item, at));
                    }
                }
                if (text && (c.type === 'datetime' || c.type === 'date' || /^\.[a-z0-9]{2,5}$/i.test(text) || (/^[A-Za-z0-9\/][A-Za-z0-9._\/\-() ?=&]+$/.test(text) && /[-_/.]/.test(text)))) {
                    if (!c.pinned) cell.setAttribute('dir', 'ltr');
                    cell.classList.add('is-code-bidi');
                }
                if (text) cell.setAttribute('title', text);
                // SCRUM-889: a smaller second line under the value (the project under a document title)
                if (item && c.subtitleKey && item[c.subtitleKey] != null && item[c.subtitleKey] !== '') {
                    cell.appendChild(tpl('dg-subtitle', { text: String(item[c.subtitleKey]) }));
                }
            }
            if (singleRow && c.header) cell.setAttribute('data-label', c.header);
            cell.classList.add('is-align-' + alignOf(c));
            pinCell(cell, c);
            return cell;
        }
        var raf = 0;
        scroller.addEventListener('scroll', function () { if (!raf) raf = requestAnimationFrame(function () {
            raf = 0;
            var maxScroll = Math.max(0, scroller.scrollHeight - scroller.clientHeight);
            if (total !== null && maxScroll > 0 && scroller.scrollTop >= maxScroll - 1) logicalPage = Math.max(1, Math.ceil(total / cfg.pageSize));
            else logicalPage = Math.min(Math.max(1, Math.ceil((total || 0) / cfg.pageSize)), Math.floor(scroller.scrollTop / (cfg.pageSize * rowHeight())) + 1);
            draw();
        }); });

        // ---- selection and bulk actions
        function setSelected(id, on) { if (on) selection[id] = true; else delete selection[id]; allMatching = false; draw(); }
        function toggleAllLoaded(on) {
            allMatching = false;
            if (!on) { selection = {}; draw(); return; }
            Object.keys(pages).forEach(function (n) { pages[n].forEach(function (r) { selection[String(r[cfg.idField])] = true; }); });
            draw();
        }
        function clearSelection() { selection = {}; allMatching = false; }
        function matchesWhenParam(expr) {
            if (!expr) return true;
            var qs = new URLSearchParams(window.location.search || '');
            return String(expr).split('&').every(function (part) {
                var idxNe = part.indexOf('!=');
                if (idxNe > 0) {
                    var kNe = part.slice(0, idxNe).trim(), vNe = part.slice(idxNe + 2).trim().toLowerCase();
                    return (qs.get(kNe) || '').trim().toLowerCase() !== vNe;
                }
                var idxEq = part.indexOf('=');
                if (idxEq > 0) {
                    var kEq = part.slice(0, idxEq).trim(), vEq = part.slice(idxEq + 1).trim().toLowerCase();
                    return (qs.get(kEq) || '').trim().toLowerCase() === vEq;
                }
                return true;
            });
        }
        function updateBulk() {
            var n = allMatching ? total : Object.keys(selection).length;
            var allowed = cfg.bulkActions.filter(function (a) { return matchesWhenParam(a.whenParam); });
            if (bulkBottom) {
                bulk.hidden = !cfg.selectable || allowed.length === 0;
                if (bulk.hidden) return;
                bulk.classList.toggle('has-selection', n > 0);
                slot(bulk, 'bulkText').textContent = n === 0 ? (T.selectRows || 'Select rows to act on them') : fmt(T.selected, n);
                var clearBtn = slot(bulk, 'clearBtn');
                if (clearBtn) clearBtn.hidden = n === 0;
                var holder = slot(bulk, 'bulkActions');
                holder.textContent = '';
                var primaryActs = allowed.filter(function (a) { return !a.overflow; });
                var overflowActs = allowed.filter(function (a) { return !!a.overflow; });
                primaryActs.forEach(function (a) {
                    var isDanger = a.tone === 'danger';
                    var b = tpl('dg-bulk-icon', {
                        button: { attrs: { title: a.label, 'aria-label': a.label } },
                        icon: { attrs: { class: a.icon ? ('bi ' + a.icon) : 'bi bi-check2' } },
                        text: a.icon ? '' : a.label
                    });
                    var btn = slot(b, 'button');
                    btn.classList.add(isDanger ? 'btn-outline-danger' : 'btn-outline-secondary');
                    if (a.icon) btn.classList.add('pems-grid__bulk-btn--icon');
                    btn.disabled = n === 0;
                    btn.addEventListener('click', function () { if (n > 0) runBulk(a); });
                    holder.appendChild(b);
                });
                if (overflowActs.length > 0) {
                    var moreEl = tpl('dg-bulk-more', { label: T.more || 'More' });
                    var toggleEl = slot(moreEl, 'toggle');
                    if (n === 0) { moreEl.classList.add('is-disabled'); toggleEl.setAttribute('aria-disabled', 'true'); }
                    moreEl.addEventListener('toggle', function () { if (n === 0 && moreEl.open) moreEl.open = false; });
                    var menuEl = slot(moreEl, 'menu');
                    overflowActs.forEach(function (a) {
                        var mi = tpl('dg-bulk-menu-item', {
                            icon: { attrs: { class: a.icon ? ('bi ' + a.icon) : 'bi bi-dot' } },
                            text: a.label
                        });
                        var mbtn = slot(mi, 'button');
                        if (a.tone === 'danger') mbtn.classList.add('text-danger');
                        mbtn.disabled = n === 0;
                        mbtn.addEventListener('click', function () { moreEl.open = false; if (n > 0) runBulk(a); });
                        menuEl.appendChild(mi);
                    });
                    holder.appendChild(moreEl);
                }
                if (n > 0 && !allMatching && total && n < total) {
                    var allLink = tpl('dg-bulk-link', { button: fmt(T.selectAllMatching, total) });
                    slot(allLink, 'button').addEventListener('click', function () { allMatching = true; draw(); });
                    holder.appendChild(allLink);
                }
                return;
            }
            bulk.hidden = !cfg.selectable || n === 0;
            if (bulk.hidden) return;
            slot(bulk, 'bulkText').textContent = fmt(T.selected, n);
            var holder2 = slot(bulk, 'bulkActions');
            holder2.textContent = '';
            if (!allMatching && total && n < total) {
                var all2 = tpl('dg-bulk-link', { button: fmt(T.selectAllMatching, total) });
                slot(all2, 'button').addEventListener('click', function () { allMatching = true; draw(); });
                holder2.appendChild(all2);
            }
            allowed.forEach(function (a) {
                var b2 = tpl('dg-bulk-action', { button: a.label });
                var btn2 = slot(b2, 'button'); btn2.classList.add('btn-' + (a.tone || 'primary'));
                btn2.addEventListener('click', function () { runBulk(a); });
                holder2.appendChild(b2);
            });
        }
        function resolveBulkIds() {
            if (!allMatching) return Promise.resolve(Object.keys(selection));
            var p = query(0);
            p.set('page', '1');
            p.set('pageSize', String(Math.min(Math.max(total || 0, cfg.pageSize || 50), 5000)));
            return fetch(cfg.url + (cfg.url.indexOf('?') < 0 ? '?' : '&') + p.toString(), { headers: { 'Accept': 'application/json' }, credentials: 'same-origin' })
                .then(function (r) { if (!r.ok) throw new Error(String(r.status)); return r.json(); })
                .then(function (d) { return (d.items || []).map(function (r) { return String(r[cfg.idField]); }); });
        }
        function runBulk(a) {
            var proceed = function (ids) {
                if (a.formUrl) { location.href = a.formUrl + (a.formUrl.indexOf('?') < 0 ? '?' : '&') + 'ids=' + ids.map(encodeURIComponent).join(','); return; }
                var body = { action: a.key, allMatching: allMatching, ids: ids, query: allMatching ? query(0).toString() : null };
                fetch(a.url, { method: 'POST', credentials: 'same-origin', headers: { 'Content-Type': 'application/json', 'RequestVerificationToken': token() }, body: JSON.stringify(body) })
                    .then(function (r) { if (!r.ok) throw new Error(String(r.status)); clearSelection(); reload(); })
                    .catch(function () { statusEl.textContent = T.error; });
            };
            var go = function () {
                resolveBulkIds().then(proceed).catch(function () { statusEl.textContent = T.error; });
            };
            if (a.formUrl) { go(); return; }
            if (asks(a) && window.PemsDialog && typeof window.PemsDialog.confirm === 'function') window.PemsDialog.confirm(a.confirm).then(function (ok) { if (ok) go(); });
            else go();
        }

        // ---- panels: columns, views
        function openPanel(kind) {
            if (!panel.hidden && panel.getAttribute('data-kind') === kind) { panel.hidden = true; return; }
            panel.textContent = ''; panel.setAttribute('data-kind', kind); panel.hidden = false;
            if (kind === 'columns') cols.forEach(function (c) {
                var item = tpl('dg-menu-item', { text: c.header });
                var box = slot(item, 'box'); box.checked = c.visible;
                box.addEventListener('change', function () { c.visible = box.checked; offsets = layoutColumns(); buildHeader(); draw(); remember(); });
                var pin = slot(item, 'pin');
                pin.setAttribute('data-pin', c.pinned || 'none');
                pin.addEventListener('click', function () { c.pinned = !c.pinned ? 'start' : c.pinned === 'start' ? 'end' : null; pin.setAttribute('data-pin', c.pinned || 'none'); offsets = layoutColumns(); buildHeader(); draw(); remember(); });
                panel.appendChild(item);
            });
            if (kind === 'columns') {
                var reset = tpl('dg-menu-choice', { text: T.resetColumns || 'Reset columns' });
                reset.setAttribute('data-grid-reset-columns', '');
                reset.addEventListener('click', resetColumns);
                panel.appendChild(reset);
            }
            if (kind === 'density') ['comfortable', 'compact'].forEach(function (d) {
                var item = tpl('dg-menu-choice', { text: d === 'compact' ? T.compact : T.comfortable });
                if (state.density === d) item.classList.add('is-on');
                item.addEventListener('click', function () { state.density = d; panel.hidden = true; offsets = layoutColumns(); draw(); remember(); });
                panel.appendChild(item);
            });
            if (kind === 'settings') drawSettings();
            if (kind === 'keys') (cfg.keys || []).forEach(function (k) {
                var item = tpl('dg-key-item', { key: k.key === ' ' ? 'Space' : k.key, text: k.label });
                panel.appendChild(item);
            });
            if (kind === 'views') { drawViews(); if (!server.loaded) loadServerViews(function () { if (!panel.hidden && panel.getAttribute('data-kind') === 'views') drawViews(); }); }
        }
        // ---- saved views: the ones of this browser, and (SCRUM-793) the ones kept on the server per user and per role, which follow the user to another device; a view saved for a role is shared by its members
        var server = { views: [], roles: [], loaded: false };
        function loadServerViews(done) {
            fetch('/d/grid-views?f.viewsKey=eq:' + encodeURIComponent(cfg.viewsKey) + '&pageSize=100', { headers: { 'Accept': 'application/json' }, credentials: 'same-origin' })
                .then(function (r) { return r.ok ? r.json() : Promise.reject(r.status); })
                .then(function (d) {
                    var items = d.items || [];
                    server.views = items.filter(function (i) { return i.kind === 'view'; });
                    server.roles = items.filter(function (i) { return i.kind === 'role'; });
                    server.loaded = true;
                })
                .catch(function () { server.loaded = false; })     // no answer or no right: the views of this browser still work
                .then(done);
        }
        function parseState(text) { try { return JSON.parse(text); } catch (e) { return null; } }
        function drawViews() {
            panel.textContent = '';
            var views = store(viewsKey) || {};
            Object.keys(views).sort().forEach(function (name) {
                var item = tpl('dg-view-item', { name: name, remove: T.delete });
                slot(item, 'name').addEventListener('click', function () { applyView(views[name], false); panel.hidden = true; searchEl.value = state.search; buildHeader(); reload(); });
                slot(item, 'remove').addEventListener('click', function () { delete views[name]; store(viewsKey, views); drawViews(); });
                panel.appendChild(item);
            });
            server.views.forEach(function (v) {
                var label = v.scope === 'user' ? v.name : v.name + ' (' + v.scope.slice(5) + ')';
                var item = tpl('dg-view-item', { name: label, remove: T.delete });
                slot(item, 'name').addEventListener('click', function () { var st = parseState(v.state); if (!st) return; applyView(st, false); panel.hidden = true; searchEl.value = state.search; buildHeader(); reload(); });
                slot(item, 'remove').addEventListener('click', function () {
                    postForm('/a/grid-view-delete', { viewsKey: cfg.viewsKey, name: v.name, scope: v.scope })
                        .then(function () { loadServerViews(drawViews); });
                });
                panel.appendChild(item);
            });
            var form = tpl('dg-view-save', { input: { attrs: { placeholder: T.viewName, 'aria-label': T.viewName } }, button: T.saveView });
            var input = slot(form, 'input');
            var scopeBox = null;
            if (server.loaded) {
                var picker = tpl('dg-view-scope');
                scopeBox = slot(picker, 'scope');
                scopeBox.appendChild(tpl('dg-view-option', { option: { text: T.viewScopeMe || 'Only me', attrs: { value: 'user' } } }));
                server.roles.forEach(function (r) { scopeBox.appendChild(tpl('dg-view-option', { option: { text: r.name, attrs: { value: r.scope } } })); });
                panel.appendChild(picker);
            }
            slot(form, 'button').addEventListener('click', function () {
                var name = input.value.trim();
                if (!name) { input.focus(); return; }
                if (server.loaded) {
                    postForm('/a/grid-view-save', { viewsKey: cfg.viewsKey, name: name, scope: scopeBox ? scopeBox.value : 'user', state: JSON.stringify(snapshot()) })
                        .then(function (r) { if (!r.ok) { views[name] = snapshot(); store(viewsKey, views); } })      // refused or offline: keep it in this browser
                        .catch(function () { views[name] = snapshot(); store(viewsKey, views); })
                        .then(function () { loadServerViews(drawViews); });
                    return;
                }
                views[name] = snapshot(); store(viewsKey, views); drawViews();
            });
            panel.appendChild(form);
        }
        shell.addEventListener('click', function (e) {
            var act = e.target.closest('[data-act]');
            if (!act) return;
            var kind = act.getAttribute('data-act');
            if (kind === 'searchToggle' && searchWrap && searchBtn) {
                var opening = searchWrap.hidden;
                closePopovers(opening ? 'search' : null);
                searchWrap.hidden = !opening;
                searchBtn.setAttribute('aria-pressed', opening ? 'true' : 'false');
                searchBtn.classList.toggle('is-active', opening);
                if (opening) { searchEl.focus(); searchEl.select(); }
            }
            else if (kind === 'pageFilters' && dockedPageFilters) {
                var openPf = dockedPageFilters.hidden;
                closePopovers(openPf ? 'pageFilters' : null);
                dockedPageFilters.hidden = !openPf;
                act.setAttribute('aria-pressed', openPf ? 'true' : 'false');
                act.classList.toggle('is-active', openPf);
            }
            else if (kind === 'summary' && dockedSummary) { dockedSummary.hidden = !dockedSummary.hidden; act.setAttribute('aria-pressed', dockedSummary.hidden ? 'false' : 'true'); act.classList.toggle('is-active', !dockedSummary.hidden); }
            else if (kind === 'filters') { filterRow.hidden = !filterRow.hidden; act.setAttribute('aria-pressed', filterRow.hidden ? 'false' : 'true'); act.classList.toggle('is-active', !filterRow.hidden); }
            else if (kind === 'columns' || kind === 'density' || kind === 'views' || (kind === 'settings' && S)) { closePopovers('panel'); openPanel(kind); }
            else if (kind === 'export') act.setAttribute('href', cfg.exportUrl + (cfg.exportUrl.indexOf('?') < 0 ? '?' : '&') + query(0).toString());
            else if (kind === 'clearSel') { clearSelection(); draw(); }
            else if (kind === 'prevPage' || kind === 'nextPage' || kind === 'firstPage' || kind === 'lastPage') {
                var ps = Math.max(1, cfg.pageSize || 50), rh = rowHeight();
                var totalPages = Math.max(1, Math.ceil((total || 0) / ps));
                var nextP = kind === 'firstPage' ? 1 : kind === 'lastPage' ? totalPages : kind === 'prevPage' ? Math.max(1, logicalPage - 1) : Math.min(totalPages, logicalPage + 1);
                logicalPage = nextP; fetchPage(nextP);
                var maxScroll = Math.max(0, scroller.scrollHeight - scroller.clientHeight);
                scroller.scrollTop = Math.min((nextP - 1) * ps * rh, maxScroll);
                draw();
            }
        });
        document.addEventListener('click', function (e) {
            if (!shell.contains(e.target)) closePopovers(null);
            shell.querySelectorAll('.pems-grid__more[open]').forEach(function (d) { if (!d.contains(e.target)) d.removeAttribute('open'); });
        });
        var searchTimer;
        searchEl.value = state.search;
        if (searchBtn) searchBtn.classList.toggle('has-query', !!state.search);
        searchEl.addEventListener('input', function () {
            if (searchBtn) searchBtn.classList.toggle('has-query', !!searchEl.value.trim());
            clearTimeout(searchTimer);
            searchTimer = setTimeout(function () { state.search = searchEl.value.trim(); reload(); }, FILTER_DELAY);
        });

        // ---- SCRUM-845: keyboard shortcuts (cfg.keys): a row action of the cursor row, a link, or a command; the first grid of a page with keys owns the keyboard
        if (cfg.keys && cfg.keys.length && !document.documentElement.hasAttribute('data-pems-grid-keys')) {
            document.documentElement.setAttribute('data-pems-grid-keys', root.id || '');
            var moveCursor = function (step) {
                var count = total || 0;
                if (!count) return;
                cursor = Math.max(0, Math.min(count - 1, cursor < 0 ? 0 : cursor + step));
                var rh = rowHeight(), top = cursor * rh;
                if (top < scroller.scrollTop) scroller.scrollTop = top;
                else if (top + rh > scroller.scrollTop + scroller.clientHeight) scroller.scrollTop = top + rh - scroller.clientHeight;
                draw();
                // SCRUM-845: an open reading pane follows the cursor row
                if (pane && !pane.hidden) { var at = rowAt(cursor); if (paneOn(at)) { markRead(at); showPane(at); } }
            };
            var cursorItem = function () { return cursor >= 0 ? rowAt(cursor) : null; };
            document.addEventListener('keydown', function (e) {
                if (e.ctrlKey || e.metaKey || e.altKey || e.defaultPrevented || prefs.keys === false) return;
                var t = e.target;
                if (t === searchEl && e.key === 'Escape') { searchEl.blur(); closePopovers(null); e.preventDefault(); return; }
                if (t && (t.closest('input, textarea, select, [contenteditable=""], [contenteditable="true"]') || t.isContentEditable)) return;
                var openDialog = Array.prototype.some.call(document.querySelectorAll('dialog[open], .modal.show, [role="dialog"], [aria-modal="true"]'), function (d) { return d.offsetParent !== null || d.getClientRects().length > 0; });
                if (openDialog) return;
                var k = null;
                cfg.keys.forEach(function (x) {
                    if (k) return;
                    if (x.key === e.key || (x.key.length === 1 && e.key.length === 1 && x.key.toLowerCase() === e.key.toLowerCase())) { k = x; return; }
                    // SCRUM-1249: physical e.code fallback so shortcuts work on Persian (fa) keyboard layout
                    if (x.key.length === 1 && /^[a-z]$/i.test(x.key) && e.code === ('Key' + x.key.toUpperCase())) { k = x; return; }
                    if (x.key === '/' && e.code === 'Slash' && !e.shiftKey) { k = x; return; }
                    if (x.key === '?' && e.code === 'Slash' && e.shiftKey) { k = x; return; }
                });
                if (!k) return;
                var item = cursorItem();
                if (k.command === 'next') moveCursor(1);
                else if (k.command === 'prev') moveCursor(-1);
                else if (k.command === 'select') { if (!item || !cfg.selectable) return; var sid = String(item[cfg.idField]); setSelected(sid, !selection[sid]); draw(); }
                else if (k.command === 'open') { if (!item || (!rowTarget(item) && !paneOn(item))) return; openRow(item, cursor); }
                else if (k.command === 'search') openSearchPop();
                else if (k.command === 'density') { state.density = state.density === 'compact' ? 'comfortable' : 'compact'; offsets = layoutColumns(); draw(); remember(); }
                else if (k.command === 'clear') { closePopovers(null); closePane(); clearSelection(); cursor = -1; draw(); }
                else if (k.command === 'help') openPanel('keys');
                else if (k.href) window.location.href = k.href;
                else if (k.action) {
                    var a = rowAction(k.action);
                    if (!a || !item || !holds(a.showWhen, item)) return;
                    var url = actionUrl(a, item);
                    if (a.method === 'post') runRowAction(a, url, String(item[cfg.idField]), item); else window.location.href = url;
                }
                else return;
                e.preventDefault();
            });
        }

        offsets = layoutColumns();
        buildHeader();
        draw();
        fetchPage(1);

        root.pemsGrid = { reload: function () { reload(); }, selected: function () { return Object.keys(selection); }, state: snapshot };
    }

    // SCRUM-895: closing the dialog (button, backdrop, Escape) asks first when the embedded form has unsaved changes
    function askDiscard(frame) {
        var dirty = false;
        try { var w = frame.contentWindow; dirty = !!(w && w.PemsForm && w.PemsForm.isDirty && w.PemsForm.isDirty()); } catch (e) { }
        if (!dirty) return Promise.resolve(true);
        var text = document.body.getAttribute('data-pems-confirm-discard') || '';
        if (window.PemsDialog && window.PemsDialog.confirm) return window.PemsDialog.confirm(text, { tone: 'danger' });
        return Promise.resolve(true);   // without the PEMS confirm dialog the form closes, as an action without it runs (no browser pop-up)
    }
    // SCRUM-896: a form that answers with another page (a new record, an import review of the new batch) takes the whole window
    // there; an answer on the page that opened the dialog only closes it and refreshes
    function followRedirect(frame) {
        try {
            var target = frame.contentWindow.location;
            if (target.origin !== window.location.origin) return false;
            if (target.pathname === window.location.pathname) return false;
            window.location.assign(target.pathname + target.search + target.hash);
            return true;
        } catch (e) { return false; }
    }
    function openFormModal(href, title, opener, onDone) {
        var isFormModal = href && href.indexOf('/f/') === 0;
        var modal = formDialog(title);
        var frame = slot(modal, 'frame');
        var closeBtn = slot(modal, 'close');
        frame.setAttribute('src', href);
        var onKey = function (ke) { if (ke.key === 'Escape' && !ke.defaultPrevented && !document.querySelector('dialog[open]')) dismiss(); };
        var closeModal = function () { document.removeEventListener('keydown', onKey); modal.remove(); if (opener && opener.focus) opener.focus(); if (onDone) onDone(); };
        var asking = false; var dismiss = function () { if (asking) return; asking = true; askDiscard(frame).then(function (ok) { asking = false; if (ok) closeModal(); }); };
        document.addEventListener('keydown', onKey);
        closeBtn.addEventListener('click', dismiss);
        modal.addEventListener('click', function (me) { if (me.target === modal) dismiss(); });
        frame.addEventListener('load', function () {
            try {
                var loc = frame.contentWindow.location.pathname;
                if (isFormModal && loc && loc.indexOf('/f/') !== 0) { if (!followRedirect(frame)) closeModal(); return; }
                plainFrame(frame, isFormModal);
            } catch (e) { }
        });
        document.body.appendChild(modal);
        if (closeBtn && closeBtn.focus) closeBtn.focus();
    }
    function dialogForms() {
        var list = (document.body.getAttribute('data-pems-dialog-forms') || '').split(' ');
        var set = {};
        list.forEach(function (k) { if (k) set[k] = true; });
        return set;
    }
    function opensInDialog(href) {
        // SCRUM-1225: a form with modes may open in the dialog in one mode only ("key/create", "key/edit"): formMode names it, else a record id means edit
        var m = /^\/f\/([^\/?#]+)(\/[^?#]+)?(\?[^#]*)?/.exec(href || '');
        try {
            if (!m) return false;
            var key = decodeURIComponent(m[1]), forms = dialogForms();
            if (forms[key]) return true;
            var explicit = /[?&]formMode=(create|edit)(&|$)/.exec(m[3] || '');
            return !!forms[key + '/' + (explicit ? explicit[1] : (m[2] ? 'edit' : 'create'))];
        } catch (e) { return false; }
    }
    function wireGlobalFormModals() {
        if (document.body.dataset.pemsFormModalWired) return;
        document.body.dataset.pemsFormModalWired = '1';
        document.addEventListener('click', function (ev) {
            var gotoBtn = ev.target.closest('[data-goto-tab]');
            if (gotoBtn) {
                var tKey = gotoBtn.getAttribute('data-goto-tab');
                var tabBtn = tKey && document.querySelector('.pems-tabs__tab[data-tab-key="' + tKey + '"]');
                if (tabBtn) {
                    ev.preventDefault();
                    tabBtn.hidden = false;
                    tabBtn.click();
                    tabBtn.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
                    return;
                }
            }
            // SCRUM-939, G-12 (owner decision 2026-12-03): a link to a form opens the form's own page, as at the baseline, unless the form says
            // "openIn": "dialog" (its key is in <body data-pems-dialog-forms>) or the link itself asks for the dialog (data-pems-modal="1")
            var a = ev.target.closest('a[href^="/f/"], a[data-pems-modal="1"]');
            if (a && a.getAttribute('data-pems-modal') !== '1' && !opensInDialog(a.getAttribute('href'))) a = null;
            if (a && !ev.metaKey && !ev.ctrlKey && !ev.shiftKey && a.target !== '_blank' && !a.hasAttribute('data-pems-modal-wired')) {
                ev.preventDefault();
                var href = a.getAttribute('href');
                var isForm = href && href.indexOf('/f/') === 0;
                openFormModal(href, linkLabel(a), a, isForm ? function () { window.location.reload(); } : null);
                return;
            }
            // Inside an embedded modal iframe, navigating to a full /p/ page breaks out to the top window
            if (window.self !== window.top) {
                var navLink = ev.target.closest('a[href^="/p/"]');
                if (navLink && !ev.metaKey && !ev.ctrlKey && !ev.shiftKey && !navLink.hasAttribute('data-pems-modal')) {
                    ev.preventDefault();
                    window.top.location.assign(navLink.getAttribute('href'));
                    return;
                }
            }
        });
    }
    function scan(scope) { (scope || document).querySelectorAll('[data-pems-grid]').forEach(init); }
    function boot() {
        scan(document);
        wireGlobalFormModals();
        new MutationObserver(function (list) { list.forEach(function (m) { if (m.target && m.target.closest && m.target.closest('[data-pems-grid-ready]')) return; m.addedNodes.forEach(function (n) { if (n.nodeType === 1) { if (n.matches && n.matches('[data-pems-grid]')) init(n); scan(n); } }); }); }).observe(document.body, { childList: true, subtree: true });
    }
    window.PemsGrid = { init: init, scan: scan };
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', boot);
    else boot();
})();
