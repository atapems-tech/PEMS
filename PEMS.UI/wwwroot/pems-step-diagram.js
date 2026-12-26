// PEMS.UI step diagram (SCRUM-1419, <section data-pems-step-diagram>): zoom of the picture, and a line drawn from the "+" of one box to another box, which opens the address of a new step between them.
// The boxes and steps are links, so a click, the keyboard and a page without script need nothing from here. The zoom is kept for each picture while the page is open, also when the picture is read again.
(function (root, factory) {
    var api = factory();
    if (typeof module === 'object' && module.exports) module.exports = api;
    else { root.PemsStepDiagram = api; api.start(); }
})(typeof self !== 'undefined' ? self : this, function () {
    'use strict';

    var LEAST = 0.4, MOST = 2, STEP = 1.2, FAR = 6;
    var zooms = {};

    /** The next size of a picture: larger, smaller, or as wide as its frame (never larger than it was drawn). */
    function zoomTo(way, now, frame, drawn) {
        var size = way === 'in' ? now * STEP : way === 'out' ? now / STEP : Math.min(1, frame / drawn);
        return Math.min(MOST, Math.max(LEAST, size));
    }

    /** The address of a step between two boxes. */
    function joinUrl(template, from, to) { return template.replace('{from}', encodeURIComponent(from)).replace('{to}', encodeURIComponent(to)); }

    function size(diagram, zoom) {
        var svg = diagram.querySelector('.pems-steps__svg');
        if (!svg) return;
        zooms[diagram.id] = zoom;
        svg.setAttribute('width', String(svg.viewBox.baseVal.width * zoom));
        svg.setAttribute('height', String(svg.viewBox.baseVal.height * zoom));
    }

    function fit(diagram) {
        var svg = diagram.querySelector('.pems-steps__svg');
        if (svg) size(diagram, zoomTo('fit', 1, diagram.querySelector('[data-steps-view]').clientWidth, svg.viewBox.baseVal.width));
    }

    function attach(diagram) {
        if (diagram.pemsStepDiagram) return;
        diagram.pemsStepDiagram = true;
        if (zooms[diagram.id]) size(diagram, zooms[diagram.id]); else fit(diagram);
    }

    /** Follows the pointer from the "+" of a box; let go over another box, the address of a new step is opened as a link (so a side panel can take it). */
    function join(diagram, start, e) {
        var svg = diagram.querySelector('.pems-steps__svg');
        var link = diagram.querySelector('[data-step-join]');
        var line = diagram.querySelector('[data-step-draft]');
        var moved = false;
        var target = null;
        function point(ev) {
            var p = svg.createSVGPoint();
            p.x = ev.clientX; p.y = ev.clientY;
            return p.matrixTransform(svg.getScreenCTM().inverse());
        }
        var from = point(e);
        function over(ev) {
            if (!moved && Math.abs(ev.clientX - e.clientX) + Math.abs(ev.clientY - e.clientY) < FAR) return;
            moved = true;
            var to = point(ev);
            line.setAttribute('d', 'M ' + from.x + ' ' + from.y + ' L ' + to.x + ' ' + to.y);
            if (target) target.classList.remove('pems-steps__cell--target');
            var at = document.elementFromPoint(ev.clientX, ev.clientY);
            target = at && at.closest('[data-step-box]');
            if (target && diagram.contains(target)) target.classList.add('pems-steps__cell--target'); else target = null;
        }
        function done(ev) {
            document.removeEventListener('pointermove', over);
            document.removeEventListener('pointerup', done);
            document.removeEventListener('pointercancel', done);
            line.setAttribute('d', '');
            if (target) target.classList.remove('pems-steps__cell--target');
            if (!moved) return;
            // the pointer did not stand still, so this is no click on the "+"
            document.addEventListener('click', stop, true);
            setTimeout(function () { document.removeEventListener('click', stop, true); }, 0);
            if (ev.type !== 'pointerup' || !target) return;
            link.setAttribute('href', joinUrl(link.getAttribute('data-step-join'), start.getAttribute('data-step-box'), target.getAttribute('data-step-box')));
            setTimeout(function () { link.click(); }, 0);
        }
        function stop(ev) { if (ev.target !== link) { ev.preventDefault(); ev.stopImmediatePropagation(); } }
        document.addEventListener('pointermove', over);
        document.addEventListener('pointerup', done);
        document.addEventListener('pointercancel', done);
    }

    function start() {
        function scan(scope) { scope.querySelectorAll('[data-pems-step-diagram]').forEach(attach); }
        document.addEventListener('click', function (e) {
            var button = e.target.closest ? e.target.closest('[data-step-zoom]') : null;
            if (!button) return;
            var diagram = button.closest('[data-pems-step-diagram]');
            var way = button.getAttribute('data-step-zoom');
            if (way === 'fit') fit(diagram); else size(diagram, zoomTo(way, zooms[diagram.id] || 1));
        });
        document.addEventListener('pointerdown', function (e) {
            var add = e.button === 0 && e.target.closest ? e.target.closest('[data-step-add]') : null;
            var diagram = add && add.closest('[data-pems-step-diagram]');
            if (diagram && diagram.querySelector('[data-step-join]')) join(diagram, add.closest('[data-step-box]'), e);
        });
        // a link is dragged by the browser itself unless told otherwise
        document.addEventListener('dragstart', function (e) { if (e.target.closest && e.target.closest('[data-pems-step-diagram]')) e.preventDefault(); });
        function boot() {
            scan(document);
            new MutationObserver(function (list) {
                list.forEach(function (m) { m.addedNodes.forEach(function (n) { if (n.nodeType === 1) { if (n.matches('[data-pems-step-diagram]')) attach(n); scan(n); } }); });
            }).observe(document.body, { childList: true, subtree: true });
        }
        if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', boot); else boot();
    }

    return { zoomTo: zoomTo, joinUrl: joinUrl, start: start };
});
