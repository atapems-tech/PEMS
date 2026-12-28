// The views of pems-views.js that show cards: "cards" and "timeline" (one page after the other), "kanban" (a column per group) and "tree" (nested rows).
(function () {
    'use strict';

    var Dom = window.PemsDom, tpl = Dom.tpl, slot = Dom.slot;
    var Views = window.PemsViewParts = window.PemsViewParts || {};

    var BOARD_LIMIT = 500;

    /** Reads page after page with a "more" button; add gets the rows of each page. */
    function paged(v, holder, sort, add) {
        var page = 1, more = null;
        function nextPage() {
            var query = { page: String(page), pageSize: String(v.cfg.pageSize) };
            if (sort) query.sort = sort;
            Views.load(v, query, function (items, total) {
                if (page === 1) v.el.body.appendChild(holder);
                if (more) more.remove();
                add(items);
                Views.say(v, total === 0 ? v.T.empty : '');
                if (page * v.cfg.pageSize >= total) return;
                more = tpl('dv-more', { button: v.T.more });
                slot(more, 'button').addEventListener('click', function () { page++; nextPage(); });
                v.el.body.appendChild(more);
            });
        }
        v.el.body.textContent = '';
        nextPage();
    }

    function showCards(v) {
        var box = tpl('dv-cards');
        paged(v, box, null, function (items) { items.forEach(function (item) { box.appendChild(Views.cardFor(v, item)); }); });
    }

    // ---- timeline: rows by date, grouped by day. A card moved to another day posts { id, start, end }; the end keeps the length of the row when it has one

    function moveToDay(v, card, item, day) {
        var F = v.F, key = day.getAttribute('data-date'), old = Views.dateKey(item[F.date]);
        if (!key || key === old || card.parentNode === slot(day, 'list')) return;
        var length = F.end && item[F.end] ? Views.daysBetween(Views.dayOf(old), Views.dayOf(Views.dateKey(item[F.end]))) : 0;
        var end = F.end ? Views.iso(Views.addDays(Views.dayOf(key), length > 0 ? length : 0)) : key;
        Views.move(v, card, slot(day, 'list'), { id: Views.idOf(v, item), start: key, end: end }, function (ok) {
            if (!ok) return;
            item[F.date] = key;
            if (F.end) item[F.end] = end;
            Views.say(v, '');
        });
    }

    function showTimeline(v) {
        var box = tpl('dv-timeline'), days = {}, moves = v.cfg.moveUrl && v.F.date;
        var name = Views.formatter(v, 'gregorian', { weekday: 'long', year: 'numeric', month: 'long', day: 'numeric' });
        function dayFor(key) {
            var day = tpl('dv-tl-day', { date: key ? name.format(Views.dayOf(key)) : v.T.uncategorized });
            if (key) day.setAttribute('data-date', key);
            if (key && moves) {
                day.setAttribute('data-wired', '');
                Views.droppable(v, day, function (d) { moveToDay(v, d.card, d.item, day); });
            }
            box.appendChild(day);
            return day;
        }
        paged(v, box, v.F.date, function (items) {
            items.forEach(function (item) {
                var key = Views.dateKey(Views.field(v, item, 'date')), card = Views.cardFor(v, item);
                days[key] = days[key] || dayFor(key);
                slot(days[key], 'list').appendChild(card);
                if (!moves) return;
                Views.draggable(v, card, { card: card, item: item });
                Views.arrows(v, card, { ArrowUp: -1, ArrowDown: 1 }, function (step) {
                    var at = card.closest('.pems-view__tl-day'), next = step > 0 ? at.nextElementSibling : at.previousElementSibling;
                    if (next) { moveToDay(v, card, item, next); card.focus(); }
                });
            });
        });
    }

    // ---- kanban: a card moved to another column posts its move fields, { id, to }

    function count(board) {
        board.querySelectorAll('.pems-view__col').forEach(function (c) { slot(c, 'count').textContent = String(slot(c, 'list').children.length); });
    }

    function moveToColumn(v, card, column) {
        var target = slot(column, 'list'), to = column.getAttribute('data-value'), allowed = card.getAttribute('data-allowed');
        if (card.parentNode === target) return;
        if (allowed !== null && allowed.split(',').indexOf(to) < 0) { Views.say(v, v.T.invalidMove || v.T.error); return; }
        var board = column.closest('.pems-view__board'), values = JSON.parse(card.getAttribute('data-move') || '{}');
        Views.move(v, card, target, Object.assign(values, { id: card.getAttribute('data-id'), to: to }), function () { count(board); });
        count(board);
    }

    function wireCard(v, card) {
        Views.draggable(v, card, card);
        if (card.getAttribute('data-allowed') === '') card.setAttribute('draggable', 'false');
        card.addEventListener('dragstart', function () { card.classList.add('is-dragging'); });
        card.addEventListener('dragend', function () { card.classList.remove('is-dragging'); });
        Views.arrows(v, card, { ArrowLeft: -1, ArrowRight: 1 }, function (step) {
            var columns = Array.prototype.slice.call(card.closest('.pems-view__board').querySelectorAll('.pems-view__col'));
            var next = columns[columns.indexOf(card.closest('.pems-view__col')) + step];
            if (next) { moveToColumn(v, card, next); card.focus(); }
        });
    }

    function showBoard(v) {
        v.el.body.textContent = '';
        Views.load(v, { page: '1', pageSize: String(BOARD_LIMIT) }, function (items) {
            var board = tpl('dv-board');
            Views.grouped(v, items, v.cfg.groups || []).forEach(function (g) {
                var column = tpl('dv-col', { label: g.label, count: '0' });
                column.setAttribute('data-value', g.value);
                column.classList.add('is-' + g.tone);
                if (v.cfg.moveUrl) Views.droppable(v, column, function (card) { moveToColumn(v, card, column); });
                g.items.forEach(function (item) {
                    var card = Views.cardFor(v, item);
                    if (v.cfg.moveUrl) wireCard(v, card);
                    slot(column, 'list').appendChild(card);
                });
                board.appendChild(column);
            });
            count(board);
            v.el.body.appendChild(board);
            Views.say(v, items.length ? '' : v.T.empty);
        }, Views.loadGroups(v));
    }

    // ---- tree: rows nested by the parent field; a node with children has a toggle and is closed below the first level

    function treeNode(v, item, children, level) {
        var li = tpl('dv-tree-node'), title = slot(li, 'title'), toggle = slot(li, 'toggle'), badge = slot(li, 'badge'), box = slot(li, 'children');
        function openCard(on) {
            box.hidden = !on;
            li.setAttribute('aria-expanded', on ? 'true' : 'false');
            toggle.textContent = on ? v.T.collapse : v.T.expand;
            toggle.setAttribute('aria-label', toggle.textContent);
        }
        title.textContent = Views.field(v, item, 'title');
        if (v.cfg.itemUrl) Views.setLink(v, title, item);
        badge.textContent = Views.field(v, item, 'badge');
        badge.hidden = !badge.textContent;
        Dom.markBadge(badge);
        li.setAttribute('aria-level', String(level));
        children.forEach(function (c) { box.appendChild(c); });
        toggle.hidden = box.hidden = !children.length;
        if (!children.length) return li;
        toggle.addEventListener('click', function () { openCard(box.hidden); });
        openCard(level < 2);
        return li;
    }

    function showCardTree(v) {
        v.el.body.textContent = '';
        Views.load(v, { page: '1', pageSize: String(BOARD_LIMIT) }, function (items) {
            var ids = items.map(function (item) { return Views.idOf(v, item); }), childrenOf = {}, roots = [], seen = {}, tree = tpl('dv-tree');
            items.forEach(function (item, i) {
                var parent = Views.field(v, item, 'parent');
                if (!parent || parent === ids[i] || ids.indexOf(parent) < 0) roots.push(item);
                else (childrenOf[parent] = childrenOf[parent] || []).push(item);
            });
            function node(item, level) {
                var id = Views.idOf(v, item);
                if (seen[id]) return null;   // a cycle in the data is cut, never followed twice
                seen[id] = true;
                return treeNode(v, item, (childrenOf[id] || []).map(function (c) { return node(c, level + 1); }).filter(Boolean), level);
            }
            if (!items.length) { Views.say(v, v.T.empty); return; }
            roots.map(function (item) { return node(item, 1); }).filter(Boolean).forEach(function (n) { tree.appendChild(n); });
            v.el.body.appendChild(tree);
            Views.say(v, '');
        });
    }

    Object.assign(Views, { showCards: showCards, showTimeline: showTimeline, showBoard: showBoard, showTree: showCardTree, BOARD_LIMIT: BOARD_LIMIT });
})();
