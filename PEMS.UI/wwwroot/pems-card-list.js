// PEMS.UI card list (SCRUM-1419, <section data-pems-card-list="/a/{key}">): puts a card in another place, by dragging it or with its two arrow
// buttons. The stored action gets rowId (the card's key) and to (its new place, from 0); then "pems:changed" on the window reads the page's parts
// again (pems-side-panel.js), or the page is loaded again when nothing listens.
(function (root, factory) {
    var api = factory();
    if (typeof module === 'object' && module.exports) module.exports = api;
    else { root.PemsCardList = api; api.start(); }
})(typeof self !== 'undefined' ? self : this, function () {
    'use strict';

    /**
     * The place a card gets when it is dropped on the card at `over`: before it, or after it when it was dropped on its far half. The card
     * itself leaves its old place first.
     */
    function placeOf(from, over, after) {
        var to = over + (after ? 1 : 0);
        return to > from ? to - 1 : to;
    }

    function cards(list) { return Array.prototype.slice.call(list.querySelectorAll('[data-card-key]')); }

    function saveMove(list, key, to) {
        var data = new FormData();
        data.append('rowId', key);
        data.append('to', String(to));
        if (list.getAttribute('data-token-name')) data.append(list.getAttribute('data-token-name'), list.getAttribute('data-token') || '');
        list.setAttribute('aria-busy', 'true');
        var post = { method: 'POST', body: data, credentials: 'same-origin', headers: { 'Accept': 'application/json' } };
        return fetch(list.getAttribute('data-pems-card-list'), post)
            .then(function (r) { return r.json(); })
            .then(function (a) {
                list.removeAttribute('aria-busy');
                if (!document.querySelector('[data-pems-side-panel]')) { location.reload(); return; }
                window.dispatchEvent(new CustomEvent('pems:changed', { detail: { message: a.ok ? a.message : a.error } }));
            })
            .catch(function () { location.reload(); });
    }

    function farHalf(card, e) {
        var box = card.getBoundingClientRect();
        var row = !!card.closest('.pems-cards--row, .pems-cards--tiles');
        if (!row) return e.clientY > box.top + box.height / 2;
        var right = e.clientX > box.left + box.width / 2;
        return getComputedStyle(card).direction === 'rtl' ? !right : right;
    }

    function drag(list, card, e) {
        var target = null;
        var after = false;
        function unmark() { cards(list).forEach(function (c) { c.classList.remove('pems-cards__item--before', 'pems-cards__item--after'); }); }
        function dragOver(ev) {
            var at = document.elementFromPoint(ev.clientX, ev.clientY);
            target = at && at.closest('[data-card-key]');
            unmark();
            if (!target || target === card || !list.contains(target)) { target = null; return; }
            after = farHalf(target, ev);
            target.classList.add(after ? 'pems-cards__item--after' : 'pems-cards__item--before');
        }
        function endDrag(ev) {
            document.removeEventListener('pointermove', dragOver);
            document.removeEventListener('pointerup', endDrag);
            document.removeEventListener('pointercancel', endDrag);
            card.classList.remove('pems-cards__item--dragged');
            unmark();
            if (ev.type !== 'pointerup' || !target) return;
            var all = cards(list);
            var from = all.indexOf(card);
            var to = placeOf(from, all.indexOf(target), after);
            if (to !== from) saveMove(list, card.getAttribute('data-card-key'), to);
        }
        e.preventDefault();
        card.classList.add('pems-cards__item--dragged');
        document.addEventListener('pointermove', dragOver);
        document.addEventListener('pointerup', endDrag);
        document.addEventListener('pointercancel', endDrag);
    }

    // one listener for every list, so a list that is read again needs no wiring
    function startCards() {
        document.addEventListener('pointerdown', function (e) {
            var grip = e.button === 0 && e.target.closest ? e.target.closest('[data-pems-card-list] .pems-cards__grip') : null;
            if (grip) drag(grip.closest('[data-pems-card-list]'), grip.closest('[data-card-key]'), e);
        });
        document.addEventListener('click', function (e) {
            var button = e.target.closest ? e.target.closest('[data-pems-card-list] [data-card-to]') : null;
            if (!button) return;
            var key = button.closest('[data-card-key]').getAttribute('data-card-key');
            saveMove(button.closest('[data-pems-card-list]'), key, button.getAttribute('data-card-to'));
        });
    }

    return { placeOf: placeOf, start: startCards };
});
