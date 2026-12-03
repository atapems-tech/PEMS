// PEMS.UI view types (SCRUM-55, #33): cards, kanban, calendar (Jalali and Gregorian) and timeline. <div data-pems-view data-config="{...}"> is written by <pems-data-view>; the rows come from the
// same endpoint as the data grid (GET ?page&pageSize&sort&q&f.col=op:value -> { items, total }), and the view is configured by the field names of the entity (title, date, group).
// Calendar: the month grid of the Jalali or the Gregorian calendar (switchable), the first day of the week from the config; Jalali parts come from the browser Intl persian calendar, the
// same source the date picker and the expression engine are proven against. Kanban: dragging a card (or Alt+Left/Right on a focused card) posts { id, to } to cfg.moveUrl.
// All markup is a registered script template (dv-*); this file only fills it. Logical properties only, so the same views work right-to-left.
// SCRUM-890 (F-h): flags of a row (fields.flags, cfg.flags) are marks on cards and chips and per-day counts; cfg.lanes shows the week or day calendar as lanes (fields.group) x days.
(function () {
    'use strict';

    var DAY = 86400000;
    var MAX_PER_DAY = 3;
    var BOARD_LIMIT = 500;
    var MAX_DAYS = 366;

    function tpl(name, values) { return window.PemsTemplate.fill(window.PemsTemplate.clone(name), values || {}); }
    function slot(el, name) { return el.matches('[data-slot="' + name + '"]') ? el : el.querySelector('[data-slot="' + name + '"]'); }
    function fmt(text, n) { return String(text || '').split('{0}').join(String(n)); }
    function token() { var el = document.querySelector('input[name="__RequestVerificationToken"]'); return el ? el.value : ''; }
    function iso(d) { return d.toISOString().slice(0, 10); }
    function addDays(d, n) { return new Date(d.getTime() + n * DAY); }
    function utc(y, m, d) { return new Date(Date.UTC(y, m, d)); }
    function dateKey(v) { return v == null ? '' : String(v).slice(0, 10); }

    // ---- the two calendars (Jalali parts from Intl, the Gregorian ones from the date itself)
    var persian = typeof Intl !== 'undefined' ? new Intl.DateTimeFormat('en-u-ca-persian-nu-latn', { year: 'numeric', month: 'numeric', day: 'numeric', timeZone: 'UTC' }) : null;
    function jparts(d) {
        var o = {};
        persian.formatToParts(d).forEach(function (p) { if (p.type === 'year' || p.type === 'month' || p.type === 'day') o[p.type] = +p.value; });
        return o;
    }
    // the first day of a Jalali month as a UTC date: start near it, walk back before the month, then forward to its first day
    function jFirst(jy, jm) {
        var target = jy * 12 + jm, g = addDays(utc(jy + 621, 2, 21), Math.round((jm - 1) * 30.5)), i, p;
        for (i = 0; i < 70; i++) { p = jparts(g); if (p.year * 12 + p.month >= target) g = addDays(g, -1); else break; }
        for (i = 0; i < 70; i++) { p = jparts(g); if (p.year * 12 + p.month === target && p.day === 1) return g; g = addDays(g, 1); }
        return g;
    }
    function system(cfg, sys) { return sys === 'jalali' ? 'fa-u-ca-persian-nu-latn' : (cfg.locale === 'fa' ? 'fa-u-ca-gregory-nu-latn' : 'en-u-ca-gregory-nu-latn'); }

    function init(root) {
        if (root.getAttribute('data-pems-view-ready') !== null) return;
        root.setAttribute('data-pems-view-ready', '');
        var cfg = JSON.parse(root.getAttribute('data-config'));
        var T = cfg.texts, F = cfg.fields;
        var shell = tpl('dv-root', { prev: T.previous, today: T.today, next: T.next, jalali: T.jalali, gregorian: T.gregorian });
        root.appendChild(shell);
        var body = slot(shell, 'body'), statusEl = slot(shell, 'status'), titleEl = slot(shell, 'title');
        body.style.maxBlockSize = cfg.height + 'px';
        var isCal = cfg.view === 'calendar';
        if (!isCal) { slot(shell, 'toolbar').hidden = true; }
        var generation = 0;
        var sys = cfg.calendar === 'jalali' ? 'jalali' : 'gregorian';
        var anchor = new Date();                       // the month shown (UTC date); the week or the day shown for span week or day
        var calSpan = cfg.span === 'week' || cfg.span === 'day' ? cfg.span : 'month';   // SCRUM-927: the baseline Day / Week / Month
        anchor = utc(anchor.getFullYear(), anchor.getMonth(), anchor.getDate());

        function href(item) { return cfg.itemUrl ? cfg.itemUrl.split('{id}').join(encodeURIComponent(String(item[F.id || 'id']))) : null; }
        function request(extra) {
            var p = new URLSearchParams(extra || {});
            return fetch(cfg.url + (cfg.url.indexOf('?') < 0 ? '?' : '&') + p.toString(), { headers: { 'Accept': 'application/json' }, credentials: 'same-origin' })
                .then(function (r) { return r.ok ? r.json() : Promise.reject(r.status); });
        }
        function say(text) { statusEl.textContent = text || ''; }
        function fail(mine) { if (mine === generation) say(T.error); }

        // ---- SCRUM-890: flags of a row (overdue, conflict) as marks, in a tone of the known set only
        var TONES = { primary: 1, secondary: 1, success: 1, danger: 1, warning: 1, info: 1 };
        function toneOf(t) { return TONES[t] ? t : 'secondary'; }
        var flagDefs = {};
        (cfg.flags || []).forEach(function (f) { flagDefs[f.value] = f; });
        function flagsOf(item) {
            if (!F.flags || !cfg.flags) return [];
            var v = item[F.flags];
            return (Array.isArray(v) ? v : String(v == null ? '' : v).split(',')).map(function (x) { return String(x).trim(); }).filter(function (x) { return x && flagDefs[x]; });
        }
        function markFlags(el, item, into) {
            var list = flagsOf(item);
            if (!list.length) return;
            el.classList.add('is-flagged', 'is-' + toneOf(flagDefs[list[0]].tone));
            list.forEach(function (k) { var m = tpl('dv-flag', { flag: flagDefs[k].label }); m.classList.add('is-' + toneOf(flagDefs[k].tone)); (into || el).appendChild(m); });
        }
        function dayCounts(items) {
            var holder = null;
            (cfg.flags || []).forEach(function (f) {
                if (!f.dayCount) return;
                var n = items.filter(function (it) { return flagsOf(it).indexOf(f.value) >= 0; }).length;
                if (!n) return;
                if (!holder) holder = tpl('dv-day-counts');
                var c = tpl('dv-day-count', { count: fmt(f.dayCount, n) });
                c.classList.add('text-bg-' + toneOf(f.tone));
                holder.appendChild(c);
            });
            return holder;
        }

        // ---- cards
        function cardFor(item) {
            var c = tpl('dv-card', { title: String(item[F.title] == null ? '' : item[F.title]), subtitle: F.subtitle && item[F.subtitle] != null ? String(item[F.subtitle]) : null, badge: F.badge && item[F.badge] != null && item[F.badge] !== '' ? String(item[F.badge]) : null, image: F.image && item[F.image] ? { attrs: { src: String(item[F.image]) } } : null });
            var h = href(item);
            if (h) c.setAttribute('href', h); else c.removeAttribute('href');
            c.setAttribute('data-id', String(item[F.id || 'id']));
            if (cfg.allowedField) { var al = item[cfg.allowedField]; c.setAttribute('data-allowed', (Array.isArray(al) ? al : String(al == null ? '' : al).split(',')).map(function (x) { return String(x).trim(); }).filter(Boolean).join(',')); }
            if (cfg.moveFields && cfg.moveFields.length) { var mv = {}; cfg.moveFields.forEach(function (k) { mv[k] = item[k]; }); c.setAttribute('data-move', JSON.stringify(mv)); }
            markFlags(c, item, c.querySelector('.pems-view__card-body'));
            return c;
        }
        function paged(render, sortKey) {
            var page = 1, total = null, holder = null, moreBtn = null;
            function load() {
                var mine = ++generation; say(T.loading);
                var q = { page: String(page), pageSize: String(cfg.pageSize) };
                if (sortKey) q.sort = sortKey;
                request(q).then(function (data) {
                    if (mine !== generation) return;
                    total = data.total; if (!holder) { holder = render.start(body); }
                    render.add(holder, data.items || []);
                    var shown = page * cfg.pageSize;
                    if (moreBtn) { moreBtn.remove(); moreBtn = null; }
                    if (total === 0) say(T.empty); else say('');
                    if (shown < total) {
                        var m = tpl('dv-more', { button: T.more });
                        slot(m, 'button').addEventListener('click', function () { page++; load(); });
                        body.appendChild(m); moreBtn = m;
                    }
                }).catch(function () { fail(mine); });
            }
            body.textContent = ''; load();
        }
        function showCards() {
            paged({
                start: function (b) { var w = tpl('dv-cards'); b.appendChild(w); return w; },
                add: function (w, items) { items.forEach(function (it) { w.appendChild(cardFor(it)); }); }
            });
        }

        // ---- timeline: a card dropped on another day (or Alt+Up/Down to the previous or next day) posts { id, start, end } (SCRUM-777); the end keeps the length of the row when it has one
        function dayKey(sec) { return sec.getAttribute('data-date'); }
        function moveTimelineCard(card, item, sec) {
            var key = sec && dayKey(sec), from = card.parentNode, old = dateKey(item[F.date]);
            if (!key || key === old || from === slot(sec, 'list')) return;
            var span = F.end && item[F.end] ? Math.round((new Date(dateKey(item[F.end]) + 'T00:00:00Z') - new Date(old + 'T00:00:00Z')) / DAY) : 0;
            var end = F.end ? iso(addDays(new Date(key + 'T00:00:00Z'), isNaN(span) || span < 0 ? 0 : span)) : key;
            slot(sec, 'list').appendChild(card);
            postSchedule(String(item[F.id || 'id']), key, end).then(function () { item[F.date] = key; if (F.end) item[F.end] = end; say(''); })
                .catch(function () { from.appendChild(card); say(T.error); });
        }
        function wireTimelineCard(card, item) {
            card.setAttribute('draggable', 'true');
            card.addEventListener('dragstart', function (e) { e.dataTransfer.setData('text/plain', card.getAttribute('data-id')); root.__dragging = { card: card, item: item }; });
            card.addEventListener('dragend', function () { root.__dragging = null; });
            card.addEventListener('keydown', function (e) {
                if (!e.altKey || (e.key !== 'ArrowUp' && e.key !== 'ArrowDown')) return;
                e.preventDefault();
                var sec = card.closest('.pems-view__tl-day'), next = sec && (e.key === 'ArrowDown' ? sec.nextElementSibling : sec.previousElementSibling);
                if (next) { moveTimelineCard(card, item, next); card.focus(); }
            });
        }
        function wireTimelineDay(sec) {
            if (sec.getAttribute('data-wired') !== null || !sec.getAttribute('data-date')) return;
            sec.setAttribute('data-wired', '');
            sec.addEventListener('dragover', function (e) { if (root.__dragging && root.__dragging.item) { e.preventDefault(); sec.classList.add('is-over'); } });
            sec.addEventListener('dragleave', function () { sec.classList.remove('is-over'); });
            sec.addEventListener('drop', function (e) { e.preventDefault(); sec.classList.remove('is-over'); var d = root.__dragging; if (d && d.item) moveTimelineCard(d.card, d.item, sec); });
        }

        // ---- timeline: rows by date, newest last, grouped by day
        function showTimeline() {
            var dayLists = {};
            var fmtDay = new Intl.DateTimeFormat(system(cfg, 'gregorian') + (cfg.locale === 'fa' ? '' : ''), { weekday: 'long', year: 'numeric', month: 'long', day: 'numeric', timeZone: 'UTC' });
            paged({
                start: function (b) { var w = tpl('dv-timeline'); b.appendChild(w); return w; },
                add: function (w, items) {
                    items.forEach(function (it) {
                        var key = dateKey(F.date ? it[F.date] : ''), list = dayLists[key];
                        if (!list) {
                            var day = tpl('dv-tl-day', { date: key ? fmtDay.format(new Date(key + 'T00:00:00Z')) : T.uncategorized });
                            if (key) day.setAttribute('data-date', key);
                            w.appendChild(day); list = dayLists[key] = slot(day, 'list');
                        }
                        var card = cardFor(it);
                        if (cfg.moveUrl && F.date) wireTimelineCard(card, it);
                        list.appendChild(card);
                    });
                    if (cfg.moveUrl && F.date) w.querySelectorAll('.pems-view__tl-day').forEach(wireTimelineDay);
                }
            }, F.date || null);
        }

        // ---- gantt and timeline bars: drag the bar to move it, drag an edge to resize it, Alt+arrows move it by a day and Alt+Shift+arrows resize it (SCRUM-777).
        // Every change posts { id, start, end } (ISO dates, JSON, antiforgery token) to cfg.moveUrl, an /a/{action} of a stored definition: the guards of the edit form (permission, state, date order)
        // are that action's, a refused post puts the bar back and shows the error text.
        function postSchedule(id, start, end) {
            return fetch(cfg.moveUrl, { method: 'POST', credentials: 'same-origin', headers: { 'Content-Type': 'application/json', 'Accept': 'application/json', 'RequestVerificationToken': token() }, body: JSON.stringify({ id: id, start: start, end: end }) })
                .then(function (res) { if (!res.ok) throw new Error(String(res.status)); });
        }
        function wireBar(bar, track, r, lo, days, from0, span0, name) {
            var st = { from: from0, span: span0 }, drag = null, moved = false;
            var id = String(r.item[F.id || 'id']);
            bar.setAttribute('data-id', id);
            bar.setAttribute('aria-keyshortcuts', 'Alt+ArrowLeft Alt+ArrowRight Alt+Shift+ArrowLeft Alt+Shift+ArrowRight');
            ['start', 'end'].forEach(function (edge) {
                var h = tpl('dv-gantt-handle'); h.setAttribute('data-edge', edge); bar.appendChild(h);
            });
            function paint() {
                bar.style.setProperty('--from', String(st.from / days * 100));
                bar.style.setProperty('--span', String(st.span / days * 100));
            }
            function dates() { return { start: iso(addDays(lo, st.from)), end: iso(addDays(lo, st.from + st.span - 1)) }; }
            function commit(before) {
                if (before.from === st.from && before.span === st.span) return;
                var d = dates();
                paint();
                postSchedule(id, d.start, d.end).then(function () {
                    r.item[F.date] = d.start; if (F.end) r.item[F.end] = d.end;
                    bar.setAttribute('title', name + ' (' + d.start + (F.end ? ' - ' + d.end : '') + ')');
                    say('');
                }).catch(function () { st.from = before.from; st.span = before.span; paint(); say(T.error); });
            }
            function apply(mode, delta, base) {
                var from = base.from, span = base.span;
                if (mode === 'move') from = Math.max(0, Math.min(days - span, base.from + delta));
                else if (mode === 'end') span = Math.max(1, Math.min(days - base.from, base.span + delta));
                else { var f = Math.max(0, Math.min(base.from + base.span - 1, base.from + delta)); span = base.span - (f - base.from); from = f; }
                st.from = from; st.span = span; paint();
            }
            bar.addEventListener('pointerdown', function (e) {
                if (e.button !== 0) return;
                var edge = e.target.closest ? e.target.closest('[data-edge]') : null;
                drag = { mode: edge ? edge.getAttribute('data-edge') : 'move', x: e.clientX, base: { from: st.from, span: st.span }, unit: track.getBoundingClientRect().width / days };
                moved = false;
                try { bar.setPointerCapture(e.pointerId); } catch (x) { /* no capture: the move still works inside the bar */ }
                e.preventDefault();
            });
            bar.addEventListener('pointermove', function (e) {
                if (!drag || !drag.unit) return;
                var dx = e.clientX - drag.x;
                if (getComputedStyle(root).direction === 'rtl') dx = -dx;
                var delta = Math.round(dx / drag.unit);
                if (delta !== 0 || moved) { moved = true; apply(drag.mode, delta, drag.base); }
            });
            function release() {
                if (!drag) return;
                var before = drag.base; drag = null;
                if (moved) commit(before);
            }
            bar.addEventListener('pointerup', release);
            bar.addEventListener('pointercancel', function () { if (drag) { st.from = drag.base.from; st.span = drag.base.span; paint(); drag = null; moved = false; } });
            bar.addEventListener('click', function (e) { if (moved) { e.preventDefault(); moved = false; } });
            bar.addEventListener('keydown', function (e) {
                if (!e.altKey || (e.key !== 'ArrowLeft' && e.key !== 'ArrowRight')) return;
                e.preventDefault();
                var rtl = getComputedStyle(root).direction === 'rtl';
                var n = (e.key === 'ArrowRight') !== rtl ? 1 : -1;
                var before = { from: st.from, span: st.span };
                apply(e.shiftKey ? 'end' : 'move', n, before);
                commit(before);
            });
        }

        // ---- gantt: one request, a bar per row from its start to its end date on a shared day scale (at most MAX_DAYS wide)
        function showGantt() {
            var mine = ++generation; say(T.loading); body.textContent = '';
            var q = { page: '1', pageSize: String(BOARD_LIMIT) };
            if (F.date) q.sort = F.date;
            request(q).then(function (data) {
                if (mine !== generation) return;
                var rows = [], lo = null, hi = null;
                (data.items || []).forEach(function (it) {
                    var s = dateKey(it[F.date]); if (!s) return;
                    var e = dateKey(F.end ? it[F.end] : '') || s;
                    var sd = new Date(s + 'T00:00:00Z'), ed = new Date(e + 'T00:00:00Z');
                    if (isNaN(sd) || isNaN(ed)) return;
                    if (ed < sd) ed = sd;
                    rows.push({ item: it, s: sd, e: ed });
                    if (lo === null || sd < lo) lo = sd;
                    if (hi === null || ed > hi) hi = ed;
                });
                if (!rows.length) { say(T.empty); return; }
                var days = Math.min(MAX_DAYS, Math.round((hi - lo) / DAY) + 1), end = addDays(lo, days);
                var wrap = tpl('dv-gantt'), scale = slot(wrap, 'scale'), list = slot(wrap, 'rows');
                var fmtTick = new Intl.DateTimeFormat(system(cfg, sys), { month: 'short', day: 'numeric', timeZone: 'UTC' });
                var step = Math.max(1, Math.ceil(days / 8));
                for (var d = 0; d < days; d += step) {
                    var tick = tpl('dv-gantt-tick', { tick: fmtTick.format(addDays(lo, d)) });
                    tick.style.setProperty('--from', String(d / days * 100));
                    scale.appendChild(tick);
                }
                rows.forEach(function (r) {
                    if (r.s >= end) return;
                    var row = tpl('dv-gantt-row'), label = slot(row, 'label'), bar = slot(row, 'bar');
                    label.textContent = String(r.item[F.title] == null ? '' : r.item[F.title]);
                    var link = href(r.item); if (link) { label.setAttribute('href', link); bar.setAttribute('href', link); }
                    var from = Math.round((r.s - lo) / DAY), span = Math.min(days - from, Math.round((r.e - r.s) / DAY) + 1);
                    bar.style.setProperty('--from', String(from / days * 100));
                    bar.style.setProperty('--span', String(span / days * 100));
                    bar.setAttribute('title', label.textContent + ' (' + dateKey(r.item[F.date]) + (F.end && r.item[F.end] ? ' - ' + dateKey(r.item[F.end]) : '') + ')');
                    if (cfg.moveUrl && F.date) wireBar(bar, slot(row, 'track'), r, lo, days, from, span, label.textContent);
                    list.appendChild(row);
                });
                body.appendChild(wrap);
                say('');
            }).catch(function () { fail(mine); });
        }

        // ---- tree: one request, rows nested by the parent field; a node with children has a toggle (collapsed below the first level)
        function showTree() {
            var mine = ++generation; say(T.loading); body.textContent = '';
            var q = { page: '1', pageSize: String(BOARD_LIMIT) };
            request(q).then(function (data) {
                if (mine !== generation) return;
                var items = data.items || [], byId = {}, kids = {}, roots = [];
                items.forEach(function (it) { byId[String(it[F.id || 'id'])] = it; });
                items.forEach(function (it) {
                    var p = F.parent && it[F.parent] != null ? String(it[F.parent]) : '';
                    if (p && byId[p] && p !== String(it[F.id || 'id'])) (kids[p] = kids[p] || []).push(it); else roots.push(it);
                });
                if (!items.length) { say(T.empty); return; }
                var seen = {};
                function node(it, level) {
                    var id = String(it[F.id || 'id']);
                    if (seen[id]) return null;                    // a cycle in the data is cut, never followed twice
                    seen[id] = true;
                    var li = tpl('dv-tree-node'), title = slot(li, 'title'), toggle = slot(li, 'toggle'), badge = slot(li, 'badge'), list = slot(li, 'children');
                    title.textContent = String(it[F.title] == null ? '' : it[F.title]);
                    var link = href(it); if (link) title.setAttribute('href', link);
                    if (F.badge && it[F.badge] != null && it[F.badge] !== '') badge.textContent = String(it[F.badge]); else badge.hidden = true;
                    li.setAttribute('aria-level', String(level));
                    var children = (kids[id] || []).map(function (c) { return node(c, level + 1); }).filter(Boolean);
                    if (!children.length) { toggle.hidden = true; list.hidden = true; return li; }
                    children.forEach(function (c) { list.appendChild(c); });
                    var open = level < 2;
                    function set(v) { open = v; list.hidden = !v; li.setAttribute('aria-expanded', v ? 'true' : 'false'); toggle.textContent = v ? T.collapse : T.expand; toggle.setAttribute('aria-label', toggle.textContent); }
                    toggle.addEventListener('click', function () { set(!open); });
                    set(open);
                    return li;
                }
                var tree = tpl('dv-tree');
                roots.forEach(function (r) { var n = node(r, 1); if (n) tree.appendChild(n); });
                body.appendChild(tree);
                say('');
            }).catch(function () { fail(mine); });
        }

        // ---- kanban: one request for the board, grouped by the group field
        var groupsLoaded = null;
        function loadGroups() {
            if (!cfg.groupsUrl) return Promise.resolve();
            if (!groupsLoaded) groupsLoaded = fetch(cfg.groupsUrl + (cfg.groupsUrl.indexOf('?') < 0 ? '?' : '&') + 'page=1&pageSize=200', { headers: { 'Accept': 'application/json' }, credentials: 'same-origin' })
                .then(function (r) { return r.ok ? r.json() : Promise.reject(r.status); })
                .then(function (d) { cfg.groups = (d.items || []).map(function (g) { return { value: String(g.value), label: String(g.label), tone: g.tone || 'secondary' }; }); });
            return groupsLoaded;
        }
        function showBoard() {
            var mine = ++generation; say(T.loading); body.textContent = '';
            loadGroups().then(function () { return request({ page: '1', pageSize: String(BOARD_LIMIT) }); }).then(function (data) {
                if (mine !== generation) return;
                var items = data.items || [], board = tpl('dv-board'), cols = {};
                var known = {};
                cfg.groups.forEach(function (g) { known[g.value] = true; });
                var defs = cfg.groups.slice();
                if (items.some(function (it) { return !known[String(it[F.group])]; })) defs.push({ value: '', label: T.uncategorized, tone: 'secondary' });
                defs.forEach(function (g) {
                    var col = tpl('dv-col', { label: g.label, count: '0' });
                    col.setAttribute('data-value', g.value); col.classList.add('is-' + (g.tone || 'secondary'));
                    cols[g.value] = col; board.appendChild(col);
                    if (cfg.moveUrl) wireDrop(col, g.value);
                });
                items.forEach(function (it) {
                    var v = String(it[F.group] == null ? '' : it[F.group]);
                    var col = cols[known[v] ? v : ''];
                    var card = cardFor(it);
                    if (cfg.moveUrl) wireDrag(card);
                    slot(col, 'list').appendChild(card);
                });
                body.appendChild(board);
                counts(board);
                say(items.length === 0 ? T.empty : (data.total > items.length ? '' : ''));
            }).catch(function () { fail(mine); });
        }
        function counts(board) { board.querySelectorAll('.pems-view__col').forEach(function (c) { slot(c, 'count').textContent = String(slot(c, 'list').children.length); }); }
        function moveCard(card, col) {
            var from = card.parentNode, board = col.closest('.pems-view__board');
            if (from === slot(col, 'list')) return;
            var allowed = card.getAttribute('data-allowed');
            if (allowed !== null && allowed.split(',').indexOf(col.getAttribute('data-value')) < 0) { say(T.invalidMove || T.error); return; }
            slot(col, 'list').appendChild(card); counts(board);
            fetch(cfg.moveUrl, { method: 'POST', credentials: 'same-origin', headers: { 'Content-Type': 'application/json', 'Accept': 'application/json', 'RequestVerificationToken': token() }, body: JSON.stringify(Object.assign({}, JSON.parse(card.getAttribute('data-move') || '{}'), { id: card.getAttribute('data-id'), to: col.getAttribute('data-value') })) })
                .then(function (r) { if (!r.ok) throw new Error(String(r.status)); })
                .catch(function () { from.appendChild(card); counts(board); say(T.error); });
        }
        function wireDrag(card) {
            card.setAttribute('draggable', card.getAttribute('data-allowed') === '' ? 'false' : 'true');
            card.addEventListener('dragstart', function (e) { e.dataTransfer.setData('text/plain', card.getAttribute('data-id')); card.classList.add('is-dragging'); root.__dragging = card; });
            card.addEventListener('dragend', function () { card.classList.remove('is-dragging'); root.__dragging = null; });
            card.addEventListener('keydown', function (e) {
                if (!e.altKey || (e.key !== 'ArrowLeft' && e.key !== 'ArrowRight')) return;
                e.preventDefault();
                var cols = Array.prototype.slice.call(card.closest('.pems-view__board').querySelectorAll('.pems-view__col'));
                var at = cols.indexOf(card.closest('.pems-view__col'));
                var rtl = getComputedStyle(root).direction === 'rtl';
                var step = (e.key === 'ArrowRight') !== rtl ? 1 : -1;
                var next = cols[at + step];
                if (next) { moveCard(card, next); card.focus(); }
            });
        }
        function wireDrop(col) {
            col.addEventListener('dragover', function (e) { if (root.__dragging) { e.preventDefault(); col.classList.add('is-over'); } });
            col.addEventListener('dragleave', function () { col.classList.remove('is-over'); });
            col.addEventListener('drop', function (e) { e.preventDefault(); col.classList.remove('is-over'); if (root.__dragging) moveCard(root.__dragging, col); });
        }

        // ---- calendar: moving an item to another day posts { id, date } (JSON) to cfg.moveUrl, an /a/{action} of a stored definition (SCRUM-772); Alt+arrow keys move it by a day or a week
        function moveChip(chip, cell) {
            var from = chip.parentNode, target = slot(cell, 'items');
            if (!target || from === target) return;
            target.appendChild(chip);
            var lane = cell.getAttribute('data-lane');
            var move = { id: chip.getAttribute('data-id'), date: cell.getAttribute('data-date') };
            if (lane !== null) move = Object.assign({}, JSON.parse(chip.getAttribute('data-move') || '{}'), move, { to: lane });   // SCRUM-890: a lane cell also moves the row to the lane
            fetch(cfg.moveUrl, { method: 'POST', credentials: 'same-origin', headers: { 'Content-Type': 'application/json', 'Accept': 'application/json', 'RequestVerificationToken': token() }, body: JSON.stringify(move) })
                .then(function (r) { if (!r.ok) throw new Error(String(r.status)); })
                .catch(function () { from.appendChild(chip); say(T.error); });
        }
        function wireChip(chip, item) {
            chip.setAttribute('data-id', String(item[F.id] == null ? '' : item[F.id]));
            chip.setAttribute('draggable', 'true');
            chip.addEventListener('dragstart', function (e) { e.dataTransfer.setData('text/plain', chip.getAttribute('data-id')); root.__dragging = chip; });
            chip.addEventListener('dragend', function () { root.__dragging = null; });
            chip.addEventListener('keydown', function (e) {
                var steps = { ArrowLeft: -1, ArrowRight: 1, ArrowUp: -7, ArrowDown: 7 };
                if (!e.altKey || !(e.key in steps)) return;
                e.preventDefault();
                var rtl = getComputedStyle(root).direction === 'rtl';
                var n = steps[e.key]; if (rtl && Math.abs(n) === 1) n = -n;
                var cell = chip.closest('[data-date]'); if (!cell) return;
                var parts = cell.getAttribute('data-date').split('-');
                var next;
                if (cell.hasAttribute('data-lane')) {
                    // SCRUM-890: in lanes, left and right change the day, up and down the lane
                    var row = cell.closest('.pems-view__lane-row');
                    if (Math.abs(n) === 1) next = row && row.querySelector('[data-date="' + iso(addDays(utc(+parts[0], +parts[1] - 1, +parts[2]), n)) + '"]');
                    else {
                        var rows = Array.prototype.slice.call(root.querySelectorAll('.pems-view__lane-row[data-lane]'));
                        var other = rows[rows.indexOf(row) + (n > 0 ? 1 : -1)];
                        next = other && other.querySelector('[data-date="' + cell.getAttribute('data-date') + '"]');
                    }
                }
                else next = root.querySelector('[data-date="' + iso(addDays(utc(+parts[0], +parts[1] - 1, +parts[2]), n)) + '"]');
                if (next) { moveChip(chip, next); chip.focus(); }
            });
        }
        function wireDay(cell) {
            cell.addEventListener('dragover', function (e) { if (root.__dragging) { e.preventDefault(); cell.classList.add('is-over'); } });
            cell.addEventListener('dragleave', function () { cell.classList.remove('is-over'); });
            cell.addEventListener('drop', function (e) { e.preventDefault(); cell.classList.remove('is-over'); if (root.__dragging) moveChip(root.__dragging, cell); });
        }

        // ---- calendar
        function dayNumber(d) { return sys === 'jalali' ? jparts(d).day : d.getUTCDate(); }
        function always() { return true; }
        // SCRUM-927: a week (from cfg.weekStart) or a single day around the anchor; the month grid otherwise
        function spanGrid() {
            if (calSpan === 'month') return monthGrid();
            var loc = system(cfg, sys);
            if (calSpan === 'day') {
                titleEl.textContent = new Intl.DateTimeFormat(loc, { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric', timeZone: 'UTC' }).format(anchor);
                return { start: anchor, days: 1, within: always, dayLabel: dayNumber };
            }
            var start = addDays(anchor, -((anchor.getUTCDay() - cfg.weekStart + 7) % 7));
            var f = new Intl.DateTimeFormat(loc, { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' });
            titleEl.textContent = f.format(start) + ' – ' + f.format(addDays(start, 6));
            return { start: start, days: 7, within: always, dayLabel: dayNumber };
        }
        function monthGrid() {
            var start, first, inMonth, label;
            var fmtTitle = new Intl.DateTimeFormat(system(cfg, sys), { month: 'long', year: 'numeric', timeZone: 'UTC' });
            if (sys === 'jalali') {
                var p = jparts(anchor); first = jFirst(p.year, p.month);
                var nextY = p.month === 12 ? p.year + 1 : p.year, nextM = p.month === 12 ? 1 : p.month + 1;
                var after = jFirst(nextY, nextM);
                inMonth = function (d) { var q = jparts(d); return q.year === p.year && q.month === p.month; };
                label = function (d) { return jparts(d).day; };
                titleEl.textContent = fmtTitle.format(first);
                return build(first, inMonth, label, after);
            }
            first = utc(anchor.getUTCFullYear(), anchor.getUTCMonth(), 1);
            inMonth = function (d) { return d.getUTCMonth() === first.getUTCMonth(); };
            label = function (d) { return d.getUTCDate(); };
            titleEl.textContent = fmtTitle.format(first);
            return build(first, inMonth, label, utc(first.getUTCFullYear(), first.getUTCMonth() + 1, 1));
            function build(firstDay, within, dayLabel, afterDay) {
                var lead = (firstDay.getUTCDay() - cfg.weekStart + 7) % 7;
                start = addDays(firstDay, -lead);
                return { start: start, days: 42, within: within, dayLabel: dayLabel };
            }
        }
        function showCalendar() {
            var mine = ++generation; say(T.loading);
            var g = spanGrid(), from = iso(g.start), to = iso(addDays(g.start, g.days));
            var perDay = calSpan === 'month' ? MAX_PER_DAY : Infinity;   // a week or a day has room for every item
            var q = { page: '1', pageSize: '500' };
            q['f.' + F.date] = 'range:' + from + '..' + to;
            var laned = !!cfg.lanes && !!F.group && calSpan !== 'month';
            (laned ? loadGroups() : Promise.resolve()).then(function () { return request(q); }).then(function (data) {
                if (mine !== generation) return;
                var byDay = {};
                (data.items || []).forEach(function (it) { var k = dateKey(it[F.date]); (byDay[k] = byDay[k] || []).push(it); });
                if (laned) { showLanes(g, data.items || [], byDay); return; }
                var cal = tpl('dv-cal'), week = slot(cal, 'weekdays'), grid = slot(cal, 'grid');
                cal.setAttribute('data-span', calSpan);
                var names = new Intl.DateTimeFormat(system(cfg, sys), { weekday: 'short', timeZone: 'UTC' });
                for (var i = 0; i < Math.min(7, g.days); i++) week.appendChild(tpl('dv-cal-wd', { text: names.format(addDays(g.start, i)) }));
                var todayKey = iso(new Date());
                for (var d = 0; d < g.days; d++) {
                    var day = addDays(g.start, d), key = iso(day), items = byDay[key] || [];
                    var cell = tpl('dv-cal-day', { num: String(g.dayLabel(day)) });
                    if (!g.within(day)) cell.classList.add('is-other');
                    if (key === todayKey) cell.classList.add('is-today');
                    cell.setAttribute('data-date', key);
                    if (cfg.moveUrl && F.date) wireDay(cell);
                    var list = slot(cell, 'items');
                    var counted = dayCounts(items);
                    if (counted) cell.insertBefore(counted, list);
                    items.slice(0, perDay).forEach(function (it) { list.appendChild(chipFor(it)); });
                    if (items.length > perDay) {
                        (function (rest, holder) {
                            var more = tpl('dv-more-items', { button: fmt(T.moreItems, rest.length) });
                            slot(more, 'button').addEventListener('click', function () { more.remove(); rest.forEach(function (it) { holder.appendChild(chipFor(it)); }); });
                            holder.appendChild(more);
                        })(items.slice(perDay), list);
                    }
                    grid.appendChild(cell);
                }
                body.textContent = ''; body.appendChild(cal);
                say(data.items && data.items.length ? '' : T.empty);
            }).catch(function () { fail(mine); });
        }
        function chipFor(item) {
            var c = tpl('dv-chip', { chip: String(item[F.title] == null ? '' : item[F.title]) });
            if (cfg.moveUrl && F.date) wireChip(c, item);
            var h = href(item);
            if (h) c.setAttribute('href', h); else c.removeAttribute('href');
            c.setAttribute('title', c.textContent);
            if (cfg.lanes && cfg.moveFields && cfg.moveFields.length) { var mv = {}; cfg.moveFields.forEach(function (k) { mv[k] = item[k]; }); c.setAttribute('data-move', JSON.stringify(mv)); }
            markFlags(c, item);
            return c;
        }
        // SCRUM-890 (F-h, the baseline week of teams): lanes (the group field; their order from groups or groupsUrl, else as the rows bring them) across the days of the week or the day
        function showLanes(g, items, byDay) {
            var known = {}, defs = (cfg.groups || []).slice();
            defs.forEach(function (x) { known[x.value] = true; });
            if (!defs.length) items.forEach(function (it) { var v = String(it[F.group] == null ? '' : it[F.group]); if (v && !known[v]) { known[v] = true; defs.push({ value: v, label: v, tone: 'secondary' }); } });
            if (items.some(function (it) { return !known[String(it[F.group] == null ? '' : it[F.group])]; })) defs.push({ value: '', label: T.uncategorized, tone: 'secondary' });
            var lanes = tpl('dv-lanes');
            lanes.setAttribute('data-span', calSpan);
            lanes.style.setProperty('--pems-lane-days', String(g.days));
            var names = new Intl.DateTimeFormat(system(cfg, sys), { weekday: 'short', day: 'numeric', timeZone: 'UTC' });
            var todayKey = iso(new Date());
            var head = tpl('dv-lane-row');
            head.appendChild(tpl('dv-lane-head', { label: '' }));
            for (var d = 0; d < g.days; d++) {
                var dayKey0 = iso(addDays(g.start, d));
                var wd = tpl('dv-cal-wd', { text: names.format(addDays(g.start, d)) });
                if (dayKey0 === todayKey) wd.classList.add('is-today');
                var counted = dayCounts(byDay[dayKey0] || []);
                if (counted) wd.appendChild(counted);
                head.appendChild(wd);
            }
            lanes.appendChild(head);
            defs.forEach(function (lane) {
                var row = tpl('dv-lane-row');
                row.setAttribute('data-lane', lane.value);
                var label = tpl('dv-lane-head', { label: lane.label });
                label.classList.add('is-' + toneOf(lane.tone));
                row.appendChild(label);
                for (var d2 = 0; d2 < g.days; d2++) {
                    var key = iso(addDays(g.start, d2));
                    var cell = tpl('dv-cal-day', { num: '' });
                    cell.setAttribute('data-date', key);
                    cell.setAttribute('data-lane', lane.value);
                    if (key === todayKey) cell.classList.add('is-today');
                    if (cfg.moveUrl && F.date) wireDay(cell);
                    var list = slot(cell, 'items');
                    (byDay[key] || []).forEach(function (it) {
                        var v = String(it[F.group] == null ? '' : it[F.group]);
                        if ((known[v] ? v : '') === lane.value) list.appendChild(chipFor(it));
                    });
                    row.appendChild(cell);
                }
                lanes.appendChild(row);
            });
            body.textContent = ''; body.appendChild(lanes);
            say(items.length ? '' : T.empty);
        }
        function shift(n) {
            if (calSpan === 'week' || calSpan === 'day') { anchor = addDays(anchor, n * (calSpan === 'week' ? 7 : 1)); showCalendar(); return; }
            if (sys === 'jalali') { var p = jparts(anchor), m = p.year * 12 + p.month - 1 + n; anchor = jFirst(Math.floor(m / 12), (m % 12) + 1); }
            else anchor = utc(anchor.getUTCFullYear(), anchor.getUTCMonth() + n, 1);
            showCalendar();
        }
        shell.addEventListener('click', function (e) {
            var act = e.target.closest('[data-act]');
            if (!act || !isCal) return;
            var kind = act.getAttribute('data-act');
            if (kind === 'prev') shift(-1);
            else if (kind === 'next') shift(1);
            else if (kind === 'today') { var n = new Date(); anchor = utc(n.getFullYear(), n.getMonth(), n.getDate()); showCalendar(); }
            else if (kind === 'jalali' || kind === 'gregorian') { sys = kind; showCalendar(); }
        });

        if (cfg.view === 'cards') showCards();
        else if (cfg.view === 'timeline') showTimeline();
        else if (cfg.view === 'kanban') showBoard();
        else if (cfg.view === 'gantt') showGantt();
        else if (cfg.view === 'tree') showTree();
        else showCalendar();
        root.pemsView = { reload: function () { if (cfg.view === 'calendar') showCalendar(); else if (cfg.view === 'kanban') showBoard(); else if (cfg.view === 'timeline') showTimeline(); else if (cfg.view === 'gantt') showGantt(); else if (cfg.view === 'tree') showTree(); else showCards(); } };
    }

    function scan(scope) { (scope || document).querySelectorAll('[data-pems-view]').forEach(init); }
    function boot() {
        scan(document);
        new MutationObserver(function (list) { list.forEach(function (m) { m.addedNodes.forEach(function (n) { if (n.nodeType === 1) { if (n.matches && n.matches('[data-pems-view]')) init(n); scan(n); } }); }); }).observe(document.body, { childList: true, subtree: true });
    }
    window.PemsViews = { init: init, scan: scan, jparts: function (d) { return jparts(d); }, jFirst: function (y, m) { return jFirst(y, m); } };
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', boot);
    else boot();
})();
