// PEMS.UI form shell. The one leave guard of the product: the browser is asked to confirm leaving the page while any registered guard reports unsaved work.
// The browser shows its own standard text, so the library holds no message.
//  - A form with data-pems-dirty-guard is guarded once a value was changed; submitting or resetting it clears that.
//  - A page whose state is not a plain form (letter editor, register screen) calls PemsForm.guard(function () { return unsavedAndNotSubmitting; }).
//  - A form with data-pems-autosave="{submit key}" is posted in the background every data-pems-autosave-seconds while it has unsaved changes. Files are not
//    sent, so a chosen file keeps the form unsaved and the leave warning on until the user saves; data-pems-autosave-flag names a field set to "true" for
//    that post. The answer's hidden values (a new record id, a row version) and its address replace the page's, so the next save or submit continues the
//    same record. Texts are inputs on the form.
//  - With data-pems-autosave-change the form is also saved 600 ms after each change; a change made during a save is saved right after it.
//  - A field with data-pems-reload (a template picker) opens the form again with its value in the address (?name=value); the form's load and pre-fill read
//    it. A form that had no other change leaves without the leave warning; one with changes gets the browser's own question.
(function () {
    'use strict';

    var CHANGE_DELAY_MS = 600;
    var guards = [], listening = false;

    // the show/hide button of a password field (pems-field reveal): switches the input between password and text and the eye icon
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

    // a submit button with a busy text (data-pems-busy) shows it and is disabled once its form is on its way; a page the browser brings back is as it was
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

    // ---- the leave guard

    function guard(isUnsaved) {
        guards.push(isUnsaved);
        if (listening) return;
        listening = true;
        window.addEventListener('beforeunload', function (e) { if (isDirty()) { e.preventDefault(); e.returnValue = ''; } });
    }

    /** Whether anything on this page is unsaved; the shared form dialog asks before it discards a page. */
    function isDirty() { return guards.some(function (isUnsaved) { return isUnsaved(); }); }

    function formState(form) {
        if (!form.pemsFormState) {
            var state = { changes: 0, saved: 0, busy: false };
            form.pemsFormState = state;
            ['input', 'change', 'rte-change'].forEach(function (type) { form.addEventListener(type, function () { state.changes++; }); });
            form.addEventListener('reset', function () { state.saved = state.changes; });
        }
        return form.pemsFormState;
    }

    function dirty(state) { return state.changes !== state.saved; }

    // ---- saving in the background

    /** What is posted: the values without the files, which a background save never sends. */
    function valuesOf(form, key, flag) {
        var data = new FormData(form), files = [], unsentFile = false;
        data.forEach(function (v, k) {
            if (!(v instanceof File)) return;
            files.push(k);
            if (v.size > 0 || v.name) unsentFile = true;
        });
        files.forEach(function (k) { data.delete(k); });
        data.set('__submit', key);
        if (flag) data.set(flag, 'true');
        return { data: data, unsentFile: unsentFile };
    }

    /** What a save gave: the same form again with its address, nothing more when the save leads to another page; null when it was refused. */
    function accepted(form, r, html) {
        var doc = new DOMParser().parseFromString(html, 'text/html');
        var same = form.id ? doc.getElementById(form.id) : doc.querySelector('form.pems-form');
        if (!r.ok || !(same || r.redirected)) return null;
        return same ? (same.querySelector('.pems-form__errors, [aria-invalid="true"]') ? null : { form: same, url: r.url }) : {};
    }

    /** The hidden values of the answer (the record id, its version) and its address replace ours; what a person chose (a date, a node) stays. */
    function adopt(form, answer, url) {
        answer.querySelectorAll('input[type="hidden"][name]:not([data-pems-date-iso]):not([data-pems-tree-select-value])').forEach(function (h) {
            var mine = form.querySelector('input[type="hidden"][name="' + h.name.replace(/"/g, '') + '"]');
            if (mine) mine.value = h.value;
        });
        var action = answer.getAttribute('action');
        if (action) form.setAttribute('action', action);
        if (url && url !== location.href && new URL(url, location.href).origin === location.origin) history.replaceState(history.state, '', url);
    }

    function sendForm(form, data) {
        return window.PemsFetch.answer(form.getAttribute('action') || location.href, { method: 'POST', body: data }).then(function (r) { return r.text().then(function (html) { return accepted(form, r, html); }); });
    }

    function autosave(form) {
        var key = form.getAttribute('data-pems-autosave'), seconds = parseInt(form.getAttribute('data-pems-autosave-seconds') || '30', 10);
        if (!key || !(seconds >= 10)) return;
        var state = formState(form), status = form.querySelector('[data-pems-autosave-status]'), onChange = form.hasAttribute('data-pems-autosave-change');
        var waiting = null, timer = null;   // waiting: the button of a submit pressed during a save

        function soon() { clearTimeout(timer); timer = setTimeout(autosaveForm, CHANGE_DELAY_MS); }
        function showSaved(kind, time) {
            if (status) status.textContent = (form.getAttribute('data-pems-autosave-' + kind) || '').replace('{0}', time || '{0}');
        }

        function autosaveForm() {
            // nothing changed since the last background save: a chosen file keeps the form dirty, it is not posted again and again
            if (state.busy || !dirty(state) || state.changes === state.autoSaved) return;
            var at = state.changes, values = valuesOf(form, key, form.getAttribute('data-pems-autosave-flag'));
            state.busy = true;
            sendForm(form, values.data).then(function (saved) {
                if (!saved) { showSaved('failed'); return; }
                if (saved.form) adopt(form, saved.form, saved.url);
                state.autoSaved = at;
                if (!values.unsentFile) state.saved = at;
                showSaved('saved', window.PemsDom.digits(new Date().toTimeString().slice(0, 5)));
            }).catch(function () { showSaved('failed'); }).then(function () {
                state.busy = false;
                var submitter = waiting;
                waiting = null;
                if (submitter) form.requestSubmit(submitter.button);   // it goes on with the answer's id and version
                else if (onChange && state.changes !== at) soon();
            });
        }

        form.addEventListener('submit', function (e) {
            if (e.defaultPrevented) return;   // a field of the form refused it
            if (!state.busy) { state.saved = state.changes; return; }
            e.preventDefault();
            waiting = { button: e.submitter };
        });
        setInterval(autosaveForm, seconds * 1000);
        if (onChange) ['change', 'rte-change'].forEach(function (type) { form.addEventListener(type, soon); });
    }

    function initForms(scope) {
        (scope || document).querySelectorAll('form[data-pems-dirty-guard], form[data-pems-autosave]').forEach(function (form) {
            if (form.dataset.pemsInit) return;
            form.dataset.pemsInit = '1';
            var state = formState(form);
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
        var state = field.form && field.form.pemsFormState, before = state ? dirty(state) : false, url = new URL(location.href);
        if (field.value) url.searchParams.set(field.name, field.value); else url.searchParams.delete(field.name);
        setTimeout(function () {
            if (state && !before) state.saved = state.changes;
            location.assign(url.toString());
        }, 0);
    }, true);

    // a field the browser finds invalid in a closed tab or a folded part of a form opens it first, so the browser can show its message there
    document.addEventListener('invalid', function (e) {
        var panel = e.target && e.target.closest ? e.target.closest('[role="tabpanel"][hidden]') : null;
        var tab = panel && document.getElementById(panel.getAttribute('aria-labelledby'));
        if (tab) tab.click();
        for (var folded; e.target.closest && (folded = e.target.closest('details:not([open])'));) folded.open = true;
    }, true);
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', function () { initForms(); });
    else initForms();
    window.PemsForm = { init: initForms, guard: guard, isDirty: isDirty };
})();
