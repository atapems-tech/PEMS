// PEMS.UI card list (<section data-pems-card-list="/a/{key}">): puts a card in another place, by dragging it or with its two arrow
// buttons. The stored action gets rowId (the card's key) and to (its new place, from 0); then "pems:changed" on the window reads the page's parts
// again (pems-side-panel.js), or the page is loaded again when nothing listens. A card moved by its buttons keeps the focus at its new place; a drag
// goes on past the edge of what is seen, and Escape leaves the card where it was.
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

    var EDGE = 56, PACE = 14;

    /** How far to scroll while a card is held at `at`: back near the start of what is seen, on near its end. */
    function edgeStep(at, start, end) { return at < start + EDGE ? -PACE : at > end - EDGE ? PACE : 0; }

    function scrollAtEdge(list, e) {
        var frame = list.querySelector('.pems-cards__list'), box = frame.getBoundingClientRect();
        window.scrollBy(0, edgeStep(e.clientY, 0, window.innerHeight));
        if (frame.scrollWidth > frame.clientWidth) frame.scrollLeft += edgeStep(e.clientX, box.left, box.right);
    }

    function cards(list) { return Array.prototype.slice.call(list.querySelectorAll('[data-card-key]')); }

    /** The arrow of the card at `at` in the list read again: the one that was pressed, or the other one at an end of the list. */
    function focusArrow(id, at, later) {
        var list = document.getElementById(id), card = list && cards(list)[at];
        var arrows = card ? card.querySelectorAll('[data-card-to]') : [];
        if (arrows.length) (arrows[later ? 1 : 0].disabled ? arrows[later ? 0 : 1] : arrows[later ? 1 : 0]).focus();
    }

    // a list that is saving a move is out of date until it is read again: a second move would count from the wrong places
    function isMoving(list) { return list.getAttribute('aria-busy') === 'true'; }

    function saveMove(list, key, to, moved) {
        if (isMoving(list) || window.dispatchEvent(new CustomEvent('pems:changing', { cancelable: true })) === false) return Promise.resolve();
        var data = new FormData();
        data.append('rowId', key);
        data.append('to', String(to));
        if (list.getAttribute('data-token-name')) data.append(list.getAttribute('data-token-name'), list.getAttribute('data-token') || '');
        list.setAttribute('aria-busy', 'true');
        var post = { method: 'POST', body: data, credentials: 'same-origin', headers: { 'Accept': 'application/json' } };
        return fetch(list.getAttribute('data-pems-card-list'), post)
            .then(function (r) { return r.json(); })
            .then(function (a) {
                if (!document.querySelector('[data-pems-side-panel]')) { location.reload(); return; }
                window.dispatchEvent(new CustomEvent('pems:changed', { detail: {
                    message: a.ok ? a.message : a.error,
                    then: function () { list.removeAttribute('aria-busy'); if (a.ok && moved) moved(); }   // the list may stand there still
                } }));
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
        var target = null, after = false, last = null;
        var scrolling = setInterval(function () { if (last) scrollAtEdge(list, last); }, 30);
        function unmark() { cards(list).forEach(function (c) { c.classList.remove('pems-cards__item--before', 'pems-cards__item--after'); }); }
        function dragOver(ev) {
            last = ev;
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
            document.removeEventListener('keydown', leaveDrag);
            clearInterval(scrolling);
            card.classList.remove('pems-cards__item--dragged');
            unmark();
            if (ev.type !== 'pointerup' || !target) return;
            var all = cards(list);
            var from = all.indexOf(card);
            var to = placeOf(from, all.indexOf(target), after);
            if (to !== from) saveMove(list, card.getAttribute('data-card-key'), to);
        }
        function leaveDrag(ev) { if (ev.key === 'Escape') endDrag(ev); }
        e.preventDefault();
        card.classList.add('pems-cards__item--dragged');
        document.addEventListener('pointermove', dragOver);
        document.addEventListener('pointerup', endDrag);
        document.addEventListener('pointercancel', endDrag);
        document.addEventListener('keydown', leaveDrag);
    }

    // one listener for every list, so a list that is read again needs no wiring
    function startCards() {
        document.addEventListener('pointerdown', function (e) {
            var grip = e.button === 0 && e.target.closest ? e.target.closest('[data-pems-card-list] .pems-cards__grip') : null;
            if (grip && !isMoving(grip.closest('[data-pems-card-list]'))) drag(grip.closest('[data-pems-card-list]'), grip.closest('[data-card-key]'), e);
        });
        document.addEventListener('click', function (e) {
            var button = e.target.closest ? e.target.closest('[data-pems-card-list] [data-card-to]') : null;
            if (!button) return;
            var card = button.closest('[data-card-key]'), list = button.closest('[data-pems-card-list]'), to = Number(button.getAttribute('data-card-to'));
            var later = to > cards(list).indexOf(card);
            saveMove(list, card.getAttribute('data-card-key'), to, function () { focusArrow(list.id, to, later); });
        });
    }

    return { placeOf: placeOf, edgeStep: edgeStep, focusArrow: focusArrow, start: startCards };
});
