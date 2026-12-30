// What the view types of pems-views.js share: dates of the two calendars, requests, cards with their marks, groups, and moving an element with a post.
(function () {
    'use strict';

    var Dom = window.PemsDom, tpl = Dom.tpl, text = Dom.text;
    var Views = window.PemsViewParts = window.PemsViewParts || {};

    var DAY = 86400000;
    var LARGEST_PAGE = 500;   // GridRequest.MaxPageSize
    var MOST_ROWS = 5000;     // a view that draws its rows at once reads no more and says so
    var TONES = ['primary', 'accent', 'success', 'danger', 'warning', 'info', 'neutral'];

    // ---- dates: a day is a UTC date, its key is the ISO text

    function iso(d) { return d.toISOString().slice(0, 10); }
    function utc(y, m, d) { return new Date(Date.UTC(y, m, d)); }
    function addDays(d, n) { return new Date(d.getTime() + n * DAY); }
    function daysBetween(a, b) { return Math.round((b - a) / DAY); }
    function dateKey(v) { return text(v).slice(0, 10); }
    function dayOf(key) { return new Date(key + 'T00:00:00Z'); }
    function today() { var n = new Date(); return utc(n.getFullYear(), n.getMonth(), n.getDate()); }

    // the Jalali parts come from the browser's own Persian calendar, the source the date picker and the expression engine are proven against
    var persian = new Intl.DateTimeFormat('en-u-ca-persian-nu-latn', { year: 'numeric', month: 'numeric', day: 'numeric', timeZone: 'UTC' });

    function jparts(d) {
        var o = {};
        persian.formatToParts(d).forEach(function (p) { if (p.type === 'year' || p.type === 'month' || p.type === 'day') o[p.type] = +p.value; });
        return o;
    }

    /** The first day of a Jalali month as a UTC date: start near it, walk back before the month, then forward to its first day. */
    function jFirst(jy, jm) {
        var target = jy * 12 + jm, g = addDays(utc(jy + 621, 2, 21), Math.round((jm - 1) * 30.5)), i, p;
        for (i = 0; i < 70; i++) { p = jparts(g); if (p.year * 12 + p.month >= target) g = addDays(g, -1); else break; }
        for (i = 0; i < 70; i++) { p = jparts(g); if (p.year * 12 + p.month === target && p.day === 1) return g; g = addDays(g, 1); }
        return g;
    }

    /** A formatter of days in a calendar (jalali or gregorian) and the language of the view. */
    function formatter(v, calendar, parts) {
        var locale = calendar === 'jalali' ? 'fa-u-ca-persian-nu-latn' : (v.cfg.locale === 'fa' ? 'fa' : 'en') + '-u-ca-gregory-nu-latn';
        return new Intl.DateTimeFormat(locale, Object.assign({ timeZone: 'UTC' }, parts));
    }

    // ---- the status line and the requests

    /** Shows a message; without one the line tells when rows are missing. */
    function sayView(v, message) { v.el.status.textContent = message || v.missing || ''; }

    function readPage(v, query) { return Dom.getJson(Dom.withQuery(v.cfg.url, new URLSearchParams(query).toString())); }

    /** Reads page after page until the total or MOST_ROWS, or until the view shows something else. */
    function readAll(v, query, isCurrent) {
        var rows = [];
        function next(page) {
            return readPage(v, Object.assign({ page: String(page), pageSize: String(LARGEST_PAGE) }, query)).then(function (data) {
                var items = data.items || [];
                rows = rows.concat(items);
                return isCurrent() && items.length && rows.length < Math.min(data.total, MOST_ROWS) ? next(page + 1) : { items: rows, total: data.total };
            });
        }
        return next(1);
    }

    /** Reads rows and gives them to draw; the answer of an older request, or of a view that shows something else by now, is dropped. */
    function loadRows(v, query, draw, before, read) {
        var mine = ++v.generation;
        function isCurrent() { return mine === v.generation; }
        sayView(v, v.T.loading);
        Promise.resolve(before).then(function () { return (read || readPage)(v, query, isCurrent); })
            .then(function (data) { if (isCurrent()) draw(data.items || [], data.total); })
            .catch(function () { if (isCurrent()) sayView(v, v.T.error); });
    }

    /** As loadRows, with the rows of all pages: for a view that draws its rows at once. */
    function loadAll(v, query, draw, before) {
        loadRows(v, query, function (items, total) {
            v.missing = total > items.length ? Dom.fmt(v.T.limited, items.length, total) : '';
            draw(items);
        }, before, readAll);
    }

    // ---- a row

    function itemId(v, item) { return text(item[v.F.id || 'id']); }
    function fieldText(v, item, name) { return v.F[name] ? text(item[v.F[name]]) : ''; }
    function textList(value) { return (Array.isArray(value) ? value : text(value).split(',')).map(function (x) { return String(x).trim(); }).filter(Boolean); }

    /** The address of a row on a link; without one it is no link. */
    function setLink(v, a, item) {
        if (v.cfg.itemUrl) a.setAttribute('href', v.cfg.itemUrl.split('{id}').join(encodeURIComponent(itemId(v, item))));
        else a.removeAttribute('href');
    }

    /** The values of the row a move posts besides its id. */
    function keepMoveFields(v, el, item) {
        var names = v.cfg.moveFields || [], values = {};
        if (!names.length) return;
        names.forEach(function (k) { values[k] = item[k]; });
        el.setAttribute('data-move', JSON.stringify(values));
    }

    function knownTone(tone) { return TONES.indexOf(tone) >= 0 ? tone : 'neutral'; }

    /** The flags of a row the definition knows (late, in conflict). */
    function flagsOf(v, item) {
        var names = v.F.flags ? textList(item[v.F.flags]) : [];
        return names.map(function (n) { return (v.cfg.flags || []).filter(function (f) { return f.value === n; })[0]; }).filter(Boolean);
    }

    function markFlags(v, el, item, into) {
        var flags = flagsOf(v, item);
        if (flags.length) el.classList.add('is-flagged', 'is-' + knownTone(flags[0].tone));
        flags.forEach(function (f) {
            var mark = tpl('dv-flag', { flag: f.label });
            mark.classList.add('is-' + knownTone(f.tone));
            into.appendChild(mark);
        });
    }

    function cardFor(v, item) {
        var image = fieldText(v, item, 'image'), subtitle = v.F.subtitle ? item[v.F.subtitle] : null;
        var card = tpl('dv-card', {
            title: fieldText(v, item, 'title'), badge: fieldText(v, item, 'badge') || null,
            subtitle: subtitle === null || subtitle === undefined ? null : String(subtitle),
            image: image ? { attrs: { src: image } } : null
        });
        Dom.markBadge(Dom.slot(card, 'badge'));
        setLink(v, card, item);
        card.setAttribute('data-id', itemId(v, item));
        if (v.cfg.allowedField) card.setAttribute('data-allowed', textList(item[v.cfg.allowedField]).join(','));
        keepMoveFields(v, card, item);
        markFlags(v, card, item, card.querySelector('.pems-view__card-body'));
        return card;
    }

    // ---- groups: the columns of a board, the lanes of a week

    /** The groups of the view, read once from groupsUrl when it has one. */
    function loadGroups(v) {
        if (v.cfg.groupsUrl && !v.groups) v.groups = Dom.getJson(Dom.withQuery(v.cfg.groupsUrl, 'page=1&pageSize=200')).then(function (d) {
            v.cfg.groups = (d.items || []).map(function (g) { return { value: String(g.value), label: String(g.label), tone: g.tone || 'neutral' }; });
        });
        return v.groups;
    }

    /** Every group with its rows; rows of no known group come last, as "uncategorized". */
    function grouped(v, items, groups) {
        var known = groups.map(function (g) { return { value: g.value, label: g.label, tone: g.tone || 'neutral', items: [] }; });
        var rest = { value: '', label: v.T.uncategorized, tone: 'neutral', items: [] };
        items.forEach(function (item) {
            var name = fieldText(v, item, 'group');
            (known.filter(function (g) { return g.value === name; })[0] || rest).items.push(item);
        });
        return rest.items.length ? known.concat(rest) : known;
    }

    // ---- moving: by dragging, or with Alt and the arrows; the element moves at once and goes back when the server refuses

    /** Puts an element in another list and posts the move. done(ok) hears how it ended. */
    function moveCard(v, el, target, body, done) {
        var from = el.parentNode;
        target.appendChild(el);
        Dom.postJson(v.cfg.moveUrl, body)
            .then(function () { if (done) done(true); })
            .catch(function () { from.appendChild(el); sayView(v, v.T.error); if (done) done(false); });
    }

    function draggable(v, el, dragged) {
        el.setAttribute('draggable', 'true');
        el.addEventListener('dragstart', function (e) { e.dataTransfer.setData('text/plain', el.getAttribute('data-id')); v.dragged = dragged; });
        el.addEventListener('dragend', function () { v.dragged = null; });
    }

    function droppable(v, el, drop) {
        el.addEventListener('dragover', function (e) { if (v.dragged) { e.preventDefault(); el.classList.add('is-over'); } });
        el.addEventListener('dragleave', function () { el.classList.remove('is-over'); });
        el.addEventListener('drop', function (e) {
            e.preventDefault();
            el.classList.remove('is-over');
            if (v.dragged) drop(v.dragged);
        });
    }

    /** Alt with an arrow on a focused element: run(step) gets -1 or 1, for left and right in the reading direction. */
    function arrows(v, el, keys, run) {
        el.addEventListener('keydown', function (e) {
            if (!e.altKey || !(e.key in keys)) return;
            e.preventDefault();
            var sideways = e.key === 'ArrowLeft' || e.key === 'ArrowRight';
            run(sideways && Dom.isRtl(v.root) ? -keys[e.key] : keys[e.key], e);
        });
    }

    Object.assign(Views, {
        iso: iso, utc: utc, addDays: addDays, daysBetween: daysBetween, dateKey: dateKey, dayOf: dayOf, today: today, jparts: jparts, jFirst:
        jFirst, formatter: formatter, say: sayView, load: loadRows, loadAll: loadAll, idOf: itemId, field: fieldText, setLink: setLink, keepMoveFields:
        keepMoveFields, toneOf: knownTone, flagsOf: flagsOf, markFlags: markFlags, cardFor: cardFor, loadGroups: loadGroups, grouped: grouped, move: moveCard, draggable:
        draggable, droppable: droppable, arrows: arrows
    });
})();
