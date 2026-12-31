// The keyboard shortcuts of a data grid (pems-grid.js), from cfg.keys: a key runs a row action of the cursor row, follows a link or gives a command.
// The first grid of a page with keys owns the keyboard.
(function () {
    'use strict';

    var Grid = window.PemsGridParts = window.PemsGridParts || {};

    var TYPING = 'input, textarea, select, [contenteditable=""], [contenteditable="true"]';
    var PRESSED = 'a[href], button, summary';
    var DIALOGS = 'dialog[open], .modal.show, [role="dialog"], [aria-modal="true"]';

    function moveCursor(g, step) {
        if (!g.total) return;
        g.cursor = Math.max(0, Math.min(g.total - 1, g.cursor < 0 ? 0 : g.cursor + step));
        var list = g.el.scroller, height = Grid.rowHeight(g), top = g.cursor * height;
        if (top < list.scrollTop) list.scrollTop = top;
        else if (top + height > list.scrollTop + list.clientHeight) list.scrollTop = top + height - list.clientHeight;
        Grid.draw(g);
        var item = g.pane && !g.pane.hidden ? Grid.rowAt(g, g.cursor) : null;   // an open reading pane follows the cursor
        if (Grid.paneOn(g, item)) { Grid.markRead(g, item); Grid.showPane(g, item); }
    }

    // each command says whether it did something; a command that needs a row does nothing without one, and the key stays the browser's
    var COMMANDS = {
        next: function (g) { moveCursor(g, 1); },
        prev: function (g) { moveCursor(g, -1); },
        select: function (g, item) {
            if (!item || !g.cfg.selectable) return false;
            Grid.select(g, Grid.idOf(g, item), !g.selection[Grid.idOf(g, item)]);
        },
        open: function (g, item) {
            if (!item || (!Grid.rowTarget(g, item) && !Grid.paneOn(g, item))) return false;
            Grid.openRow(g, item, g.cursor);
        },
        search: function (g) { Grid.openSearch(g); },
        density: function (g) { Grid.setDensity(g, g.state.density === 'compact' ? 'comfortable' : 'compact'); },
        clear: function (g) {
            Grid.closePopovers(g);
            Grid.closePane(g);
            Grid.clearSelection(g);
            g.cursor = -1;
            Grid.draw(g);
        },
        help: function (g) { Grid.openPanel(g, 'keys'); }
    };

    function runAction(g, key, item) {
        var a = Grid.rowAction(g, key);
        if (!a || !item || !Grid.holds(a.showWhen, item)) return false;
        if (a.method === 'post') Grid.runRowAction(g, a, item); else window.location.href = Grid.actionUrl(g, a, item);
    }

    function runKey(g, k) {
        var item = g.cursor >= 0 ? Grid.rowAt(g, g.cursor) : null;
        if (COMMANDS[k.command]) return COMMANDS[k.command](g, item);
        if (k.href) { window.location.href = k.href; return true; }
        return k.action ? runAction(g, k.action, item) : false;
    }

    /** True when the pressed key is this one; by its place too, so the shortcuts work with a Persian keyboard. */
    function isKey(key, e) {
        if (key === e.key) return true;
        if (key === '/' || key === '?') return e.code === 'Slash' && e.shiftKey === (key === '?');
        return key.length === 1 && (key.toLowerCase() === e.key.toLowerCase() || (/^[a-z]$/i.test(key) && e.code === 'Key' + key.toUpperCase()));
    }

    function isOpenDialog() {
        return Array.prototype.some.call(document.querySelectorAll(DIALOGS), function (d) { return d.offsetParent !== null || d.getClientRects().length > 0; });
    }

    /** True when the focused thing takes the key itself: a field every key, a link or a button Enter and Space. */
    function takesKey(at, key) {
        if (at.isContentEditable || !at.closest) return !!at.isContentEditable;
        return !!(at.closest(TYPING) || ((key === 'Enter' || key === ' ') && at.closest(PRESSED)));
    }

    function setUpKeys(g) {
        var keys = g.cfg.keys, page = document.documentElement;
        if (!keys || !keys.length || page.hasAttribute('data-pems-grid-keys')) return;
        page.setAttribute('data-pems-grid-keys', g.root.id || '');
        document.addEventListener('keydown', function (e) {
            if (e.ctrlKey || e.metaKey || e.altKey || e.defaultPrevented || !g.prefs.keys) return;
            var at = e.target;
            if (at === g.el.search && e.key === 'Escape') { at.blur(); Grid.closePopovers(g); e.preventDefault(); return; }
            if (takesKey(at, e.key) || isOpenDialog()) return;
            var k = keys.filter(function (x) { return isKey(x.key, e); })[0];
            if (k && runKey(g, k) !== false) e.preventDefault();
        });
    }

    Object.assign(Grid, { setUpKeys: setUpKeys, isKey: isKey, takesKey: takesKey });
})();
