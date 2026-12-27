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

    // What can be folded in the side navigation of a page; the browser remembers it.
    // ---- the rail of a mailbox page: a button folds it to its icons

    var RAIL_KEY = 'pems.mailbox.rail.collapsed', TREE_KEY = 'pems.sidenav.collapsed';

    // the browser may refuse the storage: then nothing is remembered
    function remembered(key) { try { return localStorage.getItem(key); } catch (e) { return null; } }
    function remember(key, value) { try { localStorage.setItem(key, value); } catch (e) { /* not remembered */ } }

    function initRail(box) {
        var rail = box.querySelector(':scope > .pems-mailbox__rail');
        if (!rail || rail.querySelector('.pems-mailbox__rail-toggle') || !window.PemsTemplate) return;
        var btn = window.PemsTemplate.clone('mailbox-rail-toggle'), icon = btn.querySelector('[data-slot="icon"]');
        var isRtl = document.documentElement.dir.toLowerCase() === 'rtl';

        function apply(collapsed) {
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
        apply(remembered(RAIL_KEY) === '1');
        btn.addEventListener('click', function () {
            var next = !box.classList.contains('is-rail-collapsed');
            apply(next);
            remember(RAIL_KEY, next ? '1' : '0');
        });
        rail.insertBefore(btn, rail.firstChild);
    }

    // ---- lists with levels (parent and child tags): a node with children gets a button that folds them

    function depthOf(li) {
        var a = li.querySelector(':scope > .pems-sidenav__item'), level = a && a.className.match(/pems-sidenav__item--d(\d)/);
        return level ? +level[1] : 0;
    }

    function initBranch(li, descendants, folded) {
        var link = li.querySelector(':scope > .pems-sidenav__item'), toggle = window.PemsTemplate.clone('sidenav-tree-toggle');
        var label = link ? (link.querySelector('.pems-sidenav__label span:not(.pems-sidenav__dot)') || link).textContent.trim() : '';
        var isFa = document.documentElement.lang.toLowerCase().indexOf('fa') === 0, key = (link && link.getAttribute('href')) || label;
        var tip = (isFa ? 'باز یا بسته کردن: ' : 'Expand or collapse: ') + label;
        li.classList.add('pems-sidenav__li--branch');
        toggle.setAttribute('aria-label', tip);
        toggle.setAttribute('title', tip);
        li.insertBefore(toggle, li.firstChild);

        function fold(on) {
            toggle.setAttribute('aria-expanded', on ? 'false' : 'true');
            descendants.forEach(function (child) { child.hidden = on; });
        }
        // the branch of the page in view is always open
        fold(!!folded[key] && !descendants.some(function (c) { return c.querySelector('.pems-sidenav__item--active'); }));
        toggle.addEventListener('click', function (e) {
            var on = toggle.getAttribute('aria-expanded') === 'true';
            e.preventDefault();
            e.stopPropagation();
            fold(on);
            if (on) folded[key] = 1; else delete folded[key];
            remember(TREE_KEY, JSON.stringify(folded));
        });
    }

    function initTree(ul, folded) {
        var items = Array.prototype.filter.call(ul.children, function (el) { return el.tagName === 'LI'; });
        items.forEach(function (li, i) {
            var end = i + 1;
            while (end < items.length && depthOf(items[end]) > depthOf(li)) end++;
            if (end > i + 1 && !li.querySelector(':scope > .pems-sidenav__tree-toggle')) initBranch(li, items.slice(i + 1, end), folded);
        });
    }

    function initSideNavigation() {
        var folded = {};
        document.querySelectorAll('.pems-mailbox').forEach(initRail);
        if (!window.PemsTemplate) return;
        try { folded = JSON.parse(remembered(TREE_KEY)) || {}; } catch (e) { /* a broken value folds nothing */ }
        document.querySelectorAll('.pems-sidenav__list').forEach(function (ul) { initTree(ul, folded); });
    }
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', initSideNavigation);
    else initSideNavigation();
})();
