// The personal side of a data grid with settings (pems-grid.js): the reading pane beside the list, the Settings panel, and the choices of the user (mark as
// read when opened, ask before the named action, page size, shortcuts), kept in this browser and, with a views key, on the server.
(function () {
    'use strict';

    var Dom = window.PemsDom, tpl = Dom.tpl, slot = Dom.slot;
    var Grid = window.PemsGridParts = window.PemsGridParts || {};

    // ---- the choices of the user

    function takePrefs(g, kept) {
        if (!kept || typeof kept !== 'object') return;
        if (kept.pane === 'off' || kept.pane === 'side') g.prefs.pane = kept.pane;
        ['markRead', 'confirm', 'keys'].forEach(function (k) { if (typeof kept[k] === 'boolean') g.prefs[k] = kept[k]; });
        if (g.S.pageSizes.indexOf(kept.pageSize) >= 0) g.prefs.pageSize = kept.pageSize;
    }

    /** What the definition says, then what this browser remembers. */
    function setUpPrefs(g) {
        var S = g.S;
        g.prefs = { pane: S ? S.pane : 'off', markRead: !!S && S.markRead !== false, confirm: !S || S.confirm !== false, keys: true, pageSize: null };
        if (!S) return;
        g.prefsKey = 'PemsGrid.settings.' + g.root.id;
        g.serverPrefsKey = g.cfg.viewsKey ? g.cfg.viewsKey + '.settings' : null;
        takePrefs(g, Grid.store(g.prefsKey));
        if (g.prefs.pageSize && !g.singleRow) g.cfg.pageSize = g.prefs.pageSize;
    }

    function setPref(g, name, value) {
        g.prefs[name] = value;
        Grid.store(g.prefsKey, g.prefs);
        if (!g.serverPrefsKey) return;
        Grid.postForm('/a/grid-view-save', { viewsKey: g.serverPrefsKey, name: 'settings', scope: 'user', state: JSON.stringify(g.prefs) })
            .catch(function () { /* offline: the browser keeps them */ });
    }

    /** The choices kept on the server follow the user to another device; they win over the ones of this browser. */
    function loadPrefs(g) {
        if (!g.serverPrefsKey) return;
        Grid.storedViews(g.serverPrefsKey, 10).then(function (items) {
            var view = items.filter(function (i) { return i.kind === 'view' && i.scope === 'user' && i.name === 'settings'; })[0];
            var kept = view ? Grid.parsed(view.state) : null, size = g.cfg.pageSize;
            if (!kept) return;
            takePrefs(g, kept);
            Grid.store(g.prefsKey, g.prefs);
            if (g.prefs.pane === 'off') closePane(g);
            if (g.prefs.pageSize && g.prefs.pageSize !== size) showPageSize(g, g.prefs.pageSize);
        }).catch(function () { /* no answer or no right: the choices of this browser stay */ });
    }

    // ---- the page size

    function setUpPageSize(g) {
        var box = g.el.pgSize, size = String(g.cfg.pageSize);
        if (g.S && !g.singleRow) window.PemsTemplate.options(box, g.S.pageSizes.map(function (n) { return { value: String(n), text: String(n) }; }));
        if (!box.querySelector('option[value="' + size + '"]')) box.appendChild(tpl('dg-view-option', { option: { text: size, attrs: { value: size } } }));
        box.value = size;
        box.addEventListener('change', function () { changePageSize(g, parseInt(box.value, 10) || 50); });
    }

    function showPageSize(g, size) {
        g.cfg.pageSize = size;
        g.el.pgSize.value = String(size);
        Grid.reload(g, true);
    }

    function changePageSize(g, size) {
        if (g.S) setPref(g, 'pageSize', size);
        showPageSize(g, size);
    }

    // ---- the reading pane: the list and the page of a row side by side

    function previewOf(g, item) {
        if (!item || !g.S) return null;
        return g.S.previewUrl ? Grid.actionUrl(g, { url: g.S.previewUrl }, item) || null : Grid.rowTarget(g, item);
    }

    function paneOn(g, item) { return !!(g.pane && g.prefs.pane === 'side' && previewOf(g, item)); }

    function pressPaneButton(g, on) { if (g.el.paneBtn) g.el.paneBtn.setAttribute('aria-pressed', on ? 'true' : 'false'); }

    function drawPaneActions(g, item) {
        var box = slot(g.pane, 'actions');
        box.textContent = '';
        (g.S.paneActions || []).forEach(function (key) {
            var a = Grid.rowAction(g, key);
            if (!a || !Grid.holds(a.showWhen, item)) return;
            var el = tpl('dg-row-link'), link = slot(el, 'link'), icon = Grid.iconOf(a);
            if (icon) link.appendChild(Grid.icon(icon));
            link.setAttribute('href', Grid.actionUrl(g, a, item));
            Grid.name(link, a.label);
            link.classList.add('pems-grid__icon-btn', 'text-body-secondary');
            box.appendChild(el);
        });
    }

    function showPane(g, item) {
        var href = previewOf(g, item);
        if (!href) return;
        g.paneItem = Grid.idOf(g, item);
        slot(g.pane, 'title').textContent = g.S.titleField ? Dom.text(item[g.S.titleField]) : '';
        drawPaneActions(g, item);
        slot(g.pane, 'frame').setAttribute('src', href);
        slot(g.pane, 'open').setAttribute('href', Grid.rowTarget(g, item) || href);
        pressPaneButton(g, true);
        if (!g.pane.hidden) { Grid.draw(g); return; }
        g.pane.hidden = false;
        g.pane.parentNode.classList.add('has-pane');
        Grid.rebuild(g);
    }

    function closePane(g) {
        if (!g.pane || g.pane.hidden) return;
        g.paneItem = null;
        g.pane.hidden = true;
        g.pane.parentNode.classList.remove('has-pane');
        slot(g.pane, 'frame').removeAttribute('src');
        pressPaneButton(g, false);
        Grid.rebuild(g);
    }

    function togglePane(g) {
        if (!g.pane.hidden) { setPref(g, 'pane', 'off'); closePane(g); return; }
        setPref(g, 'pane', 'side');
        var item = (g.cursor >= 0 ? Grid.rowAt(g, g.cursor) : null) || Grid.rowAt(g, 0);
        if (item && previewOf(g, item)) showPane(g, item); else pressPaneButton(g, true);
    }

    /** The button of a row that opens it in the pane, whatever a click on the row does. */
    function paneButton(g, item) {
        var el = tpl('dg-row-button'), button = slot(el, 'button');
        button.appendChild(Grid.icon('bi-eye'));
        Grid.name(button, g.S.texts.readingPane);
        button.classList.add('pems-grid__icon-btn', 'text-primary');
        button.addEventListener('click', function (e) {
            e.stopPropagation();
            Grid.markRead(g, item);
            setPref(g, 'pane', 'side');
            showPane(g, item);
        });
        return el;
    }

    function addTool(g, template, text) {
        var button = slot(tpl(template, { button: { attrs: { title: text, 'aria-label': text } } }), 'button');
        Grid.plainTool(g, button, text);
        g.el.tools.appendChild(button);
        return button;
    }

    function setUpPane(g) {
        if (!g.S || g.singleRow) return;
        var X = g.S.texts, body = tpl('dg-body');
        if (g.S.previewUrl) {
            g.el.paneBtn = addTool(g, 'dg-pane-btn', X.readingPane);
            g.el.paneBtn.addEventListener('click', function () { togglePane(g); });
        }
        addTool(g, 'dg-settings-btn', X.settings);
        g.el.scroller.parentNode.insertBefore(body, g.el.scroller);
        slot(body, 'main').appendChild(g.el.scroller);
        g.pane = tpl('dg-pane', { open: X.openPage, close: { attrs: { 'aria-label': X.close, title: X.close } } });
        g.pane.hidden = true;
        g.pane.setAttribute('aria-label', X.readingPane);
        var frame = slot(g.pane, 'frame');
        frame.setAttribute('title', X.readingPane);
        frame.addEventListener('load', function () { window.PemsDialog.plain(frame); });
        slot(g.pane, 'close').addEventListener('click', function () { closePane(g); g.el.scroller.focus(); });
        body.appendChild(g.pane);
    }

    // ---- the Settings panel

    function selectRow(g, label, items, value, change) {
        var row = tpl('dg-setting-select', { text: label }), box = slot(row, 'select');
        window.PemsTemplate.options(box, items.map(function (i) { return { value: i[0], text: i[1], selected: i[0] === value }; }));
        box.addEventListener('change', function () { change(box.value); });
        g.el.panel.appendChild(row);
    }

    function checkRow(g, label, name) {
        var row = tpl('dg-setting-check', { text: label }), box = slot(row, 'box');
        box.checked = g.prefs[name];
        box.addEventListener('change', function () { setPref(g, name, box.checked); });
        g.el.panel.appendChild(row);
    }

    function drawSettings(g) {
        var S = g.S, X = S.texts, T = g.T;
        if (g.pane) selectRow(g, X.readingPane, [['off', X.paneOff], ['side', X.paneSide]], g.prefs.pane, function (v) {
            setPref(g, 'pane', v);
            if (v === 'off') { closePane(g); return; }
            var item = g.cursor >= 0 ? Grid.rowAt(g, g.cursor) : null;
            if (paneOn(g, item)) showPane(g, item);
        });
        selectRow(g, T.density, [['comfortable', T.comfortable], ['compact', T.compact]], g.state.density, function (v) { Grid.setDensity(g, v); });
        var sizes = S.pageSizes.map(function (n) { return [String(n), String(n)]; });
        selectRow(g, T.pageSize, sizes, String(g.cfg.pageSize), function (v) { changePageSize(g, parseInt(v, 10) || g.cfg.pageSize); });
        if (S.markReadAction) checkRow(g, X.markRead, 'markRead');
        if (S.confirmAction) checkRow(g, X.confirm, 'confirm');
        if (g.cfg.keys && g.cfg.keys.length) checkRow(g, X.shortcuts, 'keys');
        Grid.choice(g, T.columns, function () { Grid.openPanel(g, 'columns'); });   // the columns to show and to freeze have a panel of their own
    }

    Object.assign(Grid, {
        setUpPrefs: setUpPrefs, loadPrefs: loadPrefs, setUpPageSize: setUpPageSize, previewOf: previewOf, paneOn: paneOn, showPane: showPane,
        closePane: closePane, paneButton: paneButton, setUpPane: setUpPane, drawSettings: drawSettings
    });
})();
