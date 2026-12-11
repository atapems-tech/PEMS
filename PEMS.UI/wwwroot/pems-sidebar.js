// همان رفتارهای سایدبار قدیمی: چرخش Chevron، باز/بسته با Enter/Space، Tooltip برای حالت Icon-Rail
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

// SCRUM-1249: collapsible mailbox / cartable side rail (remembered per user in localStorage)
(function () {
    function initMailboxRails() {
        var KEY = 'pems.mailbox.rail.collapsed';
        var isRtl = (document.documentElement.getAttribute('dir') || '').toLowerCase() === 'rtl';
        var isFa = (document.documentElement.getAttribute('lang') || '').toLowerCase().indexOf('fa') === 0;
        var labelCollapse = isFa ? 'جمع کردن منوی کارتابل' : 'Collapse side panel';
        var labelExpand = isFa ? 'باز کردن منوی کارتابل' : 'Expand side panel';

        document.querySelectorAll('.pems-mailbox').forEach(function (box) {
            var rail = box.querySelector(':scope > .pems-mailbox__rail');
            if (!rail || rail.querySelector('.pems-mailbox__rail-toggle')) return;

            // SCRUM-1280: the button is the shell's mailbox-rail-toggle script template (pems-template.js), not built here
            if (!window.PemsTemplate) return;
            var btn = window.PemsTemplate.clone('mailbox-rail-toggle');
            var icon = btn.querySelector('[data-slot="icon"]');

            function apply(collapsed) {
                box.classList.toggle('is-rail-collapsed', collapsed);
                btn.setAttribute('aria-expanded', collapsed ? 'false' : 'true');
                var tip = collapsed ? labelExpand : labelCollapse;
                btn.setAttribute('aria-label', tip);
                btn.setAttribute('title', tip);
                icon.className = 'bi ' + (collapsed
                    ? (isRtl ? 'bi-chevron-double-left' : 'bi-chevron-double-right')
                    : (isRtl ? 'bi-chevron-double-right' : 'bi-chevron-double-left'));
            }

            rail.querySelectorAll('.pems-sidenav__item').forEach(function (a) {
                if (!a.hasAttribute('title')) {
                    var txt = (a.querySelector('.pems-sidenav__label span') || a).textContent.trim();
                    if (txt) a.setAttribute('title', txt);
                }
            });

            var saved = false;
            try { saved = localStorage.getItem(KEY) === '1'; } catch (e) { /* ignore */ }
            apply(saved);

            btn.addEventListener('click', function () {
                var next = !box.classList.contains('is-rail-collapsed');
                apply(next);
                try { localStorage.setItem(KEY, next ? '1' : '0'); } catch (e) { /* ignore */ }
            });

            rail.insertBefore(btn, rail.firstChild);
        });

        // SCRUM-1249: collapsible parent nodes in hierarchical side-panel-nav lists (e.g. parent/child tags)
        var TREE_KEY = 'pems.sidenav.collapsed';
        var collapsedMap = {};
        try { collapsedMap = JSON.parse(localStorage.getItem(TREE_KEY) || '{}') || {}; } catch (e) { collapsedMap = {}; }

        function depthOf(li) {
            var a = li && li.querySelector(':scope > .pems-sidenav__item');
            if (!a) return 0;
            var m = a.className.match(/pems-sidenav__item--d(\d)/);
            return m ? parseInt(m[1], 10) : 0;
        }

        document.querySelectorAll('.pems-sidenav__list').forEach(function (ul) {
            var items = Array.prototype.slice.call(ul.children).filter(function (el) { return el.tagName === 'LI'; });
            if (!items.some(function (li) { return depthOf(li) > 0; })) return;

            items.forEach(function (li, idx) {
                var d = depthOf(li);
                var descendants = [];
                for (var j = idx + 1; j < items.length; j++) {
                    if (depthOf(items[j]) > d) descendants.push(items[j]);
                    else break;
                }
                if (!descendants.length || li.querySelector(':scope > .pems-sidenav__tree-toggle')) return;

                li.classList.add('pems-sidenav__li--branch');
                var link = li.querySelector(':scope > .pems-sidenav__item');
                var labelTxt = link ? (link.querySelector('.pems-sidenav__label span:not(.pems-sidenav__dot)') || link).textContent.trim() : '';
                var nodeKey = (link && link.getAttribute('href')) || labelTxt;
                var toggle = document.createElement('button');
                toggle.type = 'button';
                toggle.className = 'pems-sidenav__tree-toggle';
                var tip = (isFa ? 'باز یا بسته کردن: ' : 'Expand or collapse: ') + labelTxt;
                toggle.setAttribute('aria-label', tip);
                toggle.setAttribute('title', tip);
                var ic = document.createElement('i');
                ic.className = 'bi bi-chevron-down';
                ic.setAttribute('aria-hidden', 'true');
                toggle.appendChild(ic);
                li.insertBefore(toggle, li.firstChild);

                function setCollapsed(isCol) {
                    toggle.setAttribute('aria-expanded', isCol ? 'false' : 'true');
                    descendants.forEach(function (child) { child.hidden = isCol; });
                }

                var hasActiveChild = descendants.some(function (c) { return !!c.querySelector('.pems-sidenav__item--active'); });
                setCollapsed(!hasActiveChild && !!collapsedMap[nodeKey]);

                toggle.addEventListener('click', function (e) {
                    e.preventDefault();
                    e.stopPropagation();
                    var nextCol = toggle.getAttribute('aria-expanded') === 'true';
                    setCollapsed(nextCol);
                    if (nextCol) collapsedMap[nodeKey] = 1; else delete collapsedMap[nodeKey];
                    try { localStorage.setItem(TREE_KEY, JSON.stringify(collapsedMap)); } catch (err) { /* ignore */ }
                });
            });
        });
    }
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', initMailboxRails);
    else initMailboxRails();
})();
