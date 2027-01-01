// The rows of a data grid (pems-grid.js): the query, one page at a time from cfg.url, and the requests and the browser storage the other parts use.
(function () {
    'use strict';

    var Dom = window.PemsDom;
    var Grid = window.PemsGridParts = window.PemsGridParts || {};

    var LARGEST_PAGE = 500;   // GridRequest.MaxPageSize
    var CELL_OPS = { '>=': 'gte', '<=': 'lte', '>': 'gt', '<': 'lt', '!=': 'ne', '=': 'eq' };

    /** Reads a key of the browser storage, or writes it when a value is given. */
    function store(key, value) {
        try {
            if (value !== undefined) { window.localStorage.setItem(key, JSON.stringify(value)); return null; }
            return JSON.parse(window.localStorage.getItem(key) || 'null');
        } catch (e) { return null; }   // storage blocked: nothing is remembered
    }

    /** A form post to an action of the site; the answer is JSON. */
    function postBody(url, body, options) {
        return window.PemsFetch.answer(url, Object.assign({
            method: 'POST', body: body, headers: { 'Accept': 'application/json', 'Content-Type': 'application/x-www-form-urlencoded' }
        }, options));
    }

    function encoded(fields) {
        return Object.keys(fields).map(function (k) { return encodeURIComponent(k) + '=' + encodeURIComponent(fields[k]); }).join('&');
    }

    function postForm(url, fields) { return postBody(url, encoded(fields)); }

    /** The query as address parameters: the sort, the search and the filters (">=5" in a number or date column is an operator); page 0 leaves the page out. */
    function query(g, page) {
        var p = new URLSearchParams(), state = g.state;
        if (page) { p.set('page', String(page)); p.set('pageSize', String(g.cfg.pageSize)); }
        if (state.sort.length) p.set('sort', state.sort.map(function (s) { return (s.desc ? '-' : '') + s.key; }).join(','));
        if (state.search) p.set('q', state.search);
        Object.keys(state.filters).forEach(function (k) {
            var col = g.cols.filter(function (c) { return c.key === k; })[0], text = String(state.filters[k]).trim();
            if (!text) return;
            var m = /^(>=|<=|!=|>|<|=)\s*(.*)$/.exec(text);
            p.set('f.' + k, m && col && col.type !== 'text' && col.type !== 'badge' ? CELL_OPS[m[1]] + ':' + m[2] : text);
        });
        return p;
    }

    function gridAddress(g, params) { return Dom.withQuery(g.cfg.url, params.toString()); }

    /** One page of the rows; a refusal is rejected with its answer, which may tell the user why ({ told }). */
    function read(address, signal) {
        return window.PemsFetch.answer(address, { headers: { 'Accept': 'application/json' }, signal: signal }).then(function (r) {
            return r.json().then(function (data) { return r.ok ? data : Promise.reject(data); });
        });
    }

    function fetchPage(g, n) {
        if (g.pages[n] || g.inflight[n]) return;
        g.inflight[n] = true;
        g.el.scroller.setAttribute('aria-busy', 'true');
        var mine = g.generation;   // a late answer of an older query is ignored
        read(gridAddress(g, query(g, n)), g.abort ? g.abort.signal : undefined)
            .then(function (data) {
                if (mine !== g.generation) return;
                g.pages[n] = data.items || [];
                if (g.total === null || n === 1) g.total = data.total;
                g.failed = false;
                g.told = data.told || g.told;   // a part of the list that was not read
                Grid.draw(g);
            })
            .catch(function (err) {
                if ((err && err.name === 'AbortError') || mine !== g.generation) return;
                g.failed = true;
                g.told = (err && err.told) || '';
                g.el.status.textContent = g.told || g.T.error;
            })
            .then(function () {
                if (mine !== g.generation) return;
                delete g.inflight[n];
                if (!Object.keys(g.inflight).length) g.el.scroller.setAttribute('aria-busy', 'false');
            });
    }

    /** Forgets the rows and asks again from the first page. */
    function reloadGrid(g, keepSelection) {
        g.generation++;
        Object.assign(g, { pages: {}, inflight: {}, total: null, failed: false, told: '', logicalPage: 1 });
        if (g.abort) g.abort.abort();
        g.abort = typeof AbortController !== 'undefined' ? new AbortController() : null;
        if (!keepSelection) Grid.clearSelection(g);
        g.el.scroller.scrollTop = 0;
        Grid.layoutColumns(g);
        if (g.el.head.childNodes.length) Grid.syncHeader(g); else Grid.buildHeader(g);
        Grid.remember(g);
        Grid.draw(g);
        fetchPage(g, 1);
    }

    /** Reads the rows again after an action and keeps what the action answered in the status line. */
    function reloadAndTell(g, text) {
        reloadGrid(g);
        g.told = text || '';
    }

    /** The row at an index; null while its page is on the way. */
    function rowAt(g, i) {
        var size = g.cfg.pageSize, n = Math.floor(i / size) + 1, page = g.pages[n];
        if (!page) { fetchPage(g, n); return null; }
        return page[i % size] || null;
    }

    function rowId(g, item) { return String(item[g.cfg.idField]); }

    /** The ids of every row of the query, not only the loaded ones: read page by page, in the largest page a source gives. */
    function matchingIds(g) {
        var ids = [];
        function readPage(n) {
            var p = query(g, 0);
            p.set('page', String(n));
            p.set('pageSize', String(LARGEST_PAGE));
            return Dom.getJson(gridAddress(g, p)).then(function (d) {
                var rows = d.items || [];
                rows.forEach(function (r) { ids.push(rowId(g, r)); });
                return rows.length && ids.length < d.total ? readPage(n + 1) : ids;
            });
        }
        return readPage(1);
    }

    Object.assign(Grid, {
        store: store, post: postBody, postForm: postForm, query: query, fetchPage: fetchPage, reload: reloadGrid, reloadAndTell: reloadAndTell, rowAt: rowAt, idOf: rowId, matchingIds:
        matchingIds
    });
})();
