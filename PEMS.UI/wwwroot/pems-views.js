// PEMS.UI view types: every other way to look at a record set than a table. <div data-pems-view data-config="{...}"> is written by <pems-data-view>; the
// rows come from the endpoint of the data grid (GET ?page&pageSize&sort&q&f.col=op:value -> { items, total }) and the view is configured by the field names of
// the entity (title, date, group). With cfg.moveUrl the user can move a row; the rules (permission, state, date order) are those of the action behind it.
// All markup is a registered script template (dv-*) that the scripts fill. Logical properties only, so the same views work right to left.
//
// This file starts a view and is loaded after its parts, which share window.PemsViewParts: -base (dates, requests, cards, moving), -cards (cards, timeline,
// kanban, tree), -gantt and -calendar. Every part function takes the view `v`: cfg, texts T, field names F, elements el and its state.
(function () {
    'use strict';

    var Dom = window.PemsDom, slot = Dom.slot;
    var Views = window.PemsViewParts;

    var SHOW = { cards: Views.showCards, timeline: Views.showTimeline, kanban: Views.showBoard, gantt: Views.showGantt, tree: Views.showTree };
    var ACTS = {
        prev: function (v) { Views.shift(v, -1); },
        next: function (v) { Views.shift(v, 1); },
        today: function (v) { v.anchor = Views.today(); Views.showCalendar(v); },
        jalali: function (v, kind) { v.calendar = kind; Views.showCalendar(v); },
        gregorian: function (v, kind) { v.calendar = kind; Views.showCalendar(v); }
    };

    function initView(root) {
        if (root.hasAttribute('data-pems-view-ready')) return;
        root.setAttribute('data-pems-view-ready', '');
        var cfg = JSON.parse(root.getAttribute('data-config')), T = cfg.texts, show = SHOW[cfg.view] || Views.showCalendar;
        var shell = Dom.tpl('dv-root', { prev: T.previous, today: T.today, next: T.next, jalali: T.jalali, gregorian: T.gregorian });
        var v = {
            root: root, cfg: cfg, T: T, F: cfg.fields, el: { body: slot(shell, 'body'), status: slot(shell, 'status'), title: slot(shell, 'title') },
            calendar: cfg.calendar === 'jalali' ? 'jalali' : 'gregorian', span: cfg.span === 'week' || cfg.span === 'day' ? cfg.span : 'month',
            anchor: Views.today(), generation: 0, groups: null, dragged: null
        };
        root.appendChild(shell);
        v.el.body.style.maxBlockSize = cfg.height + 'px';
        slot(shell, 'toolbar').hidden = !!SHOW[cfg.view];   // only the calendar has something to choose
        shell.addEventListener('click', function (e) {
            var button = e.target.closest('[data-act]'), kind = button ? button.getAttribute('data-act') : '';
            if (ACTS[kind]) ACTS[kind](v, kind);
        });
        show(v);
        root.pemsView = { reload: function () { show(v); } };
    }

    window.PemsViews = { init: initView, scan: Dom.mount('[data-pems-view]', initView), jparts: Views.jparts, jFirst: Views.jFirst };
})();
