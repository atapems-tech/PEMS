// The view "gantt" of pems-views.js: a bar per row from its start to its end date on a shared scale of days. A bar is dragged to move it and by an edge to
// resize it; Alt+arrows move it by a day and Alt+Shift+arrows resize it. Every change posts { id, start, end } to cfg.moveUrl; a refused one puts the bar back.
(function () {
    'use strict';

    var Dom = window.PemsDom, tpl = Dom.tpl, slot = Dom.slot;
    var Views = window.PemsViewParts = window.PemsViewParts || {};

    var MAX_DAYS = 366;

    /** The rows with a start date and the days they cover: { rows: [{ item, from, span }], first, days }. */
    function scaleOf(v, items) {
        var rows = items.map(function (item) {
            var from = Views.dateKey(item[v.F.date]), start = Views.dayOf(from), end = Views.dayOf(Views.dateKey(Views.field(v, item, 'end')) || from);
            return { item: item, start: start, end: end < start ? start : end };
        }).filter(function (r) { return !isNaN(r.start) && !isNaN(r.end); });
        var first = new Date(Math.min.apply(null, rows.map(function (r) { return +r.start; })));
        var last = new Date(Math.max.apply(null, rows.map(function (r) { return +r.end; })));
        var days = Math.min(MAX_DAYS, Views.daysBetween(first, last) + 1);
        rows.forEach(function (r) {
            r.from = Views.daysBetween(first, r.start);
            r.span = Math.min(days - r.from, Views.daysBetween(r.start, r.end) + 1);
        });
        return { rows: rows.filter(function (r) { return r.from < days; }), first: first, days: days };
    }

    function placeBar(el, scale, from, span) {
        el.style.setProperty('--from', String(from / scale.days * 100));
        if (span !== undefined) el.style.setProperty('--span', String(span / scale.days * 100));
    }

    function drawTicks(v, box, scale) {
        var name = Views.formatter(v, v.calendar, { month: 'short', day: 'numeric' }), step = Math.max(1, Math.ceil(scale.days / 8));
        for (var d = 0; d < scale.days; d += step) {
            var tick = tpl('dv-gantt-tick', { tick: name.format(Views.addDays(scale.first, d)) });
            placeBar(tick, scale, d);
            box.appendChild(tick);
        }
    }

    function titleOf(v, item) {
        var end = Views.dateKey(Views.field(v, item, 'end')), name = Views.formatter(v, v.calendar, { day: 'numeric', month: 'short', year: 'numeric' });
        function written(key) { return name.format(Views.dayOf(key)); }
        return Views.field(v, item, 'title') + ' (' + written(Views.dateKey(item[v.F.date])) + (end ? ' - ' + written(end) : '') + ')';
    }

    // ---- changing a bar

    function paint(b) { placeBar(b.bar, b.scale, b.row.from, b.row.span); }

    /** The bar as it was, moved by some days, or with one edge moved; it stays inside the scale and keeps at least one day. */
    function movedSpan(mode, days, was, delta) {
        var last = was.from + was.span;
        if (mode === 'move') return { from: Math.max(0, Math.min(days - was.span, was.from + delta)), span: was.span };
        if (mode === 'end') return { from: was.from, span: Math.max(1, Math.min(days - was.from, was.span + delta)) };
        var from = Math.max(0, Math.min(last - 1, was.from + delta));
        return { from: from, span: last - from };
    }

    function applyDrag(b, mode, was, delta) { Object.assign(b.row, movedSpan(mode, b.scale.days, was, delta)); paint(b); }

    function now(b) { return { from: b.row.from, span: b.row.span }; }

    function saveSpan(b, was) {
        var v = b.v, r = b.row, F = v.F;
        if (was.from === r.from && was.span === r.span) return;
        var start = Views.iso(Views.addDays(b.scale.first, r.from)), end = Views.iso(Views.addDays(b.scale.first, r.from + r.span - 1));
        Dom.postJson(v.cfg.moveUrl, { id: Views.idOf(v, r.item), start: start, end: end }).then(function () {
            r.item[F.date] = start;
            if (F.end) r.item[F.end] = end;
            b.bar.setAttribute('title', titleOf(v, r.item));
            Views.say(v, '');
        }).catch(function () { Object.assign(r, was); paint(b); Views.say(v, v.T.error); });
    }

    function wirePointer(b, track) {
        var drag = null, moved = false;   // moved: the click that ends a drag opens nothing
        b.bar.addEventListener('pointerdown', function (e) {
            if (e.button !== 0) return;
            var edge = e.target.closest('[data-edge]'), width = track.getBoundingClientRect().width;
            drag = { mode: edge ? edge.getAttribute('data-edge') : 'move', x: e.clientX, was: now(b), day: width / b.scale.days };
            moved = false;
            try { b.bar.setPointerCapture(e.pointerId); } catch (x) { /* no capture: the move still works inside the bar */ }
            e.preventDefault();
        });
        b.bar.addEventListener('pointermove', function (e) {
            if (!drag || !drag.day) return;
            var delta = Math.round((Dom.isRtl(b.v.root) ? drag.x - e.clientX : e.clientX - drag.x) / drag.day);
            if (!delta && !moved) return;
            moved = true;
            applyDrag(b, drag.mode, drag.was, delta);
        });
        b.bar.addEventListener('pointerup', function () {
            if (drag && moved) saveSpan(b, drag.was);
            drag = null;
        });
        b.bar.addEventListener('pointercancel', function () {
            if (!drag) return;
            applyDrag(b, 'move', drag.was, 0);
            drag = null;
            moved = false;
        });
        b.bar.addEventListener('click', function (e) { if (moved) { e.preventDefault(); moved = false; } });
    }

    function wireBar(v, scale, row, bar, track) {
        var b = { v: v, scale: scale, row: row, bar: bar };
        bar.setAttribute('data-id', Views.idOf(v, row.item));
        bar.setAttribute('aria-keyshortcuts', 'Alt+ArrowLeft Alt+ArrowRight Alt+Shift+ArrowLeft Alt+Shift+ArrowRight');
        ['start', 'end'].forEach(function (edge) {
            var handle = tpl('dv-gantt-handle');
            handle.setAttribute('data-edge', edge);
            bar.appendChild(handle);
        });
        wirePointer(b, track);
        Views.arrows(v, bar, { ArrowLeft: -1, ArrowRight: 1 }, function (step, e) {
            var was = now(b);
            applyDrag(b, e.shiftKey ? 'end' : 'move', was, step);
            saveSpan(b, was);
        });
    }

    function ganttRow(v, scale, r) {
        var row = tpl('dv-gantt-row'), label = slot(row, 'label'), bar = slot(row, 'bar');
        label.textContent = Views.field(v, r.item, 'title');
        if (v.cfg.itemUrl) { Views.setLink(v, label, r.item); Views.setLink(v, bar, r.item); }
        placeBar(bar, scale, r.from, r.span);
        bar.setAttribute('title', titleOf(v, r.item));
        if (v.cfg.moveUrl) wireBar(v, scale, r, bar, slot(row, 'track'));
        return row;
    }

    function showGantt(v) {
        v.el.body.textContent = '';
        Views.loadAll(v, v.F.date ? { sort: v.F.date } : {}, function (items) {
            var scale = scaleOf(v, items), box = tpl('dv-gantt');
            if (!scale.rows.length) { Views.say(v, v.T.empty); return; }
            drawTicks(v, slot(box, 'scale'), scale);
            scale.rows.forEach(function (r) { slot(box, 'rows').appendChild(ganttRow(v, scale, r)); });
            v.el.body.appendChild(box);
            Views.say(v, '');
        });
    }

    Object.assign(Views, { showGantt: showGantt, scaleOf: scaleOf, changed: movedSpan });
})();
