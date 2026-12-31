// PEMS.UI tree select. A field that picks one node of a large tree (functional location, organization unit, PBS, equipment) without loading the tree:
// <div data-pems-tree-select data-url="/x/functional-location-tree-nodes"> written by pems-field for a select field with a tree (FieldDescriptor.Tree).
//   GET url?parentId=&q=&page=  ->  { items: [{ value, text, sub?, hasChildren }], hasMore }      (the server applies the user's permissions)
//   No parentId: the roots. A level is read 20 nodes at a time ("more" asks the next page). A search of two characters or more is a flat list over the whole
//   tree.
// Keyboard (WAI-ARIA tree): Down/Up move, Right opens or enters a node, Left closes or goes to the parent, Home/End, Enter or Space picks, Escape closes.
// The picked id goes to the hidden input (a "change" event bubbles) and its text to the button. Texts are the page's own (data-loading, data-no-results,
// data-error, data-more, data-placeholder).
(function () {
    'use strict';

    var Dom = window.PemsDom, tpl = Dom.tpl;

    var SEARCH_MIN = 2;
    var DELAY = 300;

    // ---- one field `s`: its elements and the number of the last request, so that a late answer never overwrites a newer list

    function treeParts(root) {
        function treePart(name) { return root.querySelector('.pems-tree-select__' + name); }
        return {
            root: root, url: root.getAttribute('data-url'), hidden: root.querySelector('[data-pems-tree-select-value]'),
            button: treePart('button'), panel: treePart('panel'), search: treePart('search'), tree: treePart('tree'), status: treePart('status'),
            loaded: false
        };
    }

    function treeText(s, name) { return s.root.getAttribute('data-' + name) || ''; }
    function sayTree(s, message) { s.status.textContent = message; }

    /** The nodes in view: none inside a closed node. */
    function visibleNodes(s) {
        return Array.prototype.filter.call(s.tree.querySelectorAll('[role="treeitem"]'), function (li) {
            var closed = li.parentElement.closest('[hidden]');
            return !closed || !s.tree.contains(closed);
        });
    }

    function focusItem(s, li) {
        visibleNodes(s).forEach(function (x) { x.setAttribute('tabindex', '-1'); });
        if (!li) return;
        li.setAttribute('tabindex', '0');
        li.focus();
    }

    // ---- reading the tree

    function nodeItem(s, data, level) {
        var branch = data.hasChildren ? '' : null;
        var li = tpl('ts-item', { label: data.text, sub: data.sub || null, toggle: branch, spacer: data.hasChildren ? null : '', group: branch });
        li.setAttribute('aria-level', String(level));
        li.setAttribute('aria-selected', String(s.hidden.value === data.value));
        li.setAttribute('data-value', data.value);
        li.setAttribute('data-text', data.text);
        if (data.hasChildren) li.setAttribute('aria-expanded', 'false');
        return li;
    }

    /** Reads a page of nodes into a list; query names the parent or the searched text. "More" asks the next page of the same list. */
    function fillNodes(s, list, query, level, page) {
        var params = new URLSearchParams(query), mine = list.pemsAsked = (list.pemsAsked || 0) + 1;   // a branch waits for its own answer only
        if (page > 1) params.set('page', String(page));
        sayTree(s, treeText(s, 'loading'));
        return Dom.getJson(Dom.withQuery(s.url, params.toString())).then(function (data) {
            if (mine !== list.pemsAsked) return;
            var more = list.querySelector(':scope > .pems-tree-select__more-item');
            if (more) more.remove();
            (data.items || []).forEach(function (d) { list.appendChild(nodeItem(s, d, level)); });
            if (data.hasMore) {
                more = tpl('ts-more', { button: treeText(s, 'more') });
                more.querySelector('button').addEventListener('click', function () { fillNodes(s, list, query, level, page + 1); });
                list.appendChild(more);
            }
            sayTree(s, list.querySelector('[role="treeitem"]') ? '' : treeText(s, 'no-results'));
            var first = visibleNodes(s)[0];
            if (first && !s.tree.querySelector('[tabindex="0"]')) first.setAttribute('tabindex', '0');
        }).catch(function () {
            if (mine !== list.pemsAsked) return;
            sayTree(s, treeText(s, 'error'));
            if (page > 1) return;
            list.removeAttribute('data-loaded');   // opened again, the branch or the whole tree is asked again
            if (list === s.tree) s.loaded = false;
        });
    }

    function drawTree(s) {
        var q = s.search.value.trim();
        s.tree.textContent = '';
        fillNodes(s, s.tree, q.length < SEARCH_MIN ? {} : { q: q }, 1, 1);
    }

    function setExpanded(s, li, on) {
        var group = li.querySelector(':scope > .pems-tree-select__group');
        if (!group) return;
        li.setAttribute('aria-expanded', on ? 'true' : 'false');
        group.hidden = !on;
        if (!on || group.hasAttribute('data-loaded')) return;
        group.setAttribute('data-loaded', '');
        fillNodes(s, group, { parentId: li.getAttribute('data-value') }, Number(li.getAttribute('aria-level')) + 1, 1);
    }

    function isExpanded(li) { return li.getAttribute('aria-expanded') === 'true'; }

    // ---- the panel under the button

    function markMissing(s, on) {
        s.button.classList.toggle('is-invalid', on);   // shows the message beside the button
        if (on) s.button.setAttribute('aria-invalid', 'true'); else s.button.removeAttribute('aria-invalid');
    }

    /** The browser never checks a hidden value, so a required one is asked for here; the rules of the form set `required` on it as on any control. */
    function checkTree(s, e) {
        var missing = s.hidden.required && !s.hidden.value && !s.button.disabled;
        markMissing(s, missing);
        if (!missing) return;
        e.preventDefault();
        s.button.focus();
    }

    function openTree(s) {
        if (s.button.disabled) return;
        s.panel.hidden = false;
        s.button.setAttribute('aria-expanded', 'true');
        if (!s.loaded) { s.loaded = true; drawTree(s); }
        s.search.focus();
    }

    function closeTree(s, focusButton) {
        s.panel.hidden = true;
        s.button.setAttribute('aria-expanded', 'false');
        if (focusButton) s.button.focus();
    }

    function pickNode(s, li) {
        s.hidden.value = li.getAttribute('data-value');
        s.button.textContent = li.getAttribute('data-text');
        markMissing(s, false);
        s.hidden.dispatchEvent(new Event('change', { bubbles: true }));
        closeTree(s, true);
    }

    function enter(s, li) {
        if (isExpanded(li)) { var child = li.querySelector('[role="treeitem"]'); if (child) focusItem(s, child); } else setExpanded(s, li, true);
    }

    function leaveNode(s, li) {
        var parent = li.parentElement.closest('[role="treeitem"]');
        if (isExpanded(li)) setExpanded(s, li, false); else if (parent) focusItem(s, parent);
    }

    // what a key does in the panel, with the nodes in view and the place of the focused one (-1 in the search box)
    var KEYS = {
        'Escape': function (s) { closeTree(s, true); },
        'ArrowDown': function (s, list, at) { focusItem(s, list[Math.min(at + 1, list.length - 1)]); },
        'ArrowUp': function (s, list, at) { if (at <= 0) s.search.focus(); else focusItem(s, list[at - 1]); }
    };
    var NODE_KEYS = {
        'Home': function (s, list) { focusItem(s, list[0]); },
        'End': function (s, list) { focusItem(s, list[list.length - 1]); },
        'ArrowRight': function (s, list, at) { enter(s, list[at]); },
        'ArrowLeft': function (s, list, at) { leaveNode(s, list[at]); },
        'Enter': function (s, list, at) { pickNode(s, list[at]); },
        ' ': function (s, list, at) { pickNode(s, list[at]); }
    };

    function initTreeSelect(root) {
        if (root.hasAttribute('data-pems-tree-select-ready')) return;
        root.setAttribute('data-pems-tree-select-ready', '');
        var s = treeParts(root), timer = null;
        s.button.addEventListener('click', function () { if (s.panel.hidden) openTree(s); else closeTree(s, true); });
        s.button.addEventListener('keydown', function (e) { if (e.key === 'ArrowDown' && s.panel.hidden) { e.preventDefault(); openTree(s); } });
        s.search.addEventListener('input', function () { clearTimeout(timer); timer = setTimeout(function () { drawTree(s); }, DELAY); });
        s.tree.addEventListener('click', function (e) {
            var li = e.target.closest('[role="treeitem"]');
            if (!li || e.target.closest('.pems-tree-select__more-item')) return;
            if (e.target.closest('.pems-tree-select__toggle')) setExpanded(s, li, !isExpanded(li)); else pickNode(s, li);
        });
        s.panel.addEventListener('keydown', function (e) {
            var list = visibleNodes(s), at = list.indexOf(e.target.closest('[role="treeitem"]')), run = KEYS[e.key] || (at >= 0 ? NODE_KEYS[e.key] : null);
            if (!run) return;
            e.preventDefault();
            run(s, list, at);
        });
        if (s.hidden.form) s.hidden.form.addEventListener('submit', function (e) { checkTree(s, e); });
        document.addEventListener('click', function (e) { if (!s.panel.hidden && !root.contains(e.target)) closeTree(s, false); });
    }

    window.PemsTreeSelect = { init: initTreeSelect, scan: Dom.mount('[data-pems-tree-select]', initTreeSelect) };
})();
