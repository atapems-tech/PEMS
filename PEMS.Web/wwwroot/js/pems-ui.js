/* Two behaviours of the whole page. Names, icons and scroll boxes are written by the component that draws the thing; nothing is repaired here. */
(function () {
    'use strict';

    /* 1) Bootstrap menus are placed in the window (Popper's fixed strategy), so no card or scroll box cuts them off. No page sets this itself. */
    function configureDropdowns() {
        var bs = window.bootstrap;
        if (!bs || !bs.Dropdown || !bs.Dropdown.Default || bs.Dropdown.Default.pemsFixed) return;
        var previous = bs.Dropdown.Default.popperConfig;
        bs.Dropdown.Default.popperConfig = function (defaults) {
            var base = typeof previous === 'function' ? previous(defaults) : (previous || defaults);
            return Object.assign({}, base, { strategy: 'fixed' });
        };
        bs.Dropdown.Default.pemsFixed = true;   // a second start must not wrap the function twice
    }

    /* 2) A post that comes back to the same page opens the tabs that were open: within 20 seconds, never over an address with a #hash, and never
          over a tab the server opened because of an error. */
    var TAB_KEY = 'pems.tabs.v2';
    function rememberTabsOnSubmit() {
        document.addEventListener('submit', function (e) {
            var f = e.target;
            if (!f || !f.method || String(f.method).toLowerCase() !== 'post') return;
            var shown = document.querySelectorAll('[data-pems-tabs] [role="tab"][aria-selected="true"]');
            var open = Array.prototype.map.call(shown, function (t) { return t.id; });
            if (!open.length) return;
            var state = JSON.stringify({ path: location.pathname, tabs: open, at: Date.now() });
            try { sessionStorage.setItem(TAB_KEY, state); } catch (x) { /* storage unavailable */ }
        }, true);
    }
    function restoreTabs() {
        var raw = null;
        try { raw = sessionStorage.getItem(TAB_KEY); sessionStorage.removeItem(TAB_KEY); } catch (x) { return; }
        if (!raw || location.hash || document.querySelector('.pems-field__error')) return;
        var s; try { s = JSON.parse(raw); } catch (x) { return; }
        if (!s || s.path !== location.pathname || !s.tabs || Date.now() - s.at > 20000) return;
        s.tabs.forEach(function (id) {
            var tab = document.getElementById(id);
            if (tab && !tab.hidden && tab.getAttribute('aria-selected') !== 'true') tab.click();
        });
    }

    function startPage() { configureDropdowns(); rememberTabsOnSubmit(); restoreTabs(); }
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', startPage); else startPage();
})();
