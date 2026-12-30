// The columns of a data grid (pems-grid.js): what the definition says, the layout a user keeps (width, order, pinning, hidden), the header with sorting,
// moving and resizing, and the column filters.
(function () {
    'use strict';

    var Dom = window.PemsDom, tpl = Dom.tpl, slot = Dom.slot;
    var Grid = window.PemsGridParts = window.PemsGridParts || {};

    var FILTER_DELAY = 350;
    // the least width of a flexible column when the grid fits its columns to the window
    var LEAST_WIDTH = 60;   // what a user can make of a column
    var LEAST = { icon: 42, number: 56, bool: 56, boolean: 56, badge: 92, date: 98, 'due-date': 98 };

    function columnOf(c, cfg) {
        var width = c.width || 140;
        return {
            key: c.key, header: c.header, type: c.type || 'text', width: width, align: c.align || null, visible: !c.hidden,
            sortable: c.sortable !== false, filterable: c.filterable !== false,
            pinned: c.pinned || (c.type === 'actions' && cfg.pageSize !== 1 && width <= 220 ? 'end' : null),
            href: c.href || null, subtitleKey: c.subtitleKey || null, labels: c.labels || null, showAvatar: !!c.showAvatar, hideZero: !!c.hideZero,
            icon: c.icon || null, iconOff: c.iconOff || null, icons: c.icons || null, tones: c.tones || null, toneField: c.toneField || null,
            overdueField: c.overdueField || null,
            action: c.action || null, actions: c.actions || [], inlineActions: c.inlineActions || 3, revealOnHover: !!c.revealOnHover
        };
    }

    // ---- the layout a user keeps

    function layoutOf(cols) {
        return cols.map(function (c) { return { key: c.key, visible: c.visible, pinned: c.pinned, width: c.width }; });
    }

    /** What a saved view holds: the layout of the columns and the query. */
    function snapshot(g) {
        return { cols: layoutOf(g.cols), sort: g.state.sort, filters: g.state.filters, search: g.state.search, density: g.state.density };
    }

    function rememberLayout(g) { Grid.store(g.stateKey, snapshot(g)); }

    /** A saved layout or view with the present keys of the columns: a column names the key it had before (formerKey). */
    function presentKeys(view, columns) {
        var now = {};
        columns.forEach(function (c) { if (c.formerKey) now[c.formerKey] = c.key; });
        columns.forEach(function (c) { delete now[c.key]; });   // the key is a column of its own now
        function renamed(s) { return now[s.key] ? Object.assign({}, s, { key: now[s.key] }) : s; }
        var filters = {};
        Object.keys(view.filters || {}).forEach(function (k) { filters[now[k] || k] = view.filters[k]; });
        return Object.assign({}, view, { cols: (view.cols || []).map(renamed), sort: (view.sort || []).map(renamed), filters: filters });
    }

    /** The columns in the order and form of a kept layout; a column the layout does not know comes last, as it is. */
    function arranged(cols, layout) {
        var left = cols.slice(), known = [];
        layout.forEach(function (s) {
            var c = left.filter(function (x) { return x.key === s.key; })[0];
            if (!c) return;
            c.visible = s.visible;
            c.pinned = s.pinned;
            c.width = s.width || c.width;
            known.push(c);
            left.splice(left.indexOf(c), 1);
        });
        return known.concat(left);
    }

    /** Takes a saved view; layoutOnly leaves the sort, the filters and the search as they are. */
    function applyView(g, view, layoutOnly) {
        var v = presentKeys(view, g.cfg.columns);
        g.cols = arranged(g.cols, v.cols);
        if (!layoutOnly) { g.state.sort = v.sort || []; g.state.filters = v.filters || {}; g.state.search = v.search || ''; }
        g.state.density = v.density || g.state.density;
    }

    /** Forgets this user's layout; the sort, filters and search stay. */
    function resetColumns(g) {
        g.cols = arranged(g.cols, g.defaults.cols);
        g.state.density = g.defaults.density;
        try { window.localStorage.removeItem(g.stateKey); } catch (e) { /* storage blocked: nothing was remembered */ }
        g.el.panel.hidden = true;
        rebuild(g);
        var button = g.el.columnsBtn;
        if (button) button.focus();
    }

    // ---- the column template and the offsets of the pinned columns

    function visibleCols(g) { return g.cols.filter(function (c) { return c.visible; }); }

    function rowHeight(g) {
        var compact = g.state.density === 'compact';
        if (g.cols.some(function (c) { return c.visible && c.subtitleKey; })) return compact ? 46 : 56;
        return compact ? Math.round(g.cfg.rowHeight * 0.72) : g.cfg.rowHeight;
    }

    function keepsWidth(c) { return c.type === 'actions' || !!c.pinned; }
    function leastWidth(c) { return c.subtitleKey ? Math.max(240, Math.min(c.width || 280, 320)) : LEAST[c.type] || 108; }

    /** The widths in use: the declared ones, or, in a grid that fits the window, flexible columns scaled to the room there is. */
    function widthsOf(g, columns) {
        var widths = columns.map(function (c) { return c.width || 140; });
        var room = !g.singleRow && g.fitViewport ? g.el.scroller.clientWidth : 0;
        var fixed = g.cfg.selectable ? 44 : 0, flexible = 0;
        columns.forEach(function (c, i) { if (keepsWidth(c)) fixed += widths[i]; else flexible += widths[i]; });
        if (room <= 0 || !flexible || fixed + flexible === room) return widths;
        var scale = Math.max(0, room - fixed) / flexible;
        return widths.map(function (w, i) { return keepsWidth(columns[i]) ? w : Math.max(leastWidth(columns[i]), Math.round(w * scale)); });
    }

    function layoutColumns(g) {
        var columns = visibleCols(g), widths = widthsOf(g, columns), start = g.cfg.selectable ? 44 : 0, end = 0;
        var parts = (g.cfg.selectable ? [44] : []).concat(widths);
        g.root.style.setProperty('--grid-row-height', rowHeight(g) + 'px');
        g.offsets = {};
        columns.forEach(function (c, i) { if (c.pinned === 'start') { g.offsets[c.key] = start; start += widths[i]; } });
        for (var i = columns.length - 1; i >= 0; i--) if (columns[i].pinned === 'end') { g.offsets[columns[i].key] = end; end += widths[i]; }
        var width = parts.reduce(function (sum, w) { return sum + parseInt(w, 10); }, 0);
        [g.el.head, g.el.filters, g.el.rows].forEach(function (el) {
            el.style.setProperty('--dg-cols', parts.map(function (w) { return w + 'px'; }).join(' '));
            el.style.inlineSize = width + 'px';
        });
        g.el.scroller.classList.toggle('is-compact', g.state.density === 'compact');
    }

    function redrawColumns(g) { layoutColumns(g); Grid.draw(g); }
    function rebuild(g) { layoutColumns(g); buildHeader(g); Grid.draw(g); }

    function setDensity(g, density) { g.state.density = density; redrawColumns(g); rememberLayout(g); }

    function alignOf(c) { return c.align || (c.type === 'number' ? 'end' : 'start'); }

    function pinCell(g, el, col) {
        if (!col.pinned) return;
        el.classList.add('is-pinned', col.pinned === 'start' ? 'is-pinned-start' : 'is-pinned-end');
        el.style.setProperty(col.pinned === 'start' ? 'inset-inline-start' : 'inset-inline-end', (g.offsets[col.key] || 0) + 'px');
    }

    /** A cell of the check box column: always first, always in view. */
    function checkCell(name) {
        var cell = tpl(name);
        cell.classList.add('is-pinned', 'is-pinned-start');
        cell.style.insetInlineStart = '0px';
        return cell;
    }

    // ---- sorting, resizing and moving

    function sortOf(g, key) { return g.state.sort.filter(function (s) { return s.key === key; })[0]; }

    function showSort(cell, sorted) {
        cell.setAttribute('aria-sort', sorted ? (sorted.desc ? 'descending' : 'ascending') : 'none');
        cell.classList.toggle('is-asc', !!(sorted && !sorted.desc));
        cell.classList.toggle('is-desc', !!(sorted && sorted.desc));
    }

    function toggleSort(g, key, add) {
        var current = sortOf(g, key);
        var next = !current ? { key: key, desc: false } : !current.desc ? { key: key, desc: true } : null;
        var rest = add ? g.state.sort.filter(function (s) { return s.key !== key; }) : [];
        g.state.sort = next ? rest.concat([next]) : rest;
        Grid.reload(g, true);
    }

    function startResize(g, e, c) {
        e.preventDefault();
        var startX = e.clientX, startWidth = c.width, direction = Dom.isRtl(g.root) ? -1 : 1;
        function resizeTo(ev) { setWidth(c, startWidth + (ev.clientX - startX) * direction); redrawColumns(g); }
        function up() { document.removeEventListener('pointermove', resizeTo); document.removeEventListener('pointerup', up); rememberLayout(g); }
        document.addEventListener('pointermove', resizeTo);
        document.addEventListener('pointerup', up);
    }

    function indexOf(cols, key) { return cols.map(function (c) { return c.key; }).indexOf(key); }

    /** Moves a column before or after another one. */
    function reorder(g, fromKey, toKey, after) {
        var from = indexOf(g.cols, fromKey);
        if (from < 0 || fromKey === toKey || indexOf(g.cols, toKey) < 0) return;
        var moved = g.cols.splice(from, 1)[0];
        g.cols.splice(indexOf(g.cols, toKey) + (after ? 1 : 0), 0, moved);
        rebuild(g);
        rememberLayout(g);
    }

    function isMovable(g, c) { return !g.singleRow && !keepsWidth(c); }

    function setWidth(c, width) { c.width = Math.max(LEAST_WIDTH, width); }

    function makeMovable(g, cell, c, resizer) {
        cell.setAttribute('draggable', 'true');
        cell.classList.add('is-draggable');
        cell.addEventListener('dragstart', function (e) {
            if (e.target === resizer) { e.preventDefault(); return; }
            g.dragged = c.key;
            cell.classList.add('is-dragging');
            if (e.dataTransfer) { e.dataTransfer.effectAllowed = 'move'; e.dataTransfer.setData('text/plain', c.key); }
        });
        cell.addEventListener('dragover', function (e) {
            if (!g.dragged || g.dragged === c.key) return;
            e.preventDefault();
            if (e.dataTransfer) e.dataTransfer.dropEffect = 'move';
            var r = cell.getBoundingClientRect(), middle = r.left + r.width / 2;
            var after = Dom.isRtl(g.root) ? e.clientX < middle : e.clientX > middle;
            cell.classList.toggle('is-drop-after', after);
            cell.classList.toggle('is-drop-before', !after);
        });
        cell.addEventListener('dragleave', function () { cell.classList.remove('is-drop-before', 'is-drop-after'); });
        cell.addEventListener('drop', function (e) {
            e.preventDefault();
            var after = cell.classList.contains('is-drop-after'), from = g.dragged || (e.dataTransfer ? e.dataTransfer.getData('text/plain') : null);
            cell.classList.remove('is-drop-before', 'is-drop-after');
            g.dragged = null;
            reorder(g, from, c.key, after);
        });
        cell.addEventListener('dragend', function () {
            g.dragged = null;
            g.el.head.querySelectorAll('.is-dragging, .is-drop-before, .is-drop-after').forEach(function (el) {
                el.classList.remove('is-dragging', 'is-drop-before', 'is-drop-after');
            });
        });
    }

    // ---- the header row and the filter row

    function headerCell(g, c) {
        var cell = tpl('dg-hcell', { label: c.header }), label = slot(cell, 'label'), resizer = slot(cell, 'resize');
        cell.setAttribute('data-col-key', c.key);
        cell.classList.add('is-align-' + alignOf(c));
        showSort(cell, sortOf(g, c.key));
        pinCell(g, cell, c);
        if (!c.sortable) label.disabled = true;
        else label.addEventListener('click', function (e) { toggleSort(g, c.key, e.shiftKey); });
        resizer.addEventListener('pointerdown', function (e) { startResize(g, e, c); });
        if (isMovable(g, c)) makeMovable(g, cell, c, resizer);
        return cell;
    }

    function filterCell(g, c) {
        var cell = tpl('dg-fcell', { input: { attrs: { 'aria-label': g.T.filter + ': ' + c.header, 'data-key': c.key } } });
        var input = slot(cell, 'input'), timer;
        input.value = g.state.filters[c.key] || '';
        if (!c.filterable) input.disabled = true;
        input.addEventListener('input', function () {
            clearTimeout(timer);
            timer = setTimeout(function () {
                if (input.value) g.state.filters[c.key] = input.value; else delete g.state.filters[c.key];
                Grid.reload(g);
            }, FILTER_DELAY);
        });
        pinCell(g, cell, c);
        return cell;
    }

    function buildHeader(g) {
        var head = g.el.head, filters = g.el.filters;
        head.textContent = '';
        filters.textContent = '';
        if (g.cfg.selectable) {
            var cell = checkCell('dg-hcheck'), box = slot(cell, 'check');
            box.setAttribute('aria-label', g.T.selectLoaded);
            box.addEventListener('change', function () { Grid.selectLoaded(g, box.checked); });
            head.appendChild(cell);
            filters.appendChild(checkCell('dg-fblank'));
        }
        visibleCols(g).forEach(function (c) {
            head.appendChild(headerCell(g, c));
            filters.appendChild(filterCell(g, c));
        });
    }

    /** The header follows a new query without being built again, so the input in use keeps its focus. */
    function syncHeader(g) {
        g.el.head.querySelectorAll('[data-col-key]').forEach(function (cell) { showSort(cell, sortOf(g, cell.getAttribute('data-col-key'))); });
        g.el.filters.querySelectorAll('input[data-key]').forEach(function (input) {
            if (document.activeElement !== input) showFilter(g, input.getAttribute('data-key'), input);
        });
    }

    /** The filter input of a column shows the filter in use, whoever set it. */
    function showFilter(g, key, input) {
        var typed = input || g.root.querySelector('input[data-key="' + key + '"]'), wanted = g.state.filters[key] || '';
        if (typed && typed.value !== wanted) typed.value = wanted;
    }

    Object.assign(Grid, {
        isMovable: isMovable, setWidth: setWidth, reorder: reorder, FILTER_DELAY: FILTER_DELAY, columnOf: columnOf, layoutOf: layoutOf, snapshot: snapshot, remember: rememberLayout, presentKeys: presentKeys,
        applyView: applyView, resetColumns: resetColumns, visibleCols: visibleCols, rowHeight: rowHeight, layoutColumns: layoutColumns,
        redraw: redrawColumns, rebuild: rebuild, setDensity: setDensity, alignOf: alignOf, pinCell: pinCell, checkCell: checkCell, buildHeader: buildHeader,
        syncHeader: syncHeader, showFilter: showFilter
    });
})();
