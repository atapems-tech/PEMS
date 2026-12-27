// The row detail of a data grid (pems-grid.js): a button per row with the count of an array value of the row; it opens a small table of its items under it.
(function () {
    'use strict';

    var Dom = window.PemsDom, tpl = Dom.tpl, slot = Dom.slot;
    var Grid = window.PemsGridParts = window.PemsGridParts || {};

    /** The rowDetail input when it names a value and columns; its column is neither sorted nor filtered. */
    function detailOf(cfg, cols) {
        var detail = cfg.rowDetail;
        if (!detail || !detail.key || !Array.isArray(detail.columns) || !detail.columns.length) return null;
        cols.forEach(function (c) { if (c.key === detail.column) c.sortable = c.filterable = false; });
        return detail;
    }

    function detailItems(g, item) { var v = item[g.detail.key]; return Array.isArray(v) ? v : []; }

    /** True when the table of this row is open; the row is known by its place and its id, so another row at the place is not. */
    function isOpen(g, item, at) { return !!(g.opened[at] && g.opened[at].id === Grid.idOf(g, item)); }

    /** The height the opened tables above a row take. */
    function heightBefore(g, at) {
        return Object.keys(g.opened).reduce(function (sum, k) { return +k < at ? sum + (g.opened[k].h || 0) : sum; }, 0);
    }

    function detailCell(g, c, item, at) {
        var cell = tpl('dg-cell', { text: '' }), count = detailItems(g, item).length;
        if (!count) return cell;
        var label = Dom.fmt(g.detail.toggle, count);
        var attrs = { 'aria-expanded': String(isOpen(g, item, at)), 'aria-label': (c.header ? c.header + ': ' : '') + label, title: c.header || '' };
        var button = slot(tpl('dg-detail-toggle', { button: { text: label, attrs: attrs } }), 'button');
        button.addEventListener('click', function (e) {
            e.stopPropagation();
            if (isOpen(g, item, at)) delete g.opened[at]; else g.opened[at] = { id: Grid.idOf(g, item), h: 0 };
            Grid.draw(g);
        });
        cell.appendChild(button);
        return cell;
    }

    // an item that is a plain value stands in the first column
    function valueIn(g, entry, key) {
        if (entry === null || typeof entry !== 'object') return key === g.detail.columns[0].key ? entry : '';
        return Dom.valueOf(entry, String(key));
    }

    function detailTable(g, item, at) {
        var box = tpl('dg-detail'), head = slot(box, 'head'), body = slot(box, 'body');
        box.setAttribute('data-detail-at', String(at));
        box.style.inlineSize = g.el.scroller.clientWidth + 'px';   // the table stays in view when the list scrolls sideways
        g.detail.columns.forEach(function (c) { head.appendChild(tpl('dg-detail-hcell', { text: c.header || c.key })); });
        detailItems(g, item).forEach(function (entry) {
            var row = tpl('dg-detail-row');
            g.detail.columns.forEach(function (c) { row.appendChild(tpl('dg-detail-cell', { text: Dom.text(valueIn(g, entry, c.key)) })); });
            body.appendChild(row);
        });
        return box;
    }

    /** The rows are laid out again once with the real heights of the opened tables. */
    function measureDetails(g) {
        var changed = false;
        g.el.rowsBox.querySelectorAll('[data-detail-at]').forEach(function (box) {
            var opened = g.opened[box.getAttribute('data-detail-at')];
            if (opened && opened.h !== box.offsetHeight) { opened.h = box.offsetHeight; changed = true; }
        });
        if (changed) requestAnimationFrame(function () { Grid.draw(g); });
    }

    Object.assign(Grid, {
        detailOf: detailOf, isDetailOpen: isOpen, heightBefore: heightBefore, detailCell: detailCell, detailTable: detailTable, measureDetails:
        measureDetails
    });
})();
