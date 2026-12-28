// Search and filters of a data grid (pems-grid.js) outside its columns: the search box, the chips of the filters in use and the facets, the values of one
// column with their counts in the footer.
(function () {
    'use strict';

    var Dom = window.PemsDom, tpl = Dom.tpl, slot = Dom.slot;
    var Grid = window.PemsGridParts = window.PemsGridParts || {};

    // ---- the search box; with icon tools it is a pop-up behind its button

    function setUpSearch(g) {
        var box = g.el.search, wrap = box.parentElement, timer;
        if (!g.look.searchIcon) { wrap.parentElement.insertBefore(box, wrap); wrap.remove(); }   // the plain search box has no icon
        if (!g.singleRow && g.look.iconTools) {
            var text = { title: g.T.search, 'aria-label': g.T.search };
            g.searchWrap = wrap;
            wrap.classList.add('pems-grid__search-pop');
            wrap.hidden = true;
            g.el.searchBtn = slot(tpl('dg-search-btn', { button: { attrs: text } }), 'button');
            g.el.tools.insertBefore(g.el.searchBtn, g.el.tools.firstChild);
        }
        function markSearch() { if (g.el.searchBtn) g.el.searchBtn.classList.toggle('has-query', !!box.value.trim()); }
        box.value = g.state.search;
        markSearch();
        box.addEventListener('input', function () {
            markSearch();
            clearTimeout(timer);
            timer = setTimeout(function () { g.state.search = box.value.trim(); Grid.reload(g); }, Grid.FILTER_DELAY);
        });
    }

    function press(button, on) { button.setAttribute('aria-pressed', on ? 'true' : 'false'); button.classList.toggle('is-active', on); }

    /** Closes what is open over the list, except the named one: panel, search or pageFilters. */
    function closePopovers(g, except) {
        if (except !== 'panel') g.el.panel.hidden = true;
        if (except !== 'search' && g.searchWrap && !g.searchWrap.hidden) { g.searchWrap.hidden = true; press(g.el.searchBtn, false); }
        if (except !== 'pageFilters' && g.pageFilters && !g.pageFilters.hidden) { g.pageFilters.hidden = true; press(g.el.pageFiltersBtn, false); }
    }

    function openSearch(g) {
        if (g.searchWrap) { closePopovers(g, 'search'); g.searchWrap.hidden = false; press(g.el.searchBtn, true); }
        g.el.search.focus();
        g.el.search.select();
    }

    function toggleSearch(g) { if (g.searchWrap.hidden) openSearch(g); else closePopovers(g); }

    function togglePageFilters(g) {
        var open = g.pageFilters.hidden;
        closePopovers(g, 'pageFilters');
        g.pageFilters.hidden = !open;
        press(g.el.pageFiltersBtn, open);
    }

    // ---- the chips: one per filter in use, and their number on the Filters button

    function drawChips(g) {
        var filters = g.state.filters, box = g.el.chips, keys = Object.keys(filters).filter(function (k) { return String(filters[k] || '').trim() !== ''; });
        if (keys.length) g.el.filtersBtn.setAttribute('data-count', String(keys.length)); else g.el.filtersBtn.removeAttribute('data-count');
        box.hidden = !keys.length;
        box.textContent = '';
        keys.forEach(function (k) {
            var column = g.cols.filter(function (c) { return c.key === k; })[0];
            var chip = tpl('dg-chip', { text: (column ? column.header : k) + ': ' + filters[k], remove: { attrs: { 'aria-label': g.T.delete } } });
            slot(chip, 'remove').addEventListener('click', function () {
                delete g.state.filters[k];
                Grid.showFilter(g, k);
                Grid.reload(g);
            });
            box.appendChild(chip);
        });
    }

    // ---- the facets, declared by the screen: facets { field: the column they filter, source: a data source of this site whose rows carry it and a count }.
    // A facet writes its value as a typed column filter does, so the query, the filter input and the chip show it, and the facets follow the filter.

    function setUpFacets(g) {
        var facets = g.cfg.facets, box = g.el.facets, rows = [], drawn = null;
        if (g.singleRow || !facets || !facets.field || !Dom.isLocal(facets.source)) return;

        function active() {
            var v = g.state.filters[facets.field];
            return String((v && typeof v === 'object' ? v.value : v) || '').trim();   // an older saved view keeps an object
        }
        function pickFacet(value) {
            if (!value || active() === value) delete g.state.filters[facets.field]; else g.state.filters[facets.field] = value;
            Grid.showFilter(g, facets.field);
            drawFacets();
            Grid.reload(g, true);
        }
        function chip(value, label, count) {
            var node = tpl('dg-facet-chip', { label: label, count: String(count) }), button = slot(node, 'btn');
            button.classList.toggle('is-active', value === active());
            button.addEventListener('click', function () { pickFacet(value); });
            box.appendChild(node);
        }
        function drawFacets() {
            if (!rows.length || (drawn === active() && box.childElementCount)) return;
            drawn = active();
            box.textContent = '';
            chip('', g.T.all || 'All', rows.reduce(function (sum, r) { return sum + (r.count || 0); }, 0));
            rows.forEach(function (r) { var v = Dom.text(r[facets.field]); if (v) chip(v, v, r.count); });
            box.hidden = false;
        }

        g.root.pemsRefreshFacets = drawFacets;
        Dom.getJson(Dom.withQuery(facets.source, 'page=1&pageSize=100'))
            .then(function (d) { rows = (d && d.items) || []; drawFacets(); })
            .catch(function () { /* no answer: the list has no facets */ });
    }

    Object.assign(Grid, {
        setUpSearch: setUpSearch, press: press, closePopovers: closePopovers, openSearch: openSearch, toggleSearch: toggleSearch, togglePageFilters:
        togglePageFilters, drawChips: drawChips, setUpFacets: setUpFacets
    });
})();
