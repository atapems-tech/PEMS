// What a data grid (pems-grid.js) takes from the page into its own toolbar and footer. An element is taken once (data-pems-docked) and only when it stands
// before the grid.
(function () {
    'use strict';

    var Dom = window.PemsDom;
    var Grid = window.PemsGridParts = window.PemsGridParts || {};

    function take(el) { el.setAttribute('data-pems-docked', '1'); return el; }
    function isBefore(el, g) { return !!(el.compareDocumentPosition(g.root) & Node.DOCUMENT_POSITION_FOLLOWING); }

    /** The part of the page a grid belongs to: its column of a mailbox page, else the page. */
    function around(g) { return g.root.closest('.pems-mailbox__main, main') || document; }

    function showTool(button, text) { button.hidden = false; Grid.name(button, text); }

    // ---- type minimal: the page filters behind a button, the one-row count strip in the footer, the create button in the toolbar

    function dockPageFilters(g, host) {
        var filters = host.querySelector('.pems-page-filters:not([data-pems-docked])');
        if (!filters || !isBefore(filters, g)) return;
        g.pageFilters = take(filters);
        filters.classList.add('pems-grid__pf-pop');
        filters.hidden = true;
        g.shell.insertBefore(filters, g.el.toolbar.nextSibling);
        showTool(g.el.pageFiltersBtn, g.T.filter || 'Filters');
        var fields = Array.prototype.slice.call(filters.querySelectorAll('input:not([type="hidden"]):not([type="submit"]), select'));
        var used = fields.filter(function (f) { return String(f.value || '').trim() !== ''; }).length;
        if (used) g.el.pageFiltersBtn.setAttribute('data-count', String(used));
    }

    // a one-row grid with an actions column is an action bar, never a summary strip; its rows may not be there yet, so its definition says it
    function isActionStrip(grid) {
        if (grid.classList.contains('pems-grid--action-bar')) return true;
        try {
            return JSON.parse(grid.getAttribute('data-config')).columns.some(function (c) { return c.type === 'actions'; });
        } catch (e) { return false; }
    }

    function dockSummary(g, host) {
        var strip = host.querySelector('.pems-grid--single-row:not([data-pems-docked])');
        if (!strip || strip === g.root || isActionStrip(strip) || !isBefore(strip, g)) return;
        take(strip).classList.add('pems-grid__summary-dock');
        g.shell.appendChild(strip);
        if (!Grid.lookOf(strip.getAttribute('data-pems-variant')).summaryToggle) return;
        strip.hidden = true;   // a collapsible strip starts behind its button
        g.summary = strip;
        showTool(g.el.summaryBtn, g.T.summary || 'Summary counts');
    }

    /** How the form of the create link opens is the form's own setting, applied by pems-dialog.js for every form link, never here. */
    function dockCreateLink(g) {
        var link = document.querySelector('main section > a.btn[href^="/f/"]:not([data-pems-docked])');
        if (!link) return;
        take(link).classList.add('btn-sm', 'pems-grid__create-btn');
        g.el.tools.appendChild(link);
    }

    function dockPage(g) {
        var host = g.root.parentElement;
        if (g.singleRow || !host || !g.look.dock) return;
        dockPageFilters(g, host);
        dockSummary(g, host);
        dockCreateLink(g);
    }

    // ---- dockLinks { from: the ids of the regions with the links, to: "toolbar" (default) or "nav", nav: the id of the nav strip, icons: one name per link:
    // a Bootstrap icon, or plus, excel, upload, link }. A link without an icon keeps its text; one with an icon keeps it as its label.

    function dressLink(a, icon) {
        a.classList.add('btn', 'btn-sm', 'btn-outline-secondary');
        if (!icon) return;
        Grid.name(a, Dom.linkLabel(a));
        a.classList.add('pems-grid__tool-icon');
        a.textContent = '';
        if (icon.indexOf('bi-') === 0) { a.appendChild(Grid.icon(icon)); return; }
        a.classList.add('pems-grid__footer-icon');
        a.setAttribute('data-icon', icon);
    }

    function dockLinks(g) {
        var dock = g.cfg.dockLinks;
        if (g.singleRow || !dock || !dock.from) return;
        var nav = dock.to === 'nav' ? document.getElementById(dock.nav || 'nav') : null, icons = (dock.icons || []).slice();
        String(dock.from).split(',').forEach(function (id) {
            var region = document.getElementById(id.trim()), links = region ? Array.prototype.slice.call(region.querySelectorAll('a')) : [];
            if (!links.length || region.hasAttribute('data-pems-docked')) return;
            take(region);
            links.forEach(function (a) { dressLink(a, String(icons.shift() || '')); });
            if (nav) { region.classList.add('pems-nav-actions'); nav.appendChild(region); return; }
            links.forEach(function (a) { g.el.tools.appendChild(a); });
            region.hidden = true;
        });
    }

    // ---- the view switcher, the navigation strip and the one-button forms before the grid

    function dockSwitcher(g) {
        var nav = around(g).querySelector('.pems-sidenav[data-pems-variant="segmented"]:not([data-pems-docked])');
        if (!nav || !isBefore(nav, g)) return;
        take(nav).classList.add('pems-grid__view-switch');
        nav.querySelectorAll('a.pems-sidenav__item').forEach(function (a) {
            var text = a.textContent.trim();
            ['title', 'aria-label'].forEach(function (name) { if (text && !a.getAttribute(name)) a.setAttribute(name, text); });
        });
        g.el.toolbar.insertBefore(nav, g.el.tools);
    }

    function dockStrip(g) {
        var strip = around(g).querySelector(':is(.pems-content-blocks, .pems-sidenav)[data-pems-variant="toolbar-strip"]:not([data-pems-docked])');
        if (!strip || !isBefore(strip, g)) return;
        take(strip).classList.add('pems-grid__nav-strip');
        g.el.toolbar.insertBefore(strip, g.el.toolbar.firstChild);
    }

    function dockForms(g) {
        around(g).querySelectorAll('form[action^="/a/"]:not([data-pems-docked])').forEach(function (form) {
            var button = form.querySelector('button[type="submit"]');
            if (!button || !isBefore(form, g)) return;
            take(form).classList.add('d-inline-flex', 'm-0');
            button.classList.add('btn-sm', 'pems-grid__create-btn');
            g.el.tools.appendChild(form);
        });
    }

    function dockNavigation(g) {
        if (g.singleRow) return;
        if (g.look.iconTools) dockSwitcher(g);
        dockStrip(g);
        if (g.look.iconTools) dockForms(g);
    }

    Object.assign(Grid, { dockPage: dockPage, dockLinks: dockLinks, dockNavigation: dockNavigation });
})();
