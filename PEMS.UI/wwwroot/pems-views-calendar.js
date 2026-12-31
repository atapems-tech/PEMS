// The view "calendar" of pems-views.js: a month, a week or a day of the Jalali or the Gregorian calendar (switchable), the first day of the week from the
// config. With cfg.lanes a week or a day shows the groups as lanes across the days. An item moved to another day posts { id, date } to cfg.moveUrl, and in
// lanes its lane.
(function () {
    'use strict';

    var Dom = window.PemsDom, tpl = Dom.tpl, slot = Dom.slot;
    var Views = window.PemsViewParts = window.PemsViewParts || {};

    var MAX_PER_DAY = 3;

    // ---- the days in view

    function dayNumber(v, d) { return v.calendar === 'jalali' ? Views.jparts(d).day : d.getUTCDate(); }

    /** The first day of the month that is n months after the one of the anchor. */
    function monthStart(v, n) {
        if (v.calendar !== 'jalali') return Views.utc(v.anchor.getUTCFullYear(), v.anchor.getUTCMonth() + n, 1);
        var p = Views.jparts(v.anchor), month = p.year * 12 + p.month - 1 + n;
        return Views.jFirst(Math.floor(month / 12), (month % 12) + 1);
    }

    function weekStart(v, d) { return Views.addDays(d, -((d.getUTCDay() - v.cfg.weekStart + 7) % 7)); }

    /** What the calendar shows around its anchor: { start, days, title, within: is a day part of it }. */
    function rangeOf(v) {
        function always() { return true; }
        if (v.span === 'month') {
            var first = monthStart(v, 0), next = monthStart(v, 1);
            return {
                start: weekStart(v, first), days: 42, title: Views.formatter(v, v.calendar, { month: 'long', year: 'numeric' }).format(first),
                within: function (d) { return d >= first && d < next; }
            };
        }
        if (v.span === 'day') {
            var name = Views.formatter(v, v.calendar, { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' });
            return { start: v.anchor, days: 1, title: name.format(v.anchor), within: always };
        }
        var start = weekStart(v, v.anchor), date = Views.formatter(v, v.calendar, { day: 'numeric', month: 'short', year: 'numeric' });
        return { start: start, days: 7, title: date.format(start) + ' – ' + date.format(Views.addDays(start, 6)), within: always };
    }

    function daysOf(range, count) {
        var days = [];
        for (var i = 0; i < count; i++) days.push(Views.addDays(range.start, i));
        return days;
    }

    // ---- an item on its day

    function moveToCell(v, chip, cell) {
        var target = slot(cell, 'items'), lane = cell.getAttribute('data-lane');
        if (chip.parentNode === target) return;
        var body = { id: chip.getAttribute('data-id'), date: cell.getAttribute('data-date') };
        if (lane !== null) body = Object.assign(JSON.parse(chip.getAttribute('data-move') || '{}'), body, { to: lane });
        Views.move(v, chip, target, body);
    }

    /** The cell some days away; in lanes a step of a week (up and down) is the same day of the next lane. */
    function cellAway(v, cell, step) {
        var date = cell.getAttribute('data-date'), row = cell.closest('.pems-view__lane-row');
        if (row && Math.abs(step) > 1) {
            var rows = Array.prototype.slice.call(v.root.querySelectorAll('.pems-view__lane-row[data-lane]'));
            row = rows[rows.indexOf(row) + (step > 0 ? 1 : -1)];
        } else date = Views.iso(Views.addDays(Views.dayOf(date), step));
        var scope = cell.hasAttribute('data-lane') ? row : v.root;
        return scope ? scope.querySelector('[data-date="' + date + '"]') : null;
    }

    function chipFor(v, item) {
        var chip = tpl('dv-chip', { chip: Views.field(v, item, 'title') });
        if (v.cfg.moveUrl) {
            chip.setAttribute('data-id', Views.idOf(v, item));
            Views.draggable(v, chip, chip);
            Views.arrows(v, chip, { ArrowLeft: -1, ArrowRight: 1, ArrowUp: -7, ArrowDown: 7 }, function (step) {
                var next = cellAway(v, chip.closest('[data-date]'), step);
                if (next) { moveToCell(v, chip, next); chip.focus(); }
            });
        }
        Views.setLink(v, chip, item);
        chip.setAttribute('title', chip.textContent);
        if (v.cfg.lanes) Views.keepMoveFields(v, chip, item);
        Views.markFlags(v, chip, item, chip);
        return chip;
    }

    /** How many items of a day have each flag that asks to be counted; null when none has. */
    function dayCounts(v, items) {
        var box = tpl('dv-day-counts');
        (v.cfg.flags || []).forEach(function (f) {
            var n = f.dayCount ? items.filter(function (item) { return Views.flagsOf(v, item).indexOf(f) >= 0; }).length : 0;
            if (!n) return;
            var count = tpl('dv-day-count', { count: Dom.fmt(f.dayCount, n) });
            count.classList.add('pems-badge--' + Views.toneOf(f.tone));
            box.appendChild(count);
        });
        return box.childElementCount ? box : null;
    }

    function dayCell(v, day, number) {
        var cell = tpl('dv-cal-day', { num: number }), key = Views.iso(day);
        cell.setAttribute('data-date', key);
        cell.classList.toggle('is-today', key === Views.iso(Views.today()));
        if (v.cfg.moveUrl) Views.droppable(v, cell, function (chip) { moveToCell(v, chip, cell); });
        return cell;
    }

    // ---- the grid of days

    /** Fills a day; a day of a month shows a few items and a button for the rest, a week or a day has room for all. */
    function fillDay(v, cell, items) {
        var list = slot(cell, 'items'), room = v.span === 'month' ? MAX_PER_DAY : items.length, counts = dayCounts(v, items), rest = items.slice(room);
        function addChip(item) { list.appendChild(chipFor(v, item)); }
        if (counts) cell.insertBefore(counts, list);
        items.slice(0, room).forEach(addChip);
        if (!rest.length) return;
        var more = tpl('dv-more-items', { button: Dom.fmt(v.T.moreItems, rest.length) });
        slot(more, 'button').addEventListener('click', function () { more.remove(); rest.forEach(addChip); });
        list.appendChild(more);
    }

    function calendarBox(v, range, items, byDay) {
        var box = tpl('dv-cal'), name = Views.formatter(v, v.calendar, { weekday: 'short' });
        box.setAttribute('data-span', v.span);
        daysOf(range, Math.min(7, range.days)).forEach(function (d) { slot(box, 'weekdays').appendChild(tpl('dv-cal-wd', { text: name.format(d) })); });
        daysOf(range, range.days).forEach(function (d) {
            var cell = dayCell(v, d, Dom.number(dayNumber(v, d)));
            cell.classList.toggle('is-other', !range.within(d));
            fillDay(v, cell, byDay[Views.iso(d)] || []);
            slot(box, 'grid').appendChild(cell);
        });
        return box;
    }

    // ---- lanes: the groups across the days; without groups in the definition their names come from the rows

    function laneRow(first, value) {
        var row = tpl('dv-lane-row');
        if (value !== undefined) row.setAttribute('data-lane', value);
        row.appendChild(first);
        return row;
    }

    function groupsIn(v, items) {
        var names = items.map(function (item) { return Views.field(v, item, 'group'); });
        return names.filter(function (n, i) { return n && names.indexOf(n) === i; }).map(function (n) { return { value: n, label: n }; });
    }

    function lanesOf(v, range, items, byDay) {
        var box = tpl('dv-lanes'), days = daysOf(range, range.days), name = Views.formatter(v, v.calendar, { weekday: 'short', day: 'numeric' });
        var head = laneRow(tpl('dv-lane-head', { label: '' })), groups = v.cfg.groups && v.cfg.groups.length ? v.cfg.groups : groupsIn(v, items);
        box.setAttribute('data-span', v.span);
        box.style.setProperty('--pems-lane-days', String(range.days));
        days.forEach(function (d) {
            var key = Views.iso(d), title = tpl('dv-cal-wd', { text: name.format(d) }), counts = dayCounts(v, byDay[key] || []);
            title.classList.toggle('is-today', key === Views.iso(Views.today()));
            if (counts) title.appendChild(counts);
            head.appendChild(title);
        });
        box.appendChild(head);
        Views.grouped(v, items, groups).forEach(function (lane) {
            var label = tpl('dv-lane-head', { label: lane.label }), row = laneRow(label, lane.value);
            label.classList.add('is-' + Views.toneOf(lane.tone));
            days.forEach(function (d) {
                var cell = dayCell(v, d, ''), key = Views.iso(d);
                cell.setAttribute('data-lane', lane.value);
                lane.items.forEach(function (item) { if (Views.dateKey(item[v.F.date]) === key) slot(cell, 'items').appendChild(chipFor(v, item)); });
                row.appendChild(cell);
            });
            box.appendChild(row);
        });
        return box;
    }

    function showCalendar(v) {
        var range = rangeOf(v), query = {}, laned = v.cfg.lanes && v.F.group && v.span !== 'month';
        query['f.' + v.F.date] = 'range:' + Views.iso(range.start) + '..' + Views.iso(Views.addDays(range.start, range.days - 1));   // the last day counts whole
        v.el.title.textContent = range.title;
        Views.loadAll(v, query, function (items) {
            var byDay = {};
            items.forEach(function (item) { var key = Views.dateKey(item[v.F.date]); (byDay[key] = byDay[key] || []).push(item); });
            var box = (laned ? lanesOf : calendarBox)(v, range, items, byDay);
            v.el.body.textContent = '';
            v.el.body.appendChild(box);
            Views.say(v, items.length ? '' : v.T.empty);
        }, laned ? Views.loadGroups(v) : null);
    }

    /** The next or the previous month, week or day. */
    function shift(v, n) {
        v.anchor = v.span === 'month' ? monthStart(v, n) : Views.addDays(v.anchor, n * (v.span === 'week' ? 7 : 1));
        showCalendar(v);
    }

    Object.assign(Views, { showCalendar: showCalendar, shift: shift, rangeOf: rangeOf });
})();
