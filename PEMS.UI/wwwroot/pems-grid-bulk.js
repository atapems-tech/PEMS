// Selection and bulk actions of a data grid (pems-grid.js). An action gets the chosen ids, or, for "all matching", the ids of every row of the query.
(function () {
    'use strict';

    var Dom = window.PemsDom, tpl = Dom.tpl, slot = Dom.slot, fmt = Dom.fmt;
    var Grid = window.PemsGridParts = window.PemsGridParts || {};

    function clearSelection(g) { g.selection = {}; g.allMatching = false; }

    function setSelected(g, id, on) {
        if (on) g.selection[id] = true; else delete g.selection[id];
        g.allMatching = false;
        Grid.draw(g);
    }

    /** The check box of the header: every loaded row, or none. */
    function selectLoaded(g, on) {
        clearSelection(g);
        if (on) Object.keys(g.pages).forEach(function (n) { g.pages[n].forEach(function (r) { g.selection[Grid.idOf(g, r)] = true; }); });
        Grid.draw(g);
    }

    /** True when the address of the page has the values an action asks for ("status=open&type!=draft"). */
    function fitsPage(condition) {
        var page = new URLSearchParams(window.location.search);
        return String(condition || '').split('&').every(function (part) {
            var m = /^([^=]*?)(!?=)(.*)$/.exec(part);
            if (!m || !m[1]) return true;
            var same = (page.get(m[1].trim()) || '').trim().toLowerCase() === m[3].trim().toLowerCase();
            return m[2] === '=' ? same : !same;
        });
    }

    function runBulk(g, a) {
        if (!g.allMatching && !Object.keys(g.selection).length) return;
        function failed() { g.el.status.textContent = g.T.error; }
        function send(ids) {
            if (a.formUrl) { location.href = Dom.withQuery(a.formUrl, 'ids=' + ids.map(encodeURIComponent).join(',')); return null; }
            var body = { action: a.key, allMatching: g.allMatching, ids: ids, query: g.allMatching ? Grid.query(g, 0).toString() : null };
            return fetch(a.url, {
                method: 'POST', credentials: 'same-origin', body: JSON.stringify(body),
                headers: { 'Content-Type': 'application/json', 'RequestVerificationToken': Dom.token() }
            }).then(function (r) {
                if (!r.ok) { failed(); return; }
                clearSelection(g);
                Grid.reload(g);
            });
        }
        function startBulk() { (g.allMatching ? Grid.matchingIds(g) : Promise.resolve(Object.keys(g.selection))).then(send).catch(failed); }
        if (a.formUrl) startBulk(); else Grid.asked(g, a, startBulk);   // a form asks for itself
    }

    function allMatchingLink(g, holder, count) {
        if (!count || g.allMatching || !g.total || count >= g.total) return;
        var link = tpl('dg-bulk-link', { button: fmt(g.T.selectAllMatching, g.total) });
        slot(link, 'button').addEventListener('click', function () { g.allMatching = true; Grid.draw(g); });
        holder.appendChild(link);
    }

    // ---- the bar over the list: shown with the first chosen row, its actions are buttons with their texts

    function drawTop(g, holder, actions, count) {
        allMatchingLink(g, holder, count);
        actions.forEach(function (a) {
            var item = tpl('dg-bulk-action', { button: a.label }), button = slot(item, 'button');
            button.classList.add('btn-' + (a.tone || 'primary'));
            button.addEventListener('click', function () { runBulk(g, a); });
            holder.appendChild(item);
        });
    }

    // ---- the bar under the list: always there, its actions are icons that wait for a chosen row, the rare ones are in a menu

    function iconButton(g, a, count) {
        var item = tpl('dg-bulk-icon', {
            button: { attrs: { title: a.label, 'aria-label': a.label } },
            icon: { attrs: { class: 'bi ' + (a.icon || 'bi-check2') } },
            text: a.icon ? '' : a.label
        });
        var button = slot(item, 'button');
        button.classList.add(a.tone === 'danger' ? 'btn-outline-danger' : 'btn-outline-secondary');
        if (a.icon) button.classList.add('pems-grid__bulk-btn--icon');
        button.disabled = !count;
        button.addEventListener('click', function () { runBulk(g, a); });
        return item;
    }

    function menuOf(g, actions, count) {
        var more = tpl('dg-bulk-more', { label: g.T.more || 'More' });
        if (!count) { more.classList.add('is-disabled'); slot(more, 'toggle').setAttribute('aria-disabled', 'true'); }
        more.addEventListener('toggle', function () { if (!count && more.open) more.open = false; });
        actions.forEach(function (a) {
            var item = tpl('dg-bulk-menu-item', { icon: { attrs: { class: 'bi ' + (a.icon || 'bi-dot') } }, text: a.label }), button = slot(item, 'button');
            if (a.tone === 'danger') button.classList.add('text-danger');
            button.disabled = !count;
            button.addEventListener('click', function () { more.open = false; runBulk(g, a); });
            slot(more, 'menu').appendChild(item);
        });
        return more;
    }

    function drawBottom(g, holder, actions, count) {
        var rare = actions.filter(function (a) { return a.overflow; });
        g.el.bulk.classList.toggle('has-selection', count > 0);
        slot(g.el.bulk, 'clearBtn').hidden = !count;
        actions.forEach(function (a) { if (!a.overflow) holder.appendChild(iconButton(g, a, count)); });
        if (rare.length) holder.appendChild(menuOf(g, rare, count));
        allMatchingLink(g, holder, count);
    }

    function drawBulk(g) {
        var bar = g.el.bulk, count = g.allMatching ? g.total : Object.keys(g.selection).length;
        var actions = g.cfg.bulkActions.filter(function (a) { return fitsPage(a.whenParam); });
        bar.hidden = !g.cfg.selectable || (g.bulkBottom ? !actions.length : !count);
        if (bar.hidden) return;
        var holder = slot(bar, 'bulkActions');
        slot(bar, 'bulkText').textContent = count ? fmt(g.T.selected, count) : g.T.selectRows || 'Select rows to act on them';
        holder.textContent = '';
        (g.bulkBottom ? drawBottom : drawTop)(g, holder, actions, count);
    }

    function setUpBulk(g) {
        g.bulkBottom = g.cfg.bulkPosition === 'bottom';
        if (!g.bulkBottom) return;
        var clear = slot(g.el.bulk, 'clearBtn');
        g.el.bulk.classList.add('pems-grid__bulk--bottom');
        g.shell.appendChild(g.el.bulk);
        clear.textContent = '×';
        Grid.name(clear, g.T.clearSelection || 'Clear');
    }

    Object.assign(Grid, {
        clearSelection: clearSelection, fitsPage: fitsPage, select: setSelected, selectLoaded: selectLoaded, drawBulk: drawBulk, setUpBulk: setUpBulk
    });
})();
