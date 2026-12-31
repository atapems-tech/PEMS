// The panels of a data grid (pems-grid.js): the columns, the density, the shortcuts and the saved views. A view is kept in this browser, and on the server per
// user or per role, so it follows the user to another device and a role shares it.
(function () {
    'use strict';

    var Dom = window.PemsDom, tpl = Dom.tpl, slot = Dom.slot, fmt = Dom.fmt;
    var Grid = window.PemsGridParts = window.PemsGridParts || {};

    function choice(g, text, run) {
        var item = tpl('dg-menu-choice', { text: text });
        item.addEventListener('click', run);
        g.el.panel.appendChild(item);
        return item;
    }

    // ---- columns, density, shortcuts

    var NEXT_PIN = { none: 'start', start: 'end', end: null };

    /** Moves a column by one place; the focus stays on the arrow, or goes to the other one at the end of the list. */
    function moveColumn(g, c, step) {
        var panel = g.el.panel;
        Grid.reorder(g, c.key, g.cols[g.cols.indexOf(c) + step].key, step > 0);
        panel.textContent = '';
        drawColumns(g);
        var item = panel.children[g.cols.indexOf(c)], arrow = slot(item, step > 0 ? 'on' : 'back');
        (arrow.disabled ? slot(item, step > 0 ? 'back' : 'on') : arrow).focus();
    }

    function nameFor(text, c) { return { attrs: { 'aria-label': fmt(text, c.header), title: fmt(text, c.header) } }; }

    function columnItem(g, c) {
        var T = g.T, item = tpl('dg-menu-item', {
            text: c.header, back: nameFor(T.columnBack, c), on: nameFor(T.columnOn, c), pin: nameFor(T.pinColumn, c), width: nameFor(T.columnWidth, c)
        });
        var box = slot(item, 'box'), pin = slot(item, 'pin'), width = slot(item, 'width'), at = g.cols.indexOf(c);
        function canPass(other) { return !!other && Grid.isMovable(g, c) && Grid.isMovable(g, other); }
        slot(item, 'back').disabled = !canPass(g.cols[at - 1]);
        slot(item, 'on').disabled = !canPass(g.cols[at + 1]);
        slot(item, 'back').addEventListener('click', function () { moveColumn(g, c, -1); });
        slot(item, 'on').addEventListener('click', function () { moveColumn(g, c, 1); });
        width.value = String(Math.round(c.width));
        width.addEventListener('change', function () { Grid.setWidth(c, Number(width.value) || 0); width.value = String(c.width); columnChanged(); });
        function columnChanged() { Grid.rebuild(g); Grid.remember(g); }
        box.checked = c.visible;
        box.addEventListener('change', function () { c.visible = box.checked; columnChanged(); });
        pin.setAttribute('data-pin', c.pinned || 'none');
        pin.addEventListener('click', function () {
            c.pinned = NEXT_PIN[c.pinned || 'none'];
            pin.setAttribute('data-pin', c.pinned || 'none');
            columnChanged();
        });
        return item;
    }

    function drawColumns(g) {
        g.cols.forEach(function (c) { g.el.panel.appendChild(columnItem(g, c)); });
        choice(g, g.T.resetColumns || 'Reset columns', function () { Grid.resetColumns(g); }).setAttribute('data-grid-reset-columns', '');
    }

    function drawDensity(g) {
        ['comfortable', 'compact'].forEach(function (d) {
            var item = choice(g, g.T[d], function () { g.el.panel.hidden = true; Grid.setDensity(g, d); });
            if (g.state.density === d) item.classList.add('is-on');
        });
    }

    function drawKeys(g) {
        (g.cfg.keys || []).forEach(function (k) { g.el.panel.appendChild(tpl('dg-key-item', { key: k.key === ' ' ? 'Space' : k.key, text: k.label })); });
    }

    // ---- saved views

    function parsed(text) { try { return JSON.parse(text); } catch (e) { return null; } }

    /** The views and roles the server keeps under a key. */
    function storedViews(key, size) {
        return Dom.getJson('/d/grid-views?f.viewsKey=eq:' + encodeURIComponent(key) + '&pageSize=' + size).then(function (d) { return d.items || []; });
    }

    function loadViews(g, done) {
        storedViews(g.cfg.viewsKey, 100)
            .then(function (items) {
                g.server = {
                    loaded: true,
                    views: items.filter(function (i) { return i.kind === 'view'; }),
                    roles: items.filter(function (i) { return i.kind === 'role'; })
                };
            })
            .catch(function () { g.server.loaded = false; })   // no answer or no right: the views of this browser still work
            .then(done);
    }

    function openView(g, view) {
        if (!view) return;
        Grid.applyView(g, view, false);
        g.el.panel.hidden = true;
        g.el.search.value = g.state.search;
        Grid.buildHeader(g);
        Grid.reload(g);
    }

    function viewItem(g, name, view, remove) {
        var item = tpl('dg-view-item', { name: name, remove: g.T.delete });
        slot(item, 'name').addEventListener('click', function () { openView(g, view); });
        slot(item, 'remove').addEventListener('click', remove);
        g.el.panel.appendChild(item);
    }

    function option(text, value) { return tpl('dg-view-option', { option: { text: text, attrs: { value: value } } }); }

    /** The choice of who gets a new view: the user, or one of the user's roles; only with an answer of the server. */
    function scopePicker(g) {
        if (!g.server.loaded) return null;
        var picker = tpl('dg-view-scope', { scope: { attrs: { 'aria-label': g.T.saveView } } }), box = slot(picker, 'scope');
        box.appendChild(option(g.T.viewScopeMe || 'Only me', 'user'));
        g.server.roles.forEach(function (r) { box.appendChild(option(r.name, r.scope)); });
        g.el.panel.appendChild(picker);
        return box;
    }

    function isShared(scope) { return scope !== 'user'; }
    function sayViews(g, texts) { g.el.status.textContent = texts.filter(Boolean).join(' '); }

    /** Runs at once, or, with a question, after a yes: a view of a role is changed for everybody who has the role. */
    function forAll(question, name, run) {
        if (!question) { run(); return; }
        window.PemsDialog.confirm(fmt(question, name), { tone: 'danger' }).then(function (yes) { if (yes) run(); });
    }

    /** Saves or deletes a view on the server; gives null, or the reason why it was not done ('' when none came). */
    function change(g, what, fields) {
        return Grid.postForm('/a/grid-view-' + what, Object.assign({ viewsKey: g.cfg.viewsKey }, fields)).then(function (r) {
            return r.ok ? null : r.json().then(function (body) { return body.error || ''; });
        }).catch(function () { return ''; });
    }

    function drawViews(g) {
        var views = Grid.store(g.viewsKey) || {}, T = g.T;
        function again() { drawViews(g); }
        function keepHere(name) { views[name] = Grid.snapshot(g); Grid.store(g.viewsKey, views); }
        g.el.panel.textContent = '';
        Object.keys(views).sort().forEach(function (name) {
            viewItem(g, name, views[name], function () { delete views[name]; Grid.store(g.viewsKey, views); again(); });
        });
        g.server.views.forEach(function (v) {
            viewItem(g, isShared(v.scope) ? v.name + ' (' + v.scope.slice(5) + ')' : v.name, parsed(v.state), function () {
                forAll(isShared(v.scope) && T.deleteRoleView, v.name, function () {
                    change(g, 'delete', { name: v.name, scope: v.scope }).then(function (reason) {
                        if (reason !== null) sayViews(g, [T.viewNotDeleted, reason]);
                        loadViews(g, again);
                    });
                });
            });
        });
        var form = tpl('dg-view-save', { input: { attrs: { placeholder: T.viewName, 'aria-label': T.viewName } }, button: T.saveView });
        var input = slot(form, 'input'), scope = scopePicker(g);
        slot(form, 'button').addEventListener('click', function () {
            var name = input.value.trim();
            if (!name) { input.focus(); return; }
            if (!scope) { keepHere(name); again(); return; }
            var shared = isShared(scope.value), there = g.server.views.some(function (v) { return v.name === name && v.scope === scope.value; });
            forAll(shared && there && T.replaceRoleView, name, function () {
                change(g, 'save', { name: name, scope: scope.value, state: JSON.stringify(Grid.snapshot(g)) }).then(function (reason) {
                    if (reason !== null && !shared) keepHere(name);   // refused or offline: this browser keeps the user's own view
                    if (reason !== null) sayViews(g, [T.viewNotSaved, reason, shared ? '' : T.viewKeptHere]);
                    loadViews(g, again);
                });
            });
        });
        g.el.panel.appendChild(form);
    }

    function openViews(g) {
        drawViews(g);
        if (!g.server.loaded) loadViews(g, function () { if (!g.el.panel.hidden && g.el.panel.getAttribute('data-kind') === 'views') drawViews(g); });
    }

    /** Opens a panel by its kind; the open one closes. */
    function openPanel(g, kind) {
        var panel = g.el.panel;
        if (!panel.hidden && panel.getAttribute('data-kind') === kind) { panel.hidden = true; return; }
        panel.textContent = '';
        panel.setAttribute('data-kind', kind);
        panel.hidden = false;
        ({ columns: drawColumns, density: drawDensity, keys: drawKeys, views: openViews, settings: Grid.drawSettings })[kind](g);
    }

    Object.assign(Grid, { choice: choice, parsed: parsed, storedViews: storedViews, openPanel: openPanel });
})();
