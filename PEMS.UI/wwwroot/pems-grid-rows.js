// The body of a data grid (pems-grid.js): the rows in view, the height of the list, and what follows every draw (status line, pager, counts, the open tab).
(function () {
    'use strict';

    var Dom = window.PemsDom, tpl = Dom.tpl, slot = Dom.slot, fmt = Dom.fmt;
    var Grid = window.PemsGridParts = window.PemsGridParts || {};

    var OVERSCAN = 6;      // rows written above and below the ones in view
    var SMALL = 8;         // up to this many rows a list is as high as its rows
    var OWN_CLICK = 'a, button, input, select, label, summary, details, .pems-grid__actions';

    // ---- the height of the list

    function setHeight(g, size, least) {
        g.el.scroller.style.blockSize = size;
        g.el.scroller.style.maxBlockSize = least || size;
    }

    /** The declared height, or, in a grid that fits the window, the room between its top and its footer. */
    function fitHeight(g) {
        if (g.singleRow) return;
        if (!g.fitViewport) { setHeight(g, g.cfg.height + 'px'); return; }
        if (g.root.closest('.tab-pane') && !g.root.closest('.tab-pane.active')) return;
        var place = g.el.scroller.getBoundingClientRect();
        if (place.width <= 0) return;
        var footer = g.shell.querySelector('.pems-grid__footer'), strip = g.shell.querySelector('.pems-grid__summary-dock');
        var bulk = g.bulkBottom && !g.el.bulk.hidden ? g.el.bulk.offsetHeight + 6 : 0;
        var below = (footer ? footer.offsetHeight : 44) + (strip ? strip.offsetHeight : 0) + bulk;
        setHeight(g, Math.max(320, Math.floor(window.innerHeight - place.top - below - 18)) + 'px');
    }

    function followWindow(g) {
        var waiting = false;
        function fitBody() {
            if (waiting) return;
            waiting = true;
            requestAnimationFrame(function () { waiting = false; fitHeight(g); Grid.redraw(g); });
        }
        window.addEventListener('resize', fitBody);
        if (typeof ResizeObserver !== 'undefined') new ResizeObserver(fitBody).observe(g.root);
        requestAnimationFrame(fitBody);
    }

    // a small list is as high as its rows; the height is set only when that changes, not on every scroll step
    function autoHeight(g) {
        var small = !g.singleRow && !g.fitViewport && g.total !== null && g.total <= SMALL;
        if (small === g.small) return;
        g.small = small;
        g.root.classList.toggle('pems-grid--auto-height', small);
        if (small) setHeight(g, 'auto', 'none'); else fitHeight(g);
    }

    // ---- the rows

    /** The rows to write for the place of the scroll bar. */
    function windowOf(g, count, height) {
        var scroller = g.el.scroller, top = Math.floor(scroller.scrollTop / height);
        if (!g.singleRow && count > 0 && count <= SMALL) return { first: 0, last: count - 1 };
        var end = Math.ceil((scroller.scrollTop + scroller.clientHeight) / height);
        return { first: Math.max(0, top - OVERSCAN), last: Math.min(count - 1, end + OVERSCAN) };
    }

    function toneClass(g, item) {
        var tone = g.cfg.rowToneField ? item[g.cfg.rowToneField] : null;
        if (tone === true) tone = 'warning';
        tone = String(tone || '').toLowerCase();
        return /^(danger|warning|muted|strikethrough)$/.test(tone) ? ['pems-grid__row--' + tone] : [];
    }

    function rowClasses(g, item, at) {
        if (!item) return ['is-loading'].concat(at === g.cursor ? 'is-cursor' : []);
        var id = Grid.idOf(g, item), classes = toneClass(g, item);
        if (g.selection[id]) classes.push('is-selected');
        if (g.cfg.emphasisField && item[g.cfg.emphasisField]) classes.push('is-emphasis');
        if (id === g.paneItem) classes.push('is-pane-active');
        if (at === g.cursor) classes.push('is-cursor');
        if (Grid.rowTarget(g, item) || Grid.paneOn(g, item)) classes.push('is-clickable');
        return classes;
    }

    function checkBox(g, item, at) {
        var cell = Grid.checkCell('dg-check'), box = slot(cell, 'check');
        box.setAttribute('aria-label', fmt(g.T.selectRow, at + 1));
        if (!item) { box.disabled = true; return cell; }
        box.checked = !!g.selection[Grid.idOf(g, item)] || g.allMatching;
        box.addEventListener('change', function () { Grid.select(g, Grid.idOf(g, item), box.checked); });
        return cell;
    }

    function gridRow(g, item, at, columns, height) {
        var row = tpl('dg-row'), classes = rowClasses(g, item, at);
        row.style.blockSize = height + 'px';
        row.setAttribute('aria-rowindex', String(at + 2));
        row.classList.add.apply(row.classList, classes);
        if (classes.indexOf('is-selected') >= 0) row.setAttribute('aria-selected', 'true');
        if (g.cfg.selectable) row.appendChild(checkBox(g, item, at));
        columns.forEach(function (c) { row.appendChild(Grid.cellFor(g, c, item, at)); });
        if (classes.indexOf('is-clickable') >= 0) row.addEventListener('click', function (e) { if (!e.target.closest(OWN_CLICK)) Grid.openRow(g, item, at); });
        return row;
    }

    function rowPlace(row) { return row.getAttribute('aria-rowindex'); }

    /** What the user has in hand in the rows, which a draw writes anew: the control with the focus and the unfolded menu. */
    function inHand(g) {
        var rows = Array.prototype.slice.call(g.el.rows.children), active = document.activeElement;
        var row = rows.filter(function (r) { return r.contains(active); })[0], unfolded = rows.filter(function (r) { return r.querySelector('details[open]'); })[0];
        return { unfolded: unfolded ? rowPlace(unfolded) : '', focus: row ? { row: rowPlace(row), was: Dom.focusIn(row) } : active === g.el.scroller ? g.awaited : null };
    }

    /** Gives it back. Without its row the list itself has the focus, never the page; a row that is still read gets it when it comes. */
    function handBack(g, had) {
        g.awaited = null;
        Array.prototype.forEach.call(g.el.rows.children, function (row) {
            if (rowPlace(row) === had.unfolded && row.querySelector('details')) row.querySelector('details').open = true;
            if (had.focus && rowPlace(row) === had.focus.row) Dom.focusAgain(row, had.focus.was, { preventScroll: true });
        });
        if (!had.focus || g.el.rows.contains(document.activeElement)) return;
        g.el.scroller.focus({ preventScroll: true });
        if (g.total === null || Object.keys(g.inflight).length) g.awaited = had.focus;
    }

    function drawRows(g, count) {
        var had = inHand(g), height = Grid.rowHeight(g), columns = Grid.visibleCols(g), box = g.el.rows, part = windowOf(g, count, height);
        g.el.spacer.style.blockSize = count * height + 'px';
        box.textContent = '';
        box.style.transform = 'translateY(' + part.first * height + 'px)';
        for (var i = part.first; i <= part.last; i++) {
            var item = Grid.rowAt(g, i);
            box.appendChild(gridRow(g, item, i, columns, height));
        }
        handBack(g, had);
        g.el.scroller.setAttribute('aria-rowcount', String(count + 1));
        g.el.scroller.setAttribute('aria-colcount', String(columns.length + (g.cfg.selectable ? 1 : 0)));
    }

    // ---- after the rows: the status line, the pager, the check box of the header, the tab the grid is in

    function pageCount(g) { return Math.max(1, Math.ceil((g.total || 0) / g.cfg.pageSize)); }

    function drawStatus(g) {
        var T = g.T;
        g.el.status.textContent = g.told ? g.told : g.failed ? T.error : g.total === null ? T.loading : g.total === 0 ? T.empty : fmt(T.rows, g.total);
    }

    function drawPager(g) {
        var el = g.el, T = g.T, size = g.cfg.pageSize, last = pageCount(g), several = last > 1, number = Grid.number;
        var page = g.logicalPage = Math.max(1, Math.min(g.logicalPage, last));
        el.pager.hidden = g.singleRow || !g.total;
        if (el.pager.hidden) return;
        [el.pgInfo, el.prevBtn, el.nextBtn, el.firstBtn, el.lastBtn].forEach(function (part) { part.hidden = !several; });
        el.pager.dataset.curPage = String(page);
        el.pager.dataset.totalPages = String(last);
        if (!several) return;
        el.pgInfo.textContent = fmt(T.page || '{0} / {1}', number(page), number(last));
        el.prevBtn.disabled = el.firstBtn.disabled = page <= 1;
        el.nextBtn.disabled = el.lastBtn.disabled = page >= last;
        if (g.failed || g.told || !T.showing) return;
        el.status.textContent = fmt(T.showing, number((page - 1) * size + 1), number(Math.min(g.total, page * size)), number(g.total));
    }

    /** Goes to a page by one of the pager's buttons. */
    function turnPage(g, kind) {
        var last = pageCount(g), scroller = g.el.scroller;
        g.told = '';
        var page = { firstPage: 1, lastPage: last, prevPage: Math.max(1, g.logicalPage - 1), nextPage: Math.min(last, g.logicalPage + 1) }[kind];
        g.logicalPage = page;
        Grid.fetchPage(g, page);
        scroller.scrollTop = Math.min((page - 1) * g.cfg.pageSize * Grid.rowHeight(g), Math.max(0, scroller.scrollHeight - scroller.clientHeight));
        Grid.draw(g);
    }

    // the page of the pager follows the scroll bar; at the lower end it is the last page, which may be too short to scroll to its first row
    function followScroll(g) {
        var scroller = g.el.scroller, waiting = false;
        scroller.addEventListener('scroll', function () {
            if (waiting) return;
            waiting = true;
            requestAnimationFrame(function () {
                waiting = false;
                var end = Math.max(0, scroller.scrollHeight - scroller.clientHeight), last = pageCount(g);
                var atEnd = g.total !== null && end > 0 && scroller.scrollTop >= end - 1;
                g.logicalPage = atEnd ? last : Math.min(last, Math.floor(scroller.scrollTop / (g.cfg.pageSize * Grid.rowHeight(g))) + 1);
                Grid.draw(g);
            });
        });
    }

    function drawHeaderCheck(g) {
        var box = g.el.head.querySelector('[data-slot="check"]'), count = Object.keys(g.selection).length;
        if (!box) return;
        box.checked = g.allMatching || (count > 0 && count >= Math.min(g.total || 0, Object.keys(g.pages).length * g.cfg.pageSize));
        box.indeterminate = !g.allMatching && count > 0 && !box.checked;
    }

    function totalOf(grids) {
        return grids.reduce(function (sum, grid) { return sum + (parseInt(grid.getAttribute('data-pems-grid-total'), 10) || 0); }, 0);
    }

    /** The tab a grid is in shows how many rows its grids have, and goes away when they have none, if the tab asks for that. */
    function countInTab(g) {
        var panel = g.root.closest('.pems-tabs__panel[id]');
        if (!panel || g.total === null) return;
        g.root.setAttribute('data-pems-grid-total', String(g.total));
        var tab = document.querySelector('.pems-tabs__tab[aria-controls="' + panel.id + '"]');
        if (!tab) return;
        var grids = Array.prototype.slice.call(panel.querySelectorAll('[data-pems-grid]'));
        var counted = grids.filter(function (grid) { return !grid.closest('[data-skip-tab-count="1"]'); });
        if (tab.getAttribute('data-show-count') === '1' && counted.length) tab.setAttribute('data-count', String(totalOf(counted)));
        var known = grids.every(function (grid) { return grid.hasAttribute('data-pems-grid-total'); });
        if (!known || tab.getAttribute('data-hide-empty') !== '1') return;
        tab.hidden = totalOf(grids) === 0;
        if (!tab.hidden || tab.getAttribute('aria-selected') !== 'true') return;
        var tabs = tab.closest('[data-pems-tabs]'), next = tabs && tabs.querySelector('.pems-tabs__tab:not([hidden])');
        if (next) next.click();
    }

    function drawGrid(g) {
        var count = g.total || 0;
        if (g.root.getAttribute('data-pems-variant') === 'cards') { Grid.drawCards(g, count); drawStatus(g); return; }
        drawRows(g, count);
        drawStatus(g);
        autoHeight(g);
        drawPager(g);
        Grid.drawChips(g);
        if (g.root.pemsRefreshFacets) g.root.pemsRefreshFacets();
        countInTab(g);
        Grid.drawBulk(g);
        drawHeaderCheck(g);
    }

    Object.assign(Grid, { draw: drawGrid, setHeight: setHeight, followWindow: followWindow, followScroll: followScroll, turnPage: turnPage });
})();
