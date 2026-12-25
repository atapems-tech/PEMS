// PEMS.UI form shell (SCRUM-352, SCRUM-488). The one leave guard of the product: the browser is asked to confirm leaving the page while any
// registered guard reports unsaved work. The browser shows its own standard text, so the library holds no message.
//  - A form with data-pems-dirty-guard is guarded once a value was changed; submitting or resetting it clears that.
//  - A page whose state is not a plain form (letter editor, register screen) calls PemsForm.guard(function () { return unsavedAndNotSubmitting; }).
//  - SCRUM-845: a form with data-pems-autosave="{submit key}" is posted in the background every data-pems-autosave-seconds while it has unsaved
//    changes (files are not sent, so a chosen file keeps the form unsaved and the leave warning on until the user saves; data-pems-autosave-flag names a field set to "true" for that post). The answer's hidden values (a new record id,
//    a row version) and its address replace the page's, so the next save or submit continues the same record. Texts are inputs on the form.
//  - SCRUM-893 (TB-05b): with data-pems-autosave-change the form is also saved 600 ms after each change (the baseline permission matrix saved each tick at once);
//    a change made during a save is saved right after it.
//  - SCRUM-845 (F-g): a field with data-pems-reload (a template picker) opens the form again with its value in the address (?name=value); the form's
//    load and pre-fill read it. A form that had no other change leaves without the leave warning; one with changes gets the browser's own question.
(function () {
    'use strict';

    var guards = [];

    // SCRUM-1013: the show/hide button of a password field (pems-field reveal): switches the input between password and text and the eye icon
    document.addEventListener('click', function (e) {
        var btn = e.target && e.target.closest ? e.target.closest('[data-pems-reveal]') : null;
        if (!btn) return;
        var input = document.getElementById(btn.getAttribute('data-pems-reveal'));
        if (!input) return;
        var show = input.type === 'password';
        input.type = show ? 'text' : 'password';
        btn.setAttribute('aria-pressed', show ? 'true' : 'false');
        var icon = btn.querySelector('.bi');
        if (icon) { icon.classList.toggle('bi-eye', !show); icon.classList.toggle('bi-eye-slash', show); }
    });
    // SCRUM-1370: a submit button with a busy text (data-pems-busy) shows it and is disabled once its form is on its way; a page the browser brings back is as it was
    function busy(button, on) {
        var waiting = button.querySelector('[data-pems-busy]');
        if (!waiting) return;
        waiting.hidden = !on;
        waiting.previousElementSibling.hidden = on;
        button.disabled = on;
    }
    document.addEventListener('submit', function (e) {
        if (!e.defaultPrevented) e.target.querySelectorAll('button[type="submit"]').forEach(function (b) { busy(b, true); });
    });
    window.addEventListener('pageshow', function (e) {
        if (e.persisted) document.querySelectorAll('button[type="submit"]').forEach(function (b) { busy(b, false); });
    });
    var CHANGE_DELAY_MS = 600;
    var listening = false;

    function guard(isDirty) {
        guards.push(isDirty);
        if (listening) return;
        listening = true;
        window.addEventListener('beforeunload', function (e) {
            for (var i = 0; i < guards.length; i++) {
                if (guards[i]()) { e.preventDefault(); e.returnValue = ''; return; }
            }
        });
    }

    function stateOf(form) {
        if (!form.pemsFormState) {
            var state = { changes: 0, saved: 0, busy: false };
            form.pemsFormState = state;
            var mark = function () { state.changes++; };
            form.addEventListener('input', mark);
            form.addEventListener('change', mark);
            form.addEventListener('rte-change', mark);
            form.addEventListener('reset', function () { state.saved = state.changes; });
        }
        return form.pemsFormState;
    }

    function dirty(state) { return state.changes !== state.saved; }

    function pad(n) { return (n < 10 ? '0' : '') + n; }

    function autosave(form) {
        var key = form.getAttribute('data-pems-autosave');
        var seconds = parseInt(form.getAttribute('data-pems-autosave-seconds') || '30', 10);
        if (!key || !(seconds >= 10)) return;
        var flag = form.getAttribute('data-pems-autosave-flag');
        var status = form.querySelector('[data-pems-autosave-status]');
        var state = stateOf(form);
        var waitingSubmitter = null;
        var onChange = form.hasAttribute('data-pems-autosave-change');
        var changeTimer = null;
        function soon() { clearTimeout(changeTimer); changeTimer = setTimeout(save, CHANGE_DELAY_MS); }

        function show(text) { if (status) status.textContent = text || ''; }

        function adopt(answer, url) {
            // the hidden values of the answer (the record id, its version) and its address replace ours
            answer.querySelectorAll('input[type="hidden"][name]').forEach(function (h) {
                var mine = form.querySelector('input[type="hidden"][name="' + h.name.replace(/"/g, '') + '"]');
                if (mine) mine.value = h.value;
            });
            var action = answer.getAttribute('action');
            if (action) form.setAttribute('action', action);
            if (url && url !== location.href && new URL(url, location.href).origin === location.origin) history.replaceState(history.state, '', url);
        }

        function save() {
            // SCRUM-935: nothing changed since the last background save (a chosen file keeps the form dirty, it is not posted again and again)
            if (state.busy || !dirty(state) || state.changes === state.autoSaved) return Promise.resolve();
            state.busy = true;
            var at = state.changes;
            var data = new FormData(form);
            var files = [];
            var unsentFile = false;
            data.forEach(function (v, k) {
                if (typeof File !== 'undefined' && v instanceof File) {
                    if (files.indexOf(k) < 0) files.push(k);
                    if (v.size > 0 || v.name) unsentFile = true;
                }
            });
            files.forEach(function (k) { data.delete(k); });
            data.set('__submit', key);
            if (flag) data.set(flag, 'true');
            return fetch(form.getAttribute('action') || location.href, { method: 'POST', body: data, credentials: 'same-origin', headers: { 'X-Requested-With': 'PemsAutoSave' } })
                .then(function (r) { return r.text().then(function (html) { return { ok: r.ok, url: r.url, html: html }; }); })
                .then(function (a) {
                    var doc = new DOMParser().parseFromString(a.html, 'text/html');
                    var answer = (form.id && doc.getElementById(form.id)) || doc.querySelector('form.pems-form');
                    var refused = !a.ok || !answer || answer.querySelector('.pems-form__errors, [aria-invalid="true"]');
                    if (refused) { show(form.getAttribute('data-pems-autosave-failed')); return; }
                    adopt(answer, a.url);
                    state.autoSaved = at;
                    // SCRUM-935: a chosen file is not in the background post, so the form stays unsaved (the leave warning stays) until the user saves it
                    if (!unsentFile) state.saved = at;
                    var now = new Date();
                    show((form.getAttribute('data-pems-autosave-saved') || '').replace('{0}', pad(now.getHours()) + ':' + pad(now.getMinutes())));
                })
                .catch(function () { show(form.getAttribute('data-pems-autosave-failed')); })
                .then(function () {
                    state.busy = false;
                    if (waitingSubmitter !== null) {
                        // a submit pressed during a background save goes on with the answer's id and version
                        var s = waitingSubmitter; waitingSubmitter = null;
                        if (form.requestSubmit) form.requestSubmit(s || undefined); else form.submit();
                        return;
                    }
                    if (onChange && state.changes !== at) soon();   // SCRUM-893: changed again while saving
                });
        }

        form.addEventListener('submit', function (e) {
            if (state.busy) { e.preventDefault(); waitingSubmitter = e.submitter || false; return; }
            state.saved = state.changes;
        });
        setInterval(save, seconds * 1000);
        if (onChange) { form.addEventListener('change', soon); form.addEventListener('rte-change', soon); }
    }

    function init(scope) {
        (scope || document).querySelectorAll('form[data-pems-dirty-guard], form[data-pems-autosave]').forEach(function (form) {
            if (form.dataset.pemsInit) return;
            form.dataset.pemsInit = '1';
            var state = stateOf(form);
            if (form.hasAttribute('data-pems-dirty-guard')) {
                form.addEventListener('submit', function (e) { if (!e.defaultPrevented) state.saved = state.changes; });
                guard(function () { return dirty(state); });
            }
            autosave(form);
        });
    }

    // capture phase: runs before the form counts this change, so "had other changes" is known
    document.addEventListener('change', function (e) {
        var field = e.target;
        if (!field || !field.hasAttribute || !field.hasAttribute('data-pems-reload') || !field.name) return;
        var form = field.form;
        var state = form && form.pemsFormState;
        var before = state ? dirty(state) : false;
        var url = new URL(location.href);
        if (field.value) url.searchParams.set(field.name, field.value); else url.searchParams.delete(field.name);
        setTimeout(function () {
            if (state && !before) state.saved = state.changes;
            location.assign(url.toString());
        }, 0);
    }, true);

    // SCRUM-1015: a field the browser finds invalid in a closed tab of a form opens that tab first, so the browser can show its message there
    document.addEventListener('invalid', function (e) {
        var pane = e.target && e.target.closest ? e.target.closest('[data-pems-section-tabs] .tab-pane:not(.active)') : null;
        if (!pane || !pane.id) return;
        var tabs = pane.closest('[data-pems-section-tabs]');
        var tab = tabs ? tabs.querySelector('[data-bs-target="#' + pane.id + '"]') : null;
        if (tab && window.bootstrap && window.bootstrap.Tab) window.bootstrap.Tab.getOrCreateInstance(tab).show();
        else if (tab) tab.click();
    }, true);
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', function () { init(); });
    else init();
    // SCRUM-895: an embedding page (the shared form dialog) asks before it discards a dirty form
    function isDirty() { for (var i = 0; i < guards.length; i++) { if (guards[i]()) return true; } return false; }
    window.PemsForm = { init: init, guard: guard, isDirty: isDirty };
})();
