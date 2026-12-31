// PEMS.UI form engine in the browser : <form data-pems-rules='{...}'> is written by the form component for a stored form definition.
// This file repeats, while the user types, the same conditions the server evaluates (visible, requiredWhen, readOnlyWhen; ADR-0015, pems-expr.js), so
// a field appears, becomes required or read only as soon as its condition changes. The server stays the authority: it evaluates the same conditions
// on the post, drops the values of hidden fields and refuses a missing required value, whatever this script did. Without the script the form still
// works.
(function () {
    'use strict';

    var Dom = window.PemsDom, ROOTS = ['values', 'user', 'request'];

    function parseNumber(text) {
        var s = String(text == null ? '' : text).trim();
        if (!s) return null;
        s = s.replace(/[۰-۹]/g, function (d) { return String(d.charCodeAt(0) - 0x06F0); })
            .replace(/[٠-٩]/g, function (d) { return String(d.charCodeAt(0) - 0x0660); })
            .replace(/٫/g, '.').replace(/,/g, '');
        var n = Number(s);
        return isNaN(n) ? null : n;
    }

    // the value of a field as the expression language sees it (the same typing as FormEngine.Typed on the server)
    function typedValue(form, field) {
        var list = Dom.controls(form, field.name);
        if (!list.length) return null;
        if (field.kind === 'checkbox' || field.kind === 'switch') return list.some(function (e) { return e.checked; });
        if (field.kind === 'radio') { var on = list.filter(function (e) { return e.checked; })[0]; return on ? on.value : null; }
        var text = list[0].value;
        if (field.kind === 'number' || field.kind === 'money') return parseNumber(text);
        return text === '' || text == null ? null : text;
    }

    /** The control a person fills in: a Jalali date has its value in a hidden input, which the browser never checks. */
    function seen(el) { return window.PemsDate ? window.PemsDate.shown(el) : el; }

    function compileRule(source) {
        if (!source) return null;
        try { return window.PemsExpr.compile(source, ROOTS); } catch (e) { return null; }
    }

    function initRules(form) {
        if (form.getAttribute('data-pems-rules-ready') !== null) return;
        var raw = form.getAttribute('data-pems-rules');
        if (!raw || !window.PemsExpr) return;
        var cfg;
        try { cfg = JSON.parse(raw); } catch (e) { return; }
        form.setAttribute('data-pems-rules-ready', '');
        var fields = (cfg.fields || []).map(function (f) {
            return { f: f, visible: compileRule(f.visible), required: compileRule(f.requiredWhen), readOnly: compileRule(f.readOnlyWhen) };
        });
        if (!fields.some(function (x) { return x.visible || x.required || x.readOnly; })) return;

        function ruleHolds(compiled, ctx) {
            if (!compiled) return false;
            try { return compiled.condition(ctx); } catch (e) { return false; }
        }

        function applyRules() {
            var values = {};
            fields.forEach(function (x) { values[x.f.name] = typedValue(form, x.f); });
            var ctx = { values: values, user: cfg.user || {}, request: cfg.request || {} };
            fields.forEach(function (x) {
                var visible = !x.visible || ruleHolds(x.visible, ctx);
                var required = !!x.f.required || ruleHolds(x.required, ctx);
                var readOnly = !!x.f.readOnly || ruleHolds(x.readOnly, ctx);
                var cell = form.querySelector('[data-field="' + x.f.name + '"]');
                if (cell) {
                    cell.hidden = !visible;
                    cell.classList.toggle('is-required', required);
                }
                Dom.controls(form, x.f.name).map(seen).forEach(function (el) {
                    if (x.required || x.f.required) {
                        if (el.pemsRequire) el.pemsRequire(required && visible); else el.required = required && visible;
                    }
                    if (x.readOnly || x.f.readOnly) {
                        var types = 'readOnly' in el && el.type !== 'checkbox' && el.type !== 'radio' && el.tagName !== 'SELECT';
                        if (types) el.readOnly = readOnly; else el.disabled = readOnly;
                    }
                });
            });
        }
        form.addEventListener('input', applyRules);
        form.addEventListener('change', applyRules);
        applyRules();
    }

    function scanForms(scope) { (scope || document).querySelectorAll('form[data-pems-rules]').forEach(initRules); }
    function startRules() {
        scanForms(document);
        new MutationObserver(function (list) {
            list.forEach(function (m) {
                m.addedNodes.forEach(function (n) {
                    if (n.nodeType !== 1) return;
                    if (n.matches && n.matches('form[data-pems-rules]')) initRules(n);
                    scanForms(n);
                });
            });
        }).observe(document.body, { childList: true, subtree: true });
    }
    window.PemsFormRules = { init: initRules, scan: scanForms };
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', startRules);
    else startRules();
})();
