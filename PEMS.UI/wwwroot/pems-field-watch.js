// PEMS.UI field suggestion and check (SCRUM-947, R4 of the Typed Baseline: the baseline technical-class suggestion, the duplicate / part-number / manufacturer
// checks and the part-number format preview as generic inputs of a field). The field component writes
// <input data-pems-watch='{"suggest":{source,fill,labelField,ambiguous},"check":{source,columns,toneField,tones,found,empty}}'>; this script, once the user
// stops typing (450 ms), reads the data sources (local /d/ addresses; {value} is the field's text, {name} another field of the form) and shows the answer
// in a box under the field. A late answer for older text is dropped.
//  - suggest: one item fills the fields named in fill (field name to a value of the item); several are shown as candidates under the ambiguous note, a pick fills.
//  - check: read only; the items are lines of the named columns in the tone of their toneField value, under the found text ({0} the count), or the empty text.
//    It also runs again when a field named in its source changes, and at once for a field that already has a value.
//  - suggest.firstLine (a text area): only the first line is the typed text, and only a change of that line asks again.
// Markup is built with DOM calls only; texts come from the definition.
(function () {
    'use strict';

    var DELAY_MS = 450;
    var TONES = /^(success|danger|warning|info)$/;
    var PLACEHOLDER = /\{([A-Za-z][A-Za-z0-9]*)\}/g;

    function isLocal(href) { return typeof href === 'string' && href.indexOf('/d/') === 0; }

    function text(v) { return v === null || v === undefined ? '' : String(v); }

    function valueOf(item, name) {
        if (!item || !name) return '';
        if (Object.prototype.hasOwnProperty.call(item, name)) return item[name];
        var lower = name.toLowerCase();
        for (var k in item) if (Object.prototype.hasOwnProperty.call(item, k) && k.toLowerCase() === lower) return item[k];
        return '';
    }

    function el(tag, css, content) {
        var e = document.createElement(tag);
        if (css) e.className = css;
        if (content !== undefined) e.textContent = content;
        return e;
    }

    // a named control of the form (a radio group or a list of check boxes is not a single value and is left out)
    function control(form, name) {
        var c = form && form.elements ? form.elements.namedItem(name) : null;
        return c && c.tagName ? c : null;
    }

    function address(source, input, value) {
        return source.replace(PLACEHOLDER, function (m, name) {
            if (name === 'value') return encodeURIComponent(text(value).trim());
            var c = control(input.form, name);
            return encodeURIComponent(c ? text(c.value).trim() : '');
        });
    }

    function namesIn(source) {
        var names = [];
        source.replace(PLACEHOLDER, function (m, name) { if (name !== 'value' && names.indexOf(name) < 0) names.push(name); return m; });
        return names;
    }

    function items(url) {
        return fetch(url, { credentials: 'same-origin', headers: { 'Accept': 'application/json' } })
            .then(function (r) { if (!r.ok) throw new Error(String(r.status)); return r.json(); })
            .then(function (d) { return d && Array.isArray(d.items) ? d.items : []; });
    }

    function attach(input) {
        if (input.pemsWatch) return;
        var cfg;
        try { cfg = JSON.parse(input.getAttribute('data-pems-watch') || '{}'); } catch (e) { return; }
        var suggest = cfg.suggest && isLocal(cfg.suggest.source) ? cfg.suggest : null;
        var check = cfg.check && isLocal(cfg.check.source) ? cfg.check : null;
        if (!suggest && !check) return;
        input.pemsWatch = true;

        var box = el('div', 'pems-field-watch');
        box.setAttribute('aria-live', 'polite');
        box.hidden = true;
        input.parentNode.insertBefore(box, input.nextSibling);
        var timer = null, seq = 0;
        var firstLine = !!(suggest && suggest.firstLine);
        function current() { var v = text(input.value); return firstLine ? v.split(/\r?\n/)[0] : v; }
        var lastLine = current();

        function fill(item) {
            Object.keys(suggest.fill || {}).forEach(function (target) {
                var c = control(input.form, target);
                if (!c || c === input) return;
                c.value = text(valueOf(item, suggest.fill[target]));
                c.dispatchEvent(new Event('input', { bubbles: true }));
                c.dispatchEvent(new Event('change', { bubbles: true }));
            });
        }

        function showSuggestion(found, into) {
            if (found.length === 1) { fill(found[0]); return; }
            if (found.length < 2) return;
            var part = el('div', 'pems-field-watch__suggest');
            part.appendChild(el('div', 'pems-field-watch__note text-warning', text(suggest.ambiguous).split('{0}').join(String(found.length))));
            var list = el('div', 'pems-field-watch__candidates');
            var firstFill = Object.keys(suggest.fill || {}).map(function (k) { return suggest.fill[k]; })[0];
            found.slice(0, 10).forEach(function (item) {
                var pick = el('button', 'btn btn-sm btn-outline-secondary', text(valueOf(item, suggest.labelField || firstFill)));
                pick.type = 'button';
                pick.addEventListener('click', function () {
                    fill(item);
                    if (part.parentNode) part.parentNode.removeChild(part);
                    box.hidden = !box.firstChild;
                });
                list.appendChild(pick);
            });
            part.appendChild(list);
            into.appendChild(part);
        }

        function showCheck(found, into) {
            var part = el('div', 'pems-field-watch__check');
            if (!found.length) {
                if (check.empty) part.appendChild(el('div', 'pems-field-watch__note text-success', text(check.empty)));
            } else {
                if (check.found) part.appendChild(el('div', 'pems-field-watch__note', text(check.found).split('{0}').join(String(found.length))));
                var lines = el('ul', 'pems-field-watch__lines');
                found.slice(0, 20).forEach(function (item) {
                    var columns = check.columns && check.columns.length ? check.columns : Object.keys(item).slice(0, 3);
                    var line = el('li', 'pems-field-watch__line', columns.map(function (k) { return text(valueOf(item, k)); }).filter(function (v) { return v !== ''; }).join(' · '));
                    var tone = check.toneField && check.tones ? check.tones[text(valueOf(item, check.toneField))] : null;
                    if (TONES.test(tone || '')) line.classList.add('text-' + tone);
                    lines.appendChild(line);
                });
                part.appendChild(lines);
            }
            if (part.firstChild) into.appendChild(part);
        }

        function run() {
            var mine = ++seq;
            var value = current();
            if (!value.trim()) { box.textContent = ''; box.hidden = true; return; }
            var jobs = [
                suggest ? items(address(suggest.source, input, value)).catch(function () { return null; }) : Promise.resolve(null),
                check ? items(address(check.source, input, value)).catch(function () { return null; }) : Promise.resolve(null)
            ];
            Promise.all(jobs).then(function (answers) {
                if (mine !== seq) return;   // the text changed meanwhile: this answer is old
                box.textContent = '';
                if (answers[0]) showSuggestion(answers[0], box);
                if (answers[1]) showCheck(answers[1], box);
                box.hidden = !box.firstChild;
            });
        }

        function schedule() { clearTimeout(timer); timer = setTimeout(run, DELAY_MS); }
        function changed() {
            if (firstLine) { var now = current(); if (now === lastLine) return; lastLine = now; }   // a change below the first line asks nothing
            schedule();
        }
        input.addEventListener('input', changed);
        input.addEventListener('change', changed);
        if (check) {
            namesIn(check.source).forEach(function (name) {
                var c = control(input.form, name);
                if (c && c !== input) c.addEventListener('change', schedule);
            });
            if (text(input.value).trim()) schedule();   // an edit form shows the check of the value it opens with
        }
    }

    function scan(root) {
        root = root || document;
        if (root.matches && root.matches('[data-pems-watch]')) attach(root);
        if (root.querySelectorAll) Array.prototype.forEach.call(root.querySelectorAll('[data-pems-watch]'), attach);
    }

    function start() {
        scan();
        // a form opened later (the shared form dialog) gets its suggestions and checks too
        new MutationObserver(function (mutations) {
            mutations.forEach(function (m) { m.addedNodes.forEach(function (n) { if (n.nodeType === 1) scan(n); }); });
        }).observe(document.body, { childList: true, subtree: true });
    }

    window.PemsFieldWatch = { init: scan };
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start); else start();
})();
