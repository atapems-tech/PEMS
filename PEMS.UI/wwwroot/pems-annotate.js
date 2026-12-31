// PEMS.UI file preview annotations: pins and notes on the pages of a PDF or on an image shown by <pems-file-preview>.
// <div class="pems-file-preview" data-pems-annotate='{...}'> is written by the file-preview component when it gets annotation urls; this script adds the page
// bar, a pin layer and the note form.
//   listUrl    GET  -> { items: [{ id, page, x, y, note }] }   (a data source of a stored definition; the server checks the record permission)
//   saveUrl    POST { id?, fileId, page, x, y, note }  (JSON, antiforgery token; a stored action with the record permission and guards) -> { id } optional
//   deleteUrl  POST { id }                             (a stored action)
// Without saveUrl the pins are read only. x and y are percent from the left and the top of the page, so a pin keeps its place in RTL and LTR (the layer mirrors
// the value, the page does not). Keyboard: the annotate toggle turns the layer into a focusable area, arrow keys move the crosshair, Enter puts a pin and
// opens its note; pins are buttons. All markup is a registered script template (fp-*).
// The pure helpers (clamp, mirror, pageSrc) are exported for the Node test tools/js-tests/pems-annotate.test.js; the page part needs window and never
// runs there.
(function () {
    'use strict';

    // ---- pure helpers (no DOM) ----
    function clampPercent(v) { return Math.max(0, Math.min(100, v)); }                 // a percent coordinate stays on the page
    function mirror(x, rtl) { return rtl ? 100 - x : x; }                       // x is stored from the left; an RTL layer draws it from the right
    function pageSrc(base, page) { return String(base || '').split('#')[0] + '#page=' + page; }   // the PDF frame shows one page
    var helpers = { clamp: clampPercent, mirror: mirror, pageSrc: pageSrc };
    if (typeof module === 'object' && module.exports) { module.exports = helpers; return; }

    if (window.PemsAnnotate) return;

    var Dom = window.PemsDom, tpl = Dom.tpl, slot = Dom.slot;

    // a stored action may answer with nothing: then the answer is empty, not an error
    function postForAnswer(url, body) {
        return Dom.postJson(url, body).then(function (r) { return r.json().catch(function () { return {}; }); });
    }
    function loadNotes(url) {
        return Dom.getJson(url).then(function (data) {
            var list = data && data.items ? data.items : data;
            return Array.isArray(list) ? list : [];
        });
    }

    // ---- one preview `v`: its elements, the page in view, the notes and the note form that is open

    function sayNote(v, text) { v.status.textContent = text || ''; }

    function placeAt(v, el, x, y) {
        el.style.setProperty('--x', String(mirror(x, v.rtl)));
        el.style.setProperty('--y', String(y));
    }

    function buildPreview(root, frame) {
        var cfg = JSON.parse(root.getAttribute('data-pems-annotate')), T = cfg.texts || {};
        var bar = tpl('fp-bar', { prev: T.previous, next: T.next, pageLabel: T.page, annotate: T.annotate }), stage = tpl('fp-stage');
        var v = {
            root: root, frame: frame, cfg: cfg, T: T, bar: bar, stage: stage, layer: slot(tpl('fp-layer'), 'layer'),
            pageInput: slot(bar, 'page'), toggle: slot(bar, 'annotate'), status: slot(bar, 'status'),
            base: frame.getAttribute('src') || frame.getAttribute('data-pems-src') || '', rtl: Dom.isRtl(root),
            page: 1, items: [], annotating: false, ghost: { x: 50, y: 50 }, open: null
        };
        root.insertBefore(bar, frame);
        root.insertBefore(stage, frame);
        stage.appendChild(frame);
        stage.appendChild(v.layer);
        if (!cfg.saveUrl) v.toggle.hidden = true;
        v.pageInput.value = '1';
        return v;
    }

    function reloadNotes(v) {
        if (!v.cfg.listUrl) return;
        sayNote(v, v.T.loading);
        loadNotes(v.cfg.listUrl).then(function (list) { v.items = list; sayNote(v, ''); drawPins(v); }).catch(function () { sayNote(v, v.T.error); });
    }

    // ---- the pins of the page in view

    function goTo(v, n) {
        v.page = Math.max(1, n);
        v.pageInput.value = String(v.page);
        v.frame.setAttribute('src', pageSrc(v.base, v.page));
        closeNote(v);
        drawPins(v);
    }

    function drawPins(v) {
        var had = v.open ? null : Dom.focusIn(v.layer);
        v.layer.querySelectorAll('.pems-file-preview__pin').forEach(function (p) { p.remove(); });
        v.items.filter(function (a) { return (+a.page || 1) === v.page; }).forEach(function (a, i) { v.layer.appendChild(pinFor(v, a, i + 1)); });
        if (had) Dom.focusAgain(v.layer, had);
    }

    function pinFor(v, a, n) {
        var pin = tpl('fp-pin', { pin: String(n) });
        pin.pemsNote = a;
        placeAt(v, pin, +a.x || 0, +a.y || 0);
        pin.setAttribute('title', String(a.note || ''));
        pin.setAttribute('aria-label', (v.T.pin || '') + ' ' + n + (a.note ? ': ' + a.note : ''));
        pin.addEventListener('click', function (e) { e.stopPropagation(); edit(v, a); });
        return pin;
    }

    // ---- the note of a pin

    /** Closes the form of a note; the focus goes to its pin, and when it has none to where a pin is put. */
    function leaveNote(v, a) {
        closeNote(v);
        drawPins(v);
        var pin = Array.prototype.filter.call(v.layer.querySelectorAll('.pems-file-preview__pin'), function (p) { return p.pemsNote === a; })[0];
        (pin || (v.annotating ? v.layer : v.toggle)).focus();
    }

    function closeNote(v) { if (v.open) v.open.remove(); v.open = null; }

    function edit(v, a) {
        var T = v.T, canEdit = !!v.cfg.saveUrl, form = tpl('fp-note', { label: T.note, save: T.save, remove: T.remove, cancel: T.cancel });
        var text = slot(form, 'text'), del = slot(form, 'remove'), save = slot(form, 'save');
        closeNote(v);
        text.value = String(a.note || '');
        text.readOnly = !canEdit;
        save.hidden = !canEdit;
        del.hidden = !(canEdit && a.id != null && v.cfg.deleteUrl);
        placeAt(v, form, +a.x || 0, +a.y || 0);
        form.addEventListener('submit', function (e) {
            e.preventDefault();
            var note = text.value.trim();
            if (note) saveNote(v, a, note, form); else text.focus();
        });
        del.addEventListener('click', function () { removeNote(v, a, form); });
        slot(form, 'cancel').addEventListener('click', function () { leaveNote(v, a); });
        form.addEventListener('keydown', function (e) { if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); leaveNote(v, a); } });
        v.layer.appendChild(form);
        v.open = form;
        text.focus();
    }

    // the user may go to another page or open another note while an answer is on its way: it touches only its own note and form

    function drawAfter(v, a, form) { if (v.open === form) leaveNote(v, a); else drawPins(v); }

    function saveNote(v, a, note, form) {
        var button = slot(form, 'save'), body = { id: a.id == null ? null : a.id, fileId: v.cfg.fileId, page: +a.page || 1, x: +a.x, y: +a.y, note: note };
        button.disabled = true;
        postForAnswer(v.cfg.saveUrl, body).then(function (res) {
            a.note = note;
            if (a.id == null && res && res.id != null) a.id = res.id;
            if (v.items.indexOf(a) < 0) v.items.push(a);
            drawAfter(v, a, form);
            sayNote(v, '');
            if (a.id == null) reloadNotes(v);   // the action answered without the new id: read the list again
        }).catch(function () { button.disabled = false; sayNote(v, v.T.error); });
    }

    function removeNote(v, a, form) {
        postForAnswer(v.cfg.deleteUrl, { id: a.id })
            .then(function () { v.items = v.items.filter(function (x) { return x !== a; }); drawAfter(v, a, form); sayNote(v, ''); })
            .catch(function () { sayNote(v, v.T.error); });
    }

    function addAt(v, x, y) {
        function tenth(n) { return Math.round(clampPercent(n) * 10) / 10; }
        edit(v, { id: null, page: v.page, x: tenth(x), y: tenth(y), note: '' });
    }

    // ---- putting pins: with a click, or with the arrows and Enter

    function setAnnotating(v, on) {
        v.annotating = on;
        v.toggle.setAttribute('aria-pressed', on ? 'true' : 'false');
        (v.stage.closest('.pems-file-preview__modal') || v.root).classList.toggle('is-annotating', on);
        if (on) {
            v.layer.setAttribute('tabindex', '0');
            v.layer.setAttribute('aria-label', v.T.annotate || '');
            v.layer.focus();
        } else {
            v.layer.removeAttribute('tabindex');
            v.layer.removeAttribute('aria-label');
            closeNote(v);
        }
    }

    function onLayerKey(v, e) {
        if (!v.annotating || e.target !== v.layer) return;
        var step = e.shiftKey ? 1 : 5, ghost = v.ghost;
        var by = { ArrowLeft: [-step, 0], ArrowRight: [step, 0], ArrowUp: [0, -step], ArrowDown: [0, step] }[e.key];
        if (!by && e.key !== 'Enter') return;
        e.preventDefault();
        if (!by) { addAt(v, ghost.x, ghost.y); return; }
        ghost.x = clampPercent(ghost.x + by[0]);
        ghost.y = clampPercent(ghost.y + by[1]);
        sayNote(v, Math.round(ghost.x) + '%, ' + Math.round(ghost.y) + '%');
    }

    function initPreview(root) {
        var frame = root.querySelector('iframe');
        if (!frame || root.hasAttribute('data-pems-annotate-ready')) return;
        root.setAttribute('data-pems-annotate-ready', '');
        var v = buildPreview(root, frame);
        v.toggle.addEventListener('click', function () { setAnnotating(v, !v.annotating); });
        v.layer.addEventListener('click', function (e) {
            var r = v.layer.getBoundingClientRect();
            if (!v.annotating || e.target !== v.layer || !r.width || !r.height) return;
            addAt(v, (e.clientX - r.left) / r.width * 100, (e.clientY - r.top) / r.height * 100);
        });
        v.layer.addEventListener('keydown', function (e) { onLayerKey(v, e); });
        slot(v.bar, 'prev').addEventListener('click', function () { goTo(v, v.page - 1); });
        slot(v.bar, 'next').addEventListener('click', function () { goTo(v, v.page + 1); });
        v.pageInput.addEventListener('change', function () { goTo(v, parseInt(v.pageInput.value, 10) || 1); });
        if (root.getAttribute('data-pems-variant') !== 'modal') reloadNotes(v);
        root.pemsAnnotate = { reload: function () { reloadNotes(v); }, page: function () { return v.page; } };
    }

    /** A preview that opens in a window over the page: a button in its place, the file is read when it opens first. */
    function initModal(root) {
        var frame = root.querySelector('iframe');
        if (!frame || root.hasAttribute('data-pems-modal-ready')) return;
        root.setAttribute('data-pems-modal-ready', '');
        var source = frame.getAttribute('src') || frame.getAttribute('data-pems-src') || '', loaded = false;
        var title = frame.getAttribute('title') || '';
        var label = root.getAttribute('data-pems-open') || '';
        var trigger = tpl('fp-trigger', { label: label }), button = slot(trigger, 'btn');
        var modal = tpl('fp-modal', { title: title }), closer = slot(modal, 'close');
        if (source) {
            frame.setAttribute('data-pems-src', source);
            frame.removeAttribute('src');
        }
        modal.setAttribute('aria-label', title || label);
        button.setAttribute('title', title);
        button.setAttribute('aria-label', label + ' — ' + title);
        while (root.firstChild) slot(modal, 'body').appendChild(root.firstChild);
        root.appendChild(trigger);
        document.body.appendChild(modal);

        button.addEventListener('click', function () {
            if (!loaded && source) {
                loaded = true;
                frame.setAttribute('src', source);
                if (root.pemsAnnotate) root.pemsAnnotate.reload();
            }
            modal.showModal();   // the browser keeps the focus inside, closes with Escape and gives the focus back
        });
        closer.addEventListener('click', function () { modal.close(); });
        modal.addEventListener('click', function (e) { if (e.target === modal) modal.close(); });
    }

    var scanPages = Dom.mount('[data-pems-annotate]', initPreview);
    var scanModals = Dom.mount('.pems-file-preview[data-pems-variant="modal"]', initModal);
    window.PemsAnnotate = { init: initPreview, scan: function (scope) { scanPages(scope); scanModals(scope); } };
})();
