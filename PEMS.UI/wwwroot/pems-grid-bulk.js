// Selection and bulk actions of a data grid (pems-grid.js). An action gets the chosen ids, or, for "all matching", the ids of every row of the query; many
// ids are posted in parts, one after another.
(function () {
    'use strict';

    var Dom = window.PemsDom, tpl = Dom.tpl, slot = Dom.slot, fmt = Dom.fmt;
    var Grid = window.PemsGridParts = window.PemsGridParts || {};

    var IDS_IN_PART = 100, IDS_IN_ADDRESS = 500;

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
        if (!g.allMatching && !Object.keys(g.selection).length) return null;
        var told = [];
        function say(text) { g.el.status.textContent = text; }
        function failed() { say(g.T.error); }
        function finish(text) { if (text && told.indexOf(text) < 0) told.push(text); Grid.reloadAndTell(g, told.join(' ')); }
        /** Posts one part of the ids, then the next; the first refusal stops the rest and its reason stays in the status line. */
        function post(ids, from) {
            var next = Math.min(from + IDS_IN_PART, ids.length);
            if (ids.length > IDS_IN_PART) say(fmt(g.T.showing, Grid.number(from + 1), Grid.number(next), Grid.number(ids.length)));
            return window.PemsFetch.answer(a.url, {
                method: 'POST', body: JSON.stringify({ action: a.key, ids: ids.slice(from, next) }),
                headers: { 'Content-Type': 'application/json', 'Accept': 'application/json' }
            }).then(function (r) {
                return r.json().catch(function () { return {}; }).then(function (body) {
                    body = body || {};
                    if (!r.ok && !from) { say(body.error || g.T.error); return null; }   // nothing is changed: the choice stays
                    if (!r.ok || next >= ids.length) { finish(r.ok ? body.message : body.error || g.T.error); return null; }
                    if (body.message && told.indexOf(body.message) < 0) told.push(body.message);
                    return post(ids, next);
                });
            });
        }
        function send(ids) {
            if (!a.formUrl) return post(ids, 0);
            if (ids.length > IDS_IN_ADDRESS) { say(fmt(g.T.tooMany, Grid.number(IDS_IN_ADDRESS))); return null; }
            location.href = Dom.withQuery(a.formUrl, 'ids=' + ids.map(encodeURIComponent).join(','));
            return null;
        }
        function start() { return (g.allMatching ? Grid.matchingIds(g) : Promise.resolve(Object.keys(g.selection))).then(send).catch(failed); }
        return a.formUrl ? start() : Grid.asked(g, a, start);   // a form asks for itself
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
        var holder = slot(bar, 'bulkActions'), had = Dom.focusIn(bar), unfolded = !!holder.querySelector('details[open]');
        bar.hidden = !g.cfg.selectable || (g.bulkBottom ? !actions.length : !count);
        if (bar.hidden) { if (had) g.el.scroller.focus({ preventScroll: true }); return; }
        slot(bar, 'bulkText').textContent = count ? fmt(g.T.selected, count) : g.T.selectRows || 'Select rows to act on them';
        holder.textContent = '';
        (g.bulkBottom ? drawBottom : drawTop)(g, holder, actions, count);
        if (unfolded && count && holder.querySelector('details')) holder.querySelector('details').open = true;
        if (!had) return;
        Dom.focusAgain(bar, had, { preventScroll: true });
        if (!bar.contains(document.activeElement)) g.el.scroller.focus({ preventScroll: true });
    }

    Object.assign(Grid, {
        clearSelection: clearSelection, fitsPage: fitsPage, select: setSelected, selectLoaded: selectLoaded, runBulk: runBulk, drawBulk: drawBulk
    });
})();
