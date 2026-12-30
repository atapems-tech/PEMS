// The sidebar of the shell: the chevron of a section turns when it opens, Enter and Space open it, and every entry has a tooltip for the narrow rail.
(function () {
    'use strict';

    document.querySelectorAll('.pems-sidebar .nav-section-title').forEach(function (title) {
        var target = document.querySelector(title.getAttribute('data-bs-target'));
        var chevron = title.querySelector('.nav-section-chevron');
        if (target && chevron) {
            target.addEventListener('show.bs.collapse', function () { chevron.classList.add('rotated'); });
            target.addEventListener('hide.bs.collapse', function () { chevron.classList.remove('rotated'); });
        }
        title.addEventListener('keydown', function (e) {
            if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); title.click(); }
        });
    });
    document.querySelectorAll('.pems-sidebar .nav-link, .pems-sidebar .nav-section-title').forEach(function (el) {
        if (!el.hasAttribute('title')) {
            var label = el.querySelector('.nav-label, span');
            var text = (label ? label.textContent : el.textContent).trim();
            if (text) el.setAttribute('title', text);
        }
    });

    // ---- the rail of a mailbox page: a button folds it to its icons

    var RAIL_KEY = 'pems.mailbox.rail.collapsed', TREE_KEY = 'pems.sidenav.collapsed';

    // the browser may refuse the storage: then nothing is remembered
    function remembered(key) { try { return localStorage.getItem(key); } catch (e) { return null; } }
    function rememberState(key, value) { try { localStorage.setItem(key, value); } catch (e) { /* not remembered */ } }

    function initRail(box) {
        var rail = box.querySelector(':scope > .pems-mailbox__rail');
        if (!rail || rail.querySelector('.pems-mailbox__rail-toggle') || !window.PemsTemplate) return;
        var btn = window.PemsTemplate.clone('mailbox-rail-toggle'), icon = btn.querySelector('[data-slot="icon"]');
        var isRtl = document.documentElement.dir.toLowerCase() === 'rtl';

        function applyRail(collapsed) {
            box.classList.toggle('is-rail-collapsed', collapsed);
            btn.setAttribute('aria-expanded', collapsed ? 'false' : 'true');
            var tip = btn.getAttribute(collapsed ? 'data-label-expand' : 'data-label-collapse');
            btn.setAttribute('aria-label', tip);
            btn.setAttribute('title', tip);
            icon.className = 'bi bi-chevron-double-' + (collapsed === isRtl ? 'left' : 'right');
        }

        rail.querySelectorAll('.pems-sidenav__item:not([title])').forEach(function (a) {
            var text = (a.querySelector('.pems-sidenav__label span') || a).textContent.trim();
            if (text) a.setAttribute('title', text);
        });
        applyRail(remembered(RAIL_KEY) === '1');
        btn.addEventListener('click', function () {
            var next = !box.classList.contains('is-rail-collapsed');
            applyRail(next);
            rememberState(RAIL_KEY, next ? '1' : '0');
        });
        rail.insertBefore(btn, rail.firstChild);
    }

    // ---- lists with levels (parent and child tags): a node with children gets a button that folds them

    function depthOf(li) {
        var a = li.querySelector(':scope > .pems-sidenav__item'), level = a && a.className.match(/pems-sidenav__item--d(\d)/);
        return level ? +level[1] : 0;
    }

    /** Hides what stands under a folded entry, on every level: an entry that opens shows its own, but not what is folded further down. */
    function drawLevels(items) {
        var under = Infinity;   // the level of the folded entry above
        items.forEach(function (li) {
            var depth = depthOf(li), toggle = li.querySelector(':scope > .pems-sidenav__tree-toggle');
            if (depth <= under) under = Infinity;
            li.hidden = depth > under;
            if (!li.hidden && toggle && toggle.getAttribute('aria-expanded') === 'false') under = depth;
        });
    }

    function initBranch(li, descendants, folded, draw) {
        var link = li.querySelector(':scope > .pems-sidenav__item'), toggle = window.PemsTemplate.clone('sidenav-tree-toggle');
        var label = link ? (link.querySelector('.pems-sidenav__label span:not(.pems-sidenav__dot)') || link).textContent.trim() : '';
        var key = (link && link.getAttribute('href')) || label;
        var tip = (li.closest('.pems-sidenav').getAttribute('data-pems-fold') || '{0}').replace('{0}', function () { return label; });
        li.classList.add('pems-sidenav__li--branch');
        toggle.setAttribute('aria-label', tip);
        toggle.setAttribute('title', tip);
        li.insertBefore(toggle, li.firstChild);

        function fold(on) { toggle.setAttribute('aria-expanded', on ? 'false' : 'true'); }
        // the branch of the page in view is always open
        fold(!!folded[key] && !descendants.some(function (c) { return c.querySelector('.pems-sidenav__item--active'); }));
        toggle.addEventListener('click', function (e) {
            var on = toggle.getAttribute('aria-expanded') === 'true';
            e.preventDefault();
            e.stopPropagation();
            fold(on);
            draw();
            if (on) folded[key] = 1; else delete folded[key];
            rememberState(TREE_KEY, JSON.stringify(folded));
        });
    }

    function initTree(ul, folded) {
        var items = Array.prototype.filter.call(ul.children, function (el) { return el.tagName === 'LI'; });
        function draw() { drawLevels(items); }
        items.forEach(function (li, i) {
            var end = i + 1;
            while (end < items.length && depthOf(items[end]) > depthOf(li)) end++;
            if (end > i + 1 && !li.querySelector(':scope > .pems-sidenav__tree-toggle')) initBranch(li, items.slice(i + 1, end), folded, draw);
        });
        draw();
    }

    // ---- the search box over the items: what holds the typed text stays, and what it stands under

    var typed = {};   // by the id of the list, so a list that is read again keeps what was searched

    function textOf(value) { return window.PemsDom.normalize(value || ''); }

    function filterItems(nav, box) {
        var items = Array.prototype.slice.call(nav.querySelectorAll('.pems-sidenav__list > li')), asked = textOf(box.value), under = 0, found = 0;
        typed[nav.id] = box.value;
        nav.classList.toggle('pems-sidenav--searched', !!asked);
        items.reverse().forEach(function (li) {
            var stays = under > depthOf(li) || textOf(li.textContent).indexOf(asked) >= 0;
            li.classList.toggle('pems-sidenav__li--out', !stays);
            if (stays) { under = depthOf(li); found++; }
        });
        nav.querySelector('[data-pems-nav-none]').hidden = found > 0 || !items.length;
    }

    function initSearch(nav) {
        var box = nav.querySelector('[data-pems-nav-search]');
        if (!box || box.pemsSearch) return;
        box.pemsSearch = true;
        box.value = typed[nav.id] || '';
        box.addEventListener('input', function () { filterItems(nav, box); });
        box.addEventListener('keydown', function (e) {
            var first = e.key === 'Enter' && box.value && nav.querySelector('.pems-sidenav__list > li:not(.pems-sidenav__li--out) > a');
            if (first) { e.preventDefault(); first.click(); }
        });
        if (box.value) filterItems(nav, box);
    }

    function initNav(nav) {
        var folded = {}, list = nav.querySelector('.pems-sidenav__list');
        try { folded = JSON.parse(remembered(TREE_KEY)) || {}; } catch (e) { /* a broken value folds nothing */ }
        if (list && window.PemsTemplate) initTree(list, folded);
        initSearch(nav);
    }

    // this script runs before the shared helpers are there, so it starts when the page is read
    function initSideNavigation() {
        document.querySelectorAll('.pems-mailbox').forEach(initRail);
        window.PemsDom.mount('.pems-sidenav', initNav);   // also a list that is read again after a save
    }
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', initSideNavigation);
    else initSideNavigation();
})();
